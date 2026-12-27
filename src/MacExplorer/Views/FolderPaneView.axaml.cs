using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Controls.Shapes;
using MacExplorer.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;

namespace MacExplorer.Views;

public sealed class FileOpenRequestedEventArgs : EventArgs
{
    public FileOpenRequestedEventArgs(FileSystemObject item) => Item = item;
    public FileSystemObject Item { get; }
}

/// <summary>
/// A pane owns three independent selection models. Only the visible model writes to
/// the browser; switching presentations restores selection by exact filesystem path.
/// </summary>
public partial class FolderPaneView : UserControl
{
    public static readonly StyledProperty<int> ViewModeIndexProperty =
        AvaloniaProperty.Register<FolderPaneView, int>(nameof(ViewModeIndex));
    public static readonly StyledProperty<bool> IsActiveProperty =
        AvaloniaProperty.Register<FolderPaneView, bool>(nameof(IsActive));

    public int ViewModeIndex { get => GetValue(ViewModeIndexProperty); set => SetValue(ViewModeIndexProperty, value); }
    public bool IsActive { get => GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }

    private async void OnAddressKeyDown(object? sender, KeyEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is MainWindow window)
            await window.HandlePaneAddressKeyAsync(this, e);
    }

    private void OnAddressGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (sender is TextBox addressBox)
            Dispatcher.UIThread.Post(addressBox.SelectAll, DispatcherPriority.Input);
    }

    private void OnAddressPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is TextBox addressBox && addressBox.IsFocused)
            addressBox.SelectAll();
    }

    public void ShowFilter()
    {
        if (_browser is null || string.IsNullOrWhiteSpace(_browser.CurrentPath)) return;
        Activate();
        _browser.IsFilterVisible = true;
        var filter = this.FindControl<TextBox>("FilterTextBox")!;
        filter.Focus();
        filter.SelectAll();
    }

    private void OnFilterKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key == Key.Escape) CloseFilter();
        else if (e.Key is Key.Enter or Key.Down) VisibleView.Focus();
        else return;
        e.Handled = true;
    }

    private void OnFilterClose(object? sender, RoutedEventArgs e) => CloseFilter();
    private void CloseFilter()
    {
        if (_browser is not null) _browser.IsFilterVisible = false;
        VisibleView.Focus();
    }

    public event EventHandler? Activated;
    /// <summary>Raised for actions the window runs through its own commands.</summary>
    public event EventHandler<ExplorerAction>? ActionRequested { add => _menu.ActionRequested += value; remove => _menu.ActionRequested -= value; }
    public event EventHandler<FileOpenRequestedEventArgs>? OpenRequested { add => _menu.OpenRequested += value; remove => _menu.OpenRequested -= value; }
    public event EventHandler? RenameRequested { add => _menu.RenameRequested += value; remove => _menu.RenameRequested -= value; }
    public event EventHandler? DeleteRequested { add => _menu.DeleteRequested += value; remove => _menu.DeleteRequested -= value; }
    public event EventHandler? TrashRequested { add => _menu.TrashRequested += value; remove => _menu.TrashRequested -= value; }
    public event EventHandler? PutBackRequested { add => _menu.PutBackRequested += value; remove => _menu.PutBackRequested -= value; }
    public event EventHandler? PrivacySettingsRequested;
    public event EventHandler? EmptyTrashRequested { add => _menu.EmptyTrashRequested += value; remove => _menu.EmptyTrashRequested -= value; }
    public event EventHandler? PropertiesRequested { add => _menu.PropertiesRequested += value; remove => _menu.PropertiesRequested -= value; }
    public event EventHandler? NewFolderRequested { add => _menu.NewFolderRequested += value; remove => _menu.NewFolderRequested -= value; }
    public event EventHandler? ArchiveRequested { add => _menu.ArchiveRequested += value; remove => _menu.ArchiveRequested -= value; }
    public event EventHandler? ArchiveExtractRequested { add => _menu.ArchiveExtractRequested += value; remove => _menu.ArchiveExtractRequested -= value; }
    public event EventHandler? ArchiveCreateRequested { add => _menu.ArchiveCreateRequested += value; remove => _menu.ArchiveCreateRequested -= value; }

    internal PaneQuickLook QuickLook { get; }

    private readonly PaneContextMenu _menu;
    private readonly PaneSelection _selection;
    private readonly PaneDragDrop _drag;
    private readonly DetailsColumns _columns;
    internal FileBrowserViewModel? Browser => _browser;
    internal void CancelPendingSelection() => _pendingSingleSelection = null;

    private readonly DataGrid _details;
    private readonly ListBox _list;
    private readonly ListBox _icons;
    private readonly Border _activeIndicator;
    private readonly Border _paneBorder;
    private readonly StackPanel _busyOverlay;
    internal TimeProvider TypeAheadClock { set => _selection.TypeAheadClock = value; }
    private readonly DispatcherTimer _busyDelay = new() { Interval = TimeSpan.FromMilliseconds(250) };
    internal IVolumeLocator VolumeLocator { set => _drag.VolumeLocator = value; }
    internal static readonly DataFormat<string> DragPathsFormat = DataFormat.CreateStringApplicationFormat("MacExplorer.FilePaths");
    internal Func<string, Task<IStorageItem?>> FindStorageItem { get => _drag.FindStorageItem; set => _drag.FindStorageItem = value; }
    private FileSystemObject? _pendingSingleSelection;
    private FileBrowserViewModel? _browser;
    private INotifyCollectionChanged? _selectionSource;
    private DataGridCollectionView? _items;

    public FolderPaneView()
    {
        _menu = new PaneContextMenu(this);
        _selection = new PaneSelection(this);
        AvaloniaXamlLoader.Load(this);
        QuickLook = new PaneQuickLook(() => _browser?.SelectedItems.Select(item => item.Path).ToArray() ?? [],
            key => _selection.MoveSelection(Enum.Parse<Key>(key.ToString())),
            message => { if (_browser is not null) _browser.StatusMessage = message; });
        _details = this.FindControl<DataGrid>("Details")!;
        _list = this.FindControl<ListBox>("List")!;
        _icons = this.FindControl<ListBox>("Icons")!;
        _activeIndicator = this.FindControl<Border>("ActiveIndicator")!;
        _paneBorder = this.FindControl<Border>("PaneBorder")!;
        _busyOverlay = this.FindControl<StackPanel>("BusyOverlay")!;
        _busyDelay.Tick += (_, _) =>
        {
            _busyDelay.Stop();
            _busyOverlay.IsVisible = _browser?.ShowBusyMessage == true;
        };
        foreach (var column in _details.Columns) column.CustomSortComparer = new ColumnSortComparer(column.SortMemberPath);
        _details.Sorting += OnSorting;
        foreach (var view in new Control[] { _details, _list, _icons }) view.AddHandler(TextInputEvent, _selection.OnTypeAhead, RoutingStrategies.Tunnel);
        _details.SelectionChanged += (_, _) => _selection.SelectionChanged(_details);
        _list.SelectionChanged += (_, _) => _selection.SelectionChanged(_list);
        _icons.SelectionChanged += (_, _) => _selection.SelectionChanged(_icons);
        AddHandler(KeyDownEvent, OnPaneKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnPanePointerPressed, RoutingStrategies.Tunnel, true);
        // GotFocus bubbles; a tunnel-only subscription never activates keyboard-entered panes.
        AddHandler(GotFocusEvent, (_, e) =>
        {
            Activate();
            if (ReferenceEquals(e.Source, this)) VisibleView.Focus();
        }, RoutingStrategies.Bubble, true);
        _drag = new PaneDragDrop(this, _paneBorder);
        _drag.Attach();
        AddHandler(PointerReleasedEvent, OnPanePointerReleased, RoutingStrategies.Bubble, true);
        _columns = new DetailsColumns(_details);
        _columns.LayoutChanged += (_, _) => ColumnLayoutChanged?.Invoke(this, EventArgs.Empty);
        _columns.Attach();
        DataContextChanged += (_, _) => AttachBrowser(DataContext as FileBrowserViewModel);
        if (OperatingSystem.IsMacOS()) this.FindControl<TextBox>("FilterTextBox")!.PlaceholderText = "Filter this folder, or type tag:red";
        InitializeRename();
        UpdatePresentation();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachBrowser(DataContext as FileBrowserViewModel);
        if (e.RootVisual.FindAncestorOfType<Window>(true) is { } window) window.Activated += OnWindowActivated;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _drag.SetDropTarget(null);
        QuickLook.Detach();
        CloseRename();
        if (e.RootVisual.FindAncestorOfType<Window>(true) is { } window) window.Activated -= OnWindowActivated;
        AttachBrowser(null);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (_details is null) return; // Styled properties can change while XAML loads.
        if (change.Property == ViewModeIndexProperty)
        {
            UpdatePresentation();
            KeepSelectionVisible();
        }
        if (change.Property == IsActiveProperty) _activeIndicator.Opacity = IsActive ? 1 : 0;
    }

    internal Control VisibleView => ViewModeIndex switch { 1 => _list, 2 => _icons, _ => _details };
    internal IList VisibleSelection => VisibleView == _details ? _details.SelectedItems :
        ((ListBox)VisibleView).SelectedItems!;

    public bool OpenSelectionContextMenu()
    {
        Activate();
        var selected = _browser?.SelectedItems.FirstOrDefault();
        var target = VisibleView;
        if (selected is not null)
            target = VisibleView.GetVisualDescendants().OfType<Control>()
                .FirstOrDefault(control => control.DataContext is FileSystemObject item
                    && PathSafety.Comparer.Equals(item.Path, selected.Path)) ?? target;
        if (VisibleView.ContextMenu is not { } menu) return false;
        _menu.Refresh(menu);
        // A menu only opens on the control it is attached to; the row merely positions it.
        // Restore pointer placement afterwards so a right-click still opens at the pointer.
        menu.PlacementTarget = target;
        menu.Placement = PlacementMode.BottomEdgeAlignedLeft;
        void Reset(object? sender, RoutedEventArgs e)
        {
            menu.Closed -= Reset;
            menu.PlacementTarget = null;
            menu.Placement = PlacementMode.Pointer;
        }
        menu.Closed += Reset;
        menu.Open(VisibleView);
        return true;
    }

    /// <summary>The user resized or moved a column.</summary>
    internal event EventHandler? ColumnLayoutChanged;
    internal List<ColumnLayout> GetColumnLayout() => _columns.GetLayout();
    internal void ApplyColumnLayout(IReadOnlyList<ColumnLayout> layout) => _columns.ApplyLayout(layout);
    public void ApplyVisibleColumns(IEnumerable<string> visibleColumns) => _columns.Show(visibleColumns, _browser?.ShowsLocation == true);
    private void UpdateColumns() => _columns.Show(_browser?.VisibleColumns, _browser?.ShowsLocation == true);

    private void UpdatePresentation()
    {
        var hadFocus = _details.IsKeyboardFocusWithin || _list.IsKeyboardFocusWithin || _icons.IsKeyboardFocusWithin;
        var paths = _selection.SelectedPaths();
        CloseRename();
        _selection.IsSyncing = true;
        _selection.AnchorIndex = -1;
        _selection.TargetIndex = -1;
        try
        {
            _details.IsVisible = ViewModeIndex is not 1 and not 2;
            _list.IsVisible = ViewModeIndex == 1;
            _icons.IsVisible = ViewModeIndex == 2;
            // Hidden controls do not keep simultaneous selection. They cannot clear
            // the browser when their items or visibility subsequently change.
            _details.SelectedItems.Clear();
            _list.SelectedItems?.Clear();
            _icons.SelectedItems?.Clear();
            _selection.RestoreVisibleSelection(paths);
            _activeIndicator.Opacity = IsActive ? 1 : 0;
        }
        finally { _selection.IsSyncing = false; }
        // Hiding the focused presentation must not strand keyboard shortcuts on
        // an invisible control (or move focus to unrelated window chrome).
        if (hadFocus) VisibleView.Focus();
    }

    private void AttachBrowser(FileBrowserViewModel? browser)
    {
        if (ReferenceEquals(browser, _browser)) return;
        if (_browser is not null) _browser.PropertyChanged -= BrowserPropertyChanged;
        if (_browser is not null) _browser.ItemRevealed -= OnItemRevealed;
        if (_browser is not null) _browser.InlineRename = null;
        CloseRename();
        if (_selectionSource is not null) _selectionSource.CollectionChanged -= _selection.BrowserSelectionChanged;
        _browser = browser;
        _selectionSource = browser?.SelectedItems;
        if (_browser is not null) _browser.PropertyChanged += BrowserPropertyChanged;
        if (_browser is not null) _browser.ItemRevealed += OnItemRevealed;
        if (_browser is not null) _browser.InlineRename = RequestRename;
        UpdateColumns();
        if (_selectionSource is not null) _selectionSource.CollectionChanged += _selection.BrowserSelectionChanged;
        _busyDelay.Stop();
        _busyOverlay.IsVisible = false;
        UpdateBusyOverlay();
        ReplaceItemsSource();
        _menu.Clear();
        foreach (var host in new Control[] { _details, _list, _icons })
            host.ContextMenu = browser is null ? null : _menu.Create(browser);
    }

    private void BrowserPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FileBrowserViewModel.CurrentPath)) _selection.ClearTypeAhead();
        if (e.PropertyName == nameof(FileBrowserViewModel.ShowsLocation)) _columns.Show(null, _browser?.ShowsLocation == true);
        if (e.PropertyName == nameof(FileBrowserViewModel.VisibleColumns)) UpdateColumns();
        if (e.PropertyName == nameof(FileBrowserViewModel.Files)) ReplaceItemsSource();
        if (e.PropertyName == nameof(FileBrowserViewModel.ShowBusyMessage)) Dispatcher.UIThread.Post(UpdateBusyOverlay);
        if (e.PropertyName == nameof(FileBrowserViewModel.SelectedItems))
        {
            if (_selectionSource is not null) _selectionSource.CollectionChanged -= _selection.BrowserSelectionChanged;
            _selectionSource = _browser?.SelectedItems;
            if (_selectionSource is not null) _selectionSource.CollectionChanged += _selection.BrowserSelectionChanged;
            _selection.SyncFromBrowser();
        }
    }

    private void OnItemRevealed(object? sender, FileSystemObject item) => Dispatcher.UIThread.Post(() =>
    {
        _selection.SyncFromBrowser();
        if (_browser?.Files.Contains(item) != true) return;
        _selection.AnchorIndex = _selection.TargetIndex = GetDisplayItems().IndexOf(item);
        ScrollItemIntoView(item);
        VisibleView.Focus();
    });

    private void UpdateBusyOverlay()
    {
        if (_browser?.ShowBusyMessage != true)
        {
            _busyDelay.Stop();
            _busyOverlay.IsVisible = false;
        }
        else if (!_busyOverlay.IsVisible && !_busyDelay.IsEnabled) _busyDelay.Start();
    }

    private void ReplaceItemsSource()
    {
        var hadFocus = _details.IsKeyboardFocusWithin || _list.IsKeyboardFocusWithin || _icons.IsKeyboardFocusWithin;
        var paths = _selection.SelectedPaths();
        _selection.IsSyncing = true;
        _selection.AnchorIndex = -1;
        _selection.TargetIndex = -1;
        try
        {
            _items = _browser is null ? null : new DataGridCollectionView(_browser.Files);
            // Sorting is a view concern, shared by all three presentations. The
            // browser's source collection is never reordered or mutated here.
            if (_items is not null) _items.SortDescriptions.Add(CreateSort());
            _details.ItemsSource = _items;
            _list.ItemsSource = _items;
            _icons.ItemsSource = _items;
            _selection.RestoreVisibleSelection(paths);
            if (!_renameBusy && _renaming is { } renaming && _browser?.Files.Any(file => PathSafety.Comparer.Equals(file.Path, renaming.Path)) != true) CloseRename();
        }
        finally { _selection.IsSyncing = false; }
        if (hadFocus && !IsKeyboardFocusWithin) VisibleView.Focus();
    }

    private DataGridSortDescription CreateSort()
    {
        var comparers = _details.Columns.Select(column => column.CustomSortComparer).OfType<ColumnSortComparer>().ToArray();
        var comparer = comparers.FirstOrDefault(comparer => comparer.Column == _browser?.SortColumn) ?? comparers[0];
        comparer.Descending = _browser?.SortDescending == true;
        return DataGridSortDescription.FromComparer(comparer, comparer.Descending ? ListSortDirection.Descending : ListSortDirection.Ascending);
    }

    private void OnSorting(object? sender, DataGridColumnEventArgs e)
    {
        e.Handled = true;
        if (_browser is null || _items is null || e.Column.CustomSortComparer is not ColumnSortComparer { Column: var column }) return;
        _browser.SortDescending = column == _browser.SortColumn && !_browser.SortDescending;
        _browser.SortColumn = column;
        using (_items.DeferRefresh())
        {
            _items.SortDescriptions.Clear();
            _items.SortDescriptions.Add(CreateSort());
        }
        KeepSelectionVisible();
    }

    private void KeepSelectionVisible() => Dispatcher.UIThread.Post(() =>
    {
        if (_browser is { SelectedItems.Count: > 0 } browser && browser.Files.Contains(browser.SelectedItems[0])) ScrollItemIntoView(browser.SelectedItems[0]);
    }, DispatcherPriority.Loaded);

    internal void Activate() => Activated?.Invoke(this, EventArgs.Empty);

    internal List<FileSystemObject> GetDisplayItems()
    {
        if (_items is not null)
            return _items.Cast<FileSystemObject>().ToList();
        return _browser?.Files.ToList() ?? new List<FileSystemObject>();
    }

    internal void ScrollItemIntoView(FileSystemObject item)
    {
        if (VisibleView == _details) _details.ScrollIntoView(item, null);
        else if (VisibleView == _list) _list.ScrollIntoView(item);
        else if (VisibleView == _icons) _icons.ScrollIntoView(item);
    }

    private async void OnPaneKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        _renameDelay.Stop();
        await _selection.OnKeyDownAsync(e);
    }

    private void OnPanePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _selection.ClearTypeAhead();
        Activate();
        if (e.Source is Visual source && _renameLayer.IsVisualAncestorOf(source)) return;
        var item = ItemAt(e.Source);
        TrackRenameClick(e, item);
        if (!IsKeyboardFocusWithin || IsRenaming) VisibleView.Focus();
        var point = e.GetCurrentPoint(this);
        _pendingSingleSelection = null;

        if (point.Properties.IsLeftButtonPressed)
        {
            _drag.Prepare(e, item);
        }
        else
        {
            _drag.Cancel();
        }

        if (item is null && ClearsSelection(point.Properties, e.KeyModifiers) && IsEmptySpace(e)) _selection.ClearSelection();

        if (point.Properties.IsRightButtonPressed)
        {
            if (item is null) return;
            if (!VisibleSelection.Cast<FileSystemObject>().Any(selected => selected.Path == item.Path))
            {
                _selection.SelectSingle(item);
                var items = GetDisplayItems();
                _selection.AnchorIndex = items.IndexOf(item);
                _selection.TargetIndex = _selection.AnchorIndex;
            }
            e.Handled = true;
            return;
        }

        if (point.Properties.IsLeftButtonPressed && item is not null)
        {
            if (e.ClickCount == 2)
            {
                if (_browser?.IsBusy != true)
                {
                    _menu.RequestOpen(item);
                    e.Handled = true;
                    return;
                }
            }

            var items = GetDisplayItems();
            var itemIndex = items.IndexOf(item);
            var isPrimary = OperatingSystem.IsMacOS()
                ? e.KeyModifiers.HasFlag(KeyModifiers.Meta)
                : e.KeyModifiers.HasFlag(KeyModifiers.Control);

            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                if (_selection.AnchorIndex < 0 || _selection.AnchorIndex >= items.Count)
                    _selection.AnchorIndex = itemIndex;
                _selection.TargetIndex = itemIndex;
                _selection.SelectRange(_selection.AnchorIndex, _selection.TargetIndex);
                e.Handled = true;
            }
            else if (isPrimary)
            {
                _selection.IsSyncing = true;
                try
                {
                    if (VisibleSelection.Cast<FileSystemObject>().Any(x => x.Path == item.Path))
                    {
                        var matching = VisibleSelection.Cast<FileSystemObject>().FirstOrDefault(x => x.Path == item.Path);
                        if (matching is not null) VisibleSelection.Remove(matching);
                    }
                    else
                    {
                        VisibleSelection.Add(item);
                    }
                }
                finally { _selection.IsSyncing = false; }
                _selection.SelectionChanged(VisibleView);
                _selection.AnchorIndex = itemIndex;
                _selection.TargetIndex = itemIndex;
                e.Handled = true;
            }
            else if (VisibleSelection.Count > 1 && _selection.SelectedMatch(item) is not null)
            {
                _pendingSingleSelection = item;
                e.Handled = true;
            }
            else
            {
                _selection.AnchorIndex = itemIndex;
                _selection.TargetIndex = itemIndex;
                _selection.SelectSingle(item);
                e.Handled = true;
            }
        }
    }

    private void OnPanePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        StartRenameDelay(e);
        var pending = _pendingSingleSelection;
        _pendingSingleSelection = null;
        _drag.Cancel();
        if (pending is null || e.InitialPressMouseButton != MouseButton.Left || _drag.ExceedsThreshold(e.GetPosition(this))) return;
        if (_selection.SelectedMatch(pending) is not { } item) return;
        _selection.AnchorIndex = GetDisplayItems().IndexOf(item);
        _selection.TargetIndex = _selection.AnchorIndex;
        _selection.SelectSingle(item);
    }

    internal static FileSystemObject? ItemAt(object? source)
    {
        if (source is not Visual visual) return null;
        return visual.GetVisualAncestors().Prepend(visual)
            .OfType<Control>().FirstOrDefault(control => control is DataGridRow or ListBoxItem)?.DataContext as FileSystemObject;
    }

    private static bool ClearsSelection(PointerPointProperties pointer, KeyModifiers modifiers)
    {
        var extend = KeyModifiers.Shift | (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control);
        return pointer.IsRightButtonPressed || pointer.IsLeftButtonPressed && (modifiers & extend) == KeyModifiers.None;
    }

    private bool IsEmptySpace(PointerEventArgs e)
    {
        var view = VisibleView;
        if (e.Source is not Visual source || !view.IsVisualAncestorOf(source) && !ReferenceEquals(source, view)) return false;
        if (source.GetVisualAncestors().Prepend(source).TakeWhile(visual => !ReferenceEquals(visual, view))
            .Any(visual => visual is ScrollBar or DataGridColumnHeader or DataGridColumnHeadersPresenter or DataGridRow or ListBoxItem))
            return false;
        var headers = view.GetVisualDescendants().OfType<DataGridColumnHeadersPresenter>().FirstOrDefault(presenter => presenter.IsVisible);
        return headers is null || e.GetPosition(headers).Y >= headers.Bounds.Height;
    }

    private void OnPrivacySettingsClick(object? sender, RoutedEventArgs e) => PrivacySettingsRequested?.Invoke(this, EventArgs.Empty);


}
