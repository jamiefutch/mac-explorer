using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Models;
using MacExplorer.Services;

namespace MacExplorer.Views;

public partial class FolderPaneView
{
    private const double MinRenameWidth = 130;
    private readonly DispatcherTimer _renameDelay = new();
    private Border _renameEditor = null!;
    private TextBox _renameBox = null!;
    private TextBlock _renameError = null!;
    private Canvas _renameLayer = null!;
    private FileSystemObject? _renaming;
    private FileSystemObject? _renameCandidate;
    private bool _renameBusy;
    private long _activatedAt = long.MinValue;

    internal TimeSpan? RenameClickDelay { get; set; }
    internal bool IsRenaming => _renaming is not null;

    private void InitializeRename()
    {
        _renameLayer = this.FindControl<Canvas>("RenameLayer")!;
        _renameEditor = this.FindControl<Border>("RenameEditor")!;
        _renameBox = this.FindControl<TextBox>("RenameBox")!;
        _renameError = this.FindControl<TextBlock>("RenameError")!;
        _renameBox.AddHandler(KeyDownEvent, OnRenameKeyDown, RoutingStrategies.Tunnel);
        _renameBox.LostFocus += OnRenameLostFocus;
        _renameDelay.Tick += (_, _) =>
        {
            _renameDelay.Stop();
            if (_renameCandidate is { } item && _browser?.IsBusy == false && VisibleSelection.Count == 1 && _selection.SelectedMatch(item) is { } selected)
                BeginRename(selected);
            _renameCandidate = null;
        };
        LayoutUpdated += (_, _) => PlaceRenameEditor();
    }

    private void OnWindowActivated(object? sender, EventArgs e) => _activatedAt = Environment.TickCount64;

    /// <summary>Starts editing the name in the visible view. Returns false when this pane cannot show the editor.</summary>
    private bool RequestRename(FileSystemObject item)
    {
        if (!IsEffectivelyVisible || _browser?.Files.Contains(item) != true) return false;
        Dispatcher.UIThread.Post(() => BeginRename(item), DispatcherPriority.Background);
        return true;
    }

    private void BeginRename(FileSystemObject item)
    {
        if (_renameBusy || _browser is null || !IsEffectivelyVisible) return;
        ScrollItemIntoView(item);
        UpdateLayout();
        if (NameBlock(item) is null) return;
        _renaming = item;
        ShowRenameError(null);
        _renameBox.Text = item.Name;
        AutomationProperties.SetName(_renameBox, $"New name for {item.Name}");
        _renameEditor.IsVisible = true;
        PlaceRenameEditor();
        _renameBox.Focus();
        var extension = item.IsFolder ? string.Empty : Path.GetExtension(item.Name);
        _renameBox.SelectionStart = 0;
        _renameBox.SelectionEnd = extension.Length < item.Name.Length ? item.Name.Length - extension.Length : item.Name.Length;
    }

    private TextBlock? NameBlock(FileSystemObject item) => VisibleView.GetVisualDescendants().OfType<TextBlock>()
        .FirstOrDefault(block => block.Classes.Contains("itemName") && block.IsEffectivelyVisible
            && block.DataContext is FileSystemObject shown && PathSafety.Comparer.Equals(shown.Path, item.Path));

    private void PlaceRenameEditor()
    {
        if (_renaming is null || NameBlock(_renaming) is not { } block || block.TranslatePoint(default, _renameLayer) is not { } position) return;
        var isIcon = VisibleView == _icons;
        var width = isIcon ? MinRenameWidth : Math.Max(MinRenameWidth, block.Bounds.Width);
        var left = isIcon ? position.X + (block.Bounds.Width - width) / 2 : position.X - 6;
        var height = _renameBox.Bounds.Height;
        var top = isIcon ? position.Y - 4 : position.Y + (block.Bounds.Height - height) / 2;
        left = Math.Max(0, Math.Min(left, _renameLayer.Bounds.Width - width));
        if (Math.Abs(_renameEditor.Width - width) > 0.5 || double.IsNaN(_renameEditor.Width)) _renameEditor.Width = width;
        if (Math.Abs(Canvas.GetLeft(_renameEditor) - left) > 0.5 || double.IsNaN(Canvas.GetLeft(_renameEditor))) Canvas.SetLeft(_renameEditor, left);
        if (Math.Abs(Canvas.GetTop(_renameEditor) - top) > 0.5 || double.IsNaN(Canvas.GetTop(_renameEditor))) Canvas.SetTop(_renameEditor, top);
    }

    private void OnRenameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) CloseRename(focusView: true);
        else if (e.Key == Key.Enter) _ = CommitRenameAsync();
        else if (e.Key == Key.Tab) _ = CommitRenameAsync(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
        else return;
        e.Handled = true;
    }

    private void OnRenameLostFocus(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        if (_renaming is null || _renameBusy || _renameBox.IsKeyboardFocusWithin || _renameBox.ContextFlyout?.IsOpen == true) return;
        _ = CommitRenameAsync();
    });

    private async Task CommitRenameAsync(int step = 0)
    {
        if (_renameBusy || _renaming is not { } item || _browser is not { } browser) return;
        var hadFocus = _renameBox.IsKeyboardFocusWithin;
        var name = _renameBox.Text ?? string.Empty;
        var items = GetDisplayItems();
        var index = items.FindIndex(other => PathSafety.Comparer.Equals(other.Path, item.Path));
        var next = step != 0 && index >= 0 && index + step >= 0 && index + step < items.Count ? items[index + step].Path : null;
        if (name != item.Name)
        {
            _renameBusy = true;
            _renameBox.IsReadOnly = true;
            try
            {
                var select = browser.SelectedItems.Count == 1 && PathSafety.Comparer.Equals(browser.SelectedItems[0].Path, item.Path);
                await browser.RenameItemAsync(item.Path, name, select);
            }
            catch (Exception ex)
            {
                _renameBusy = false;
                if (!ReferenceEquals(_browser, browser) || !ReferenceEquals(_renaming, item)) { browser.StatusMessage = ex.Message; return; }
                ShowRenameError(ex.Message);
                _renameBox.IsReadOnly = false;
                _renameBox.Focus();
                return;
            }
            finally
            {
                _renameBusy = false;
                _renameBox.IsReadOnly = false;
            }
        }
        if (!ReferenceEquals(_browser, browser)) return;
        // The data grid reports an empty selection while it lays out replaced items.
        _selection.IsSyncing = true;
        try { UpdateLayout(); }
        finally { _selection.IsSyncing = false; }
        _selection.SyncFromBrowser();
        CloseRename(focusView: hadFocus);
        if (next is not null && GetDisplayItems().FirstOrDefault(other => PathSafety.Comparer.Equals(other.Path, next)) is { } target)
        {
            _selection.AnchorIndex = _selection.TargetIndex = GetDisplayItems().IndexOf(target);
            _selection.SelectSingle(target);
            BeginRename(target);
        }
        else if (hadFocus) KeepSelectionVisible();
    }

    private void ShowRenameError(string? message)
    {
        _renameError.Text = message;
        _renameError.IsVisible = message is not null;
    }

    private void CloseRename(bool focusView = false)
    {
        _renameCandidate = null;
        _renameDelay.Stop();
        if (_renaming is null) return;
        _renaming = null;
        _renameEditor.IsVisible = false;
        if (focusView) VisibleView.Focus();
    }

    /// <summary>Remembers a press on the name of the only selected item; releasing it may start a rename.</summary>
    private void TrackRenameClick(PointerPressedEventArgs e, FileSystemObject? item)
    {
        _renameDelay.Stop();
        _renameCandidate = null;
        if (item is null || e.ClickCount != 1 || e.KeyModifiers != KeyModifiers.None || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (!VisibleView.IsKeyboardFocusWithin || VisibleSelection.Count != 1 || _selection.SelectedMatch(item) is null) return;
        if (_activatedAt != long.MinValue && Environment.TickCount64 - _activatedAt < 500) return;
        if (NameBlock(item) is { } block && IsOnText(block, e.GetPosition(block))) _renameCandidate = item;
    }

    private static bool IsOnText(TextBlock block, Point position)
    {
        var width = Math.Min(block.Bounds.Width, block.TextLayout.Width);
        var left = block.TextAlignment == TextAlignment.Center ? (block.Bounds.Width - width) / 2 : 0;
        return position.Y >= 0 && position.Y <= block.Bounds.Height && position.X >= left && position.X <= left + width;
    }

    private void StartRenameDelay(PointerReleasedEventArgs e)
    {
        if (_renameCandidate is null) return;
        if (e.InitialPressMouseButton != MouseButton.Left || _drag.ExceedsThreshold(e.GetPosition(this))) { _renameCandidate = null; return; }
        _renameDelay.Interval = RenameClickDelay
            ?? (Application.Current?.PlatformSettings?.GetDoubleTapTime(PointerType.Mouse) ?? TimeSpan.FromMilliseconds(500)) + TimeSpan.FromMilliseconds(100);
        _renameDelay.Start();
    }
}
