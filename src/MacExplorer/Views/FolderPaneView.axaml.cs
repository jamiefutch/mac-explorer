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
    public event EventHandler<ExplorerAction>? ActionRequested;
    public event EventHandler<FileOpenRequestedEventArgs>? OpenRequested;
    public event EventHandler? RenameRequested;
    public event EventHandler? DeleteRequested;
    public event EventHandler? TrashRequested;
    public event EventHandler? PutBackRequested;
    public event EventHandler? PrivacySettingsRequested;
    public event EventHandler? EmptyTrashRequested;
    public event EventHandler? PropertiesRequested;
    public event EventHandler? NewFolderRequested;
    public event EventHandler? ArchiveRequested;
    public event EventHandler? ArchiveExtractRequested;
    public event EventHandler? ArchiveCreateRequested;

    internal PaneQuickLook QuickLook { get; }

    private readonly DataGrid _details;
    private readonly ListBox _list;
    private readonly ListBox _icons;
    private readonly Border _activeIndicator;
    private readonly Border _paneBorder;
    private readonly StackPanel _busyOverlay;
    private TypeAhead _typeAhead = new(TimeProvider.System);
    internal TimeProvider TypeAheadClock { set => _typeAhead = new TypeAhead(value); }
    private readonly DispatcherTimer _busyDelay = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Dictionary<ContextMenu, Action> _menuRefreshers = new();
    private Control? _dropTarget;
    private DragVolumeCache _dragVolumes = new(new VolumeLocator());
    private bool _isDragInside;
    internal IVolumeLocator VolumeLocator { set => _dragVolumes = new DragVolumeCache(value); }
    internal static readonly DataFormat<string> DragPathsFormat = DataFormat.CreateStringApplicationFormat("MacExplorer.FilePaths");
    internal Func<string, Task<IStorageItem?>> FindStorageItem { get; set; }
    private Point _dragStart;
    private FileSystemObject? _dragCandidate;
    private PointerPressedEventArgs? _dragTrigger;
    private FileSystemObject? _pendingSingleSelection;
    private FileBrowserViewModel? _browser;
    private INotifyCollectionChanged? _selectionSource;
    private DataGridCollectionView? _items;
    private bool _syncing;
    private bool _selectionSyncQueued;
    private int _anchorIndex = -1;
    private int _targetIndex = -1;
    private DataGridColumnHeader? _pressedHeader;
    private double _pressedHeaderX;

    public FolderPaneView()
    {
        AvaloniaXamlLoader.Load(this);
        FindStorageItem = FindStorageItemAsync;
        QuickLook = new PaneQuickLook(() => _browser?.SelectedItems.Select(item => item.Path).ToArray() ?? [],
            key => MoveSelection(Enum.Parse<Key>(key.ToString())),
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
        foreach (var view in new Control[] { _details, _list, _icons }) view.AddHandler(TextInputEvent, OnTypeAhead, RoutingStrategies.Tunnel);
        _details.SelectionChanged += (_, _) => SelectionChanged(_details);
        _list.SelectionChanged += (_, _) => SelectionChanged(_list);
        _icons.SelectionChanged += (_, _) => SelectionChanged(_icons);
        AddHandler(KeyDownEvent, OnPaneKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnPanePointerPressed, RoutingStrategies.Tunnel, true);
        // GotFocus bubbles; a tunnel-only subscription never activates keyboard-entered panes.
        AddHandler(GotFocusEvent, (_, e) =>
        {
            Activate();
            if (ReferenceEquals(e.Source, this)) VisibleView.Focus();
        }, RoutingStrategies.Bubble, true);
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, (_, _) => _isDragInside = true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(PointerMovedEvent, OnPanePointerMoved, RoutingStrategies.Bubble, true);
        AddHandler(PointerReleasedEvent, OnPanePointerReleased, RoutingStrategies.Bubble, true);
        _details.AddHandler(PointerPressedEvent, OnDetailsPointerPressed, RoutingStrategies.Bubble, true);
        _details.AddHandler(PointerReleasedEvent, (_, _) => { if (_pressedHeader is not null) CheckColumnLayout(); }, RoutingStrategies.Bubble, true);
        _details.ColumnReordered += (_, _) => CheckColumnLayout();
        _columnLayout = GetColumnLayout();
        _details.AddHandler(DoubleTappedEvent, OnDetailsDoubleTapped, RoutingStrategies.Bubble, true);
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
        SetDropTarget(null);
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

    private Control VisibleView => ViewModeIndex switch { 1 => _list, 2 => _icons, _ => _details };
    private IList VisibleSelection => VisibleView == _details ? _details.SelectedItems :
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
        // Avalonia raises Opening for pointer requests but not for Open().
        if (_menuRefreshers.TryGetValue(menu, out var refresh)) refresh();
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

    private HashSet<string> _visibleColumns = new(ExplorerColumnCatalog.Defaults, StringComparer.Ordinal);

    public void ApplyVisibleColumns(IEnumerable<string> visibleColumns)
    {
        _visibleColumns = new HashSet<string>(visibleColumns, StringComparer.Ordinal);
        UpdateColumnVisibility();
    }

    private void UpdateColumnVisibility()
    {
        foreach (var column in _details.Columns)
            column.IsVisible = column.SortMemberPath switch
            {
                ExplorerColumnCatalog.Name => true,
                ExplorerColumnCatalog.Location => _browser?.ShowsLocation == true,
                var id => _visibleColumns.Contains(id)
            };
    }

    private void OnDetailsDoubleTapped(object? sender, RoutedEventArgs e)
    {
        var source = e.Source as Control;
        var header = source is DataGridColumnHeader direct ? direct : source?.GetVisualAncestors().OfType<DataGridColumnHeader>().FirstOrDefault();
        if (header is null || header.Bounds.Width <= 0 || !ReferenceEquals(header, _pressedHeader)) return;
        var column = _details.Columns.FirstOrDefault(candidate => candidate.Header?.ToString() == header.Content?.ToString());
        if (column is null) return;
        // The DataGrid resize grip occupies the trailing edge; double taps elsewhere remain header sorting.
        if (_pressedHeaderX < header.Bounds.Width - 8 || _pressedHeaderX > header.Bounds.Width + 1) return;
        column.Width = new DataGridLength(MeasureColumnContent(column, header));
        CheckColumnLayout();
        e.Handled = true;
    }

    private void OnDetailsPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var source = e.Source as Control;
        _pressedHeader = source is DataGridColumnHeader direct ? direct : source?.GetVisualAncestors().OfType<DataGridColumnHeader>().FirstOrDefault();
        _pressedHeaderX = _pressedHeader is null ? double.NaN : e.GetPosition(_pressedHeader).X;
    }

    private double MeasureColumnContent(DataGridColumn column, DataGridColumnHeader header)
    {
        var fontSize = header.FontSize > 0 ? header.FontSize : 12;
        var fontFamily = header.FontFamily;
        var measure = new TextBlock { FontFamily = fontFamily, FontSize = fontSize };
        var widest = MeasureText(measure, column.Header?.ToString() ?? string.Empty);
        var id = column.SortMemberPath;
        if (id is null) return Math.Max(column.MinWidth, widest + 24);

        if (_details.ItemsSource is IEnumerable listedItems)
        foreach (var item in listedItems.OfType<FileSystemObject>())
        {
            var text = id switch
            {
                ExplorerColumnCatalog.Name => item.Name,
                ExplorerColumnCatalog.DateModified => item.DateModified.ToString("g"),
                ExplorerColumnCatalog.Type => item.Type,
                ExplorerColumnCatalog.Size => item.SizeText,
                ExplorerColumnCatalog.DateCreated => item.DateCreated.ToString("g"),
                ExplorerColumnCatalog.DateAccessed => item.DateAccessed.ToString("g"),
                ExplorerColumnCatalog.Path => item.Path,
                ExplorerColumnCatalog.Location => item.Location,
                ExplorerColumnCatalog.Extension => item.Extension,
                ExplorerColumnCatalog.Attributes => item.Attributes.ToString(),
                _ => string.Empty
            };
            var adornment = id == ExplorerColumnCatalog.Name ? 56 : 20;
            widest = Math.Max(widest, MeasureText(measure, text) + adornment);
        }

        return Math.Max(column.MinWidth, Math.Ceiling(widest + 4));
    }

    private static double MeasureText(TextBlock measure, string text)
    {
        measure.Text = text;
        measure.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return measure.DesiredSize.Width;
    }

    private void UpdatePresentation()
    {
        var hadFocus = _details.IsKeyboardFocusWithin || _list.IsKeyboardFocusWithin || _icons.IsKeyboardFocusWithin;
        var paths = SelectedPaths();
        CloseRename();
        _syncing = true;
        _anchorIndex = -1;
        _targetIndex = -1;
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
            RestoreVisibleSelection(paths);
            _activeIndicator.Opacity = IsActive ? 1 : 0;
        }
        finally { _syncing = false; }
        // Hiding the focused presentation must not strand keyboard shortcuts on
        // an invisible control (or move focus to unrelated window chrome).
        if (hadFocus) VisibleView.Focus();
    }

    private HashSet<string> SelectedPaths() => new(
        _browser?.SelectedItems.Select(item => item.Path) ?? Enumerable.Empty<string>(), StringComparer.Ordinal);

    private void AttachBrowser(FileBrowserViewModel? browser)
    {
        if (ReferenceEquals(browser, _browser)) return;
        if (_browser is not null) _browser.PropertyChanged -= BrowserPropertyChanged;
        if (_browser is not null) _browser.ItemRevealed -= OnItemRevealed;
        if (_browser is not null) _browser.InlineRename = null;
        CloseRename();
        if (_selectionSource is not null) _selectionSource.CollectionChanged -= BrowserSelectionChanged;
        _browser = browser;
        _selectionSource = browser?.SelectedItems;
        if (_browser is not null) _browser.PropertyChanged += BrowserPropertyChanged;
        if (_browser is not null) _browser.ItemRevealed += OnItemRevealed;
        if (_browser is not null) _browser.InlineRename = RequestRename;
        if (_browser is not null) ApplyVisibleColumns(_browser.VisibleColumns);
        else UpdateColumnVisibility();
        if (_selectionSource is not null) _selectionSource.CollectionChanged += BrowserSelectionChanged;
        _busyDelay.Stop();
        _busyOverlay.IsVisible = false;
        UpdateBusyOverlay();
        ReplaceItemsSource();
        _menuRefreshers.Clear();
        foreach (var host in new Control[] { _details, _list, _icons })
            host.ContextMenu = browser is null ? null : CreateContextMenu(browser);
    }

    private void BrowserPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FileBrowserViewModel.CurrentPath)) _typeAhead.Clear();
        if (e.PropertyName == nameof(FileBrowserViewModel.ShowsLocation)) UpdateColumnVisibility();
        if (e.PropertyName == nameof(FileBrowserViewModel.VisibleColumns) && _browser is not null) ApplyVisibleColumns(_browser.VisibleColumns);
        if (e.PropertyName == nameof(FileBrowserViewModel.Files)) ReplaceItemsSource();
        if (e.PropertyName == nameof(FileBrowserViewModel.ShowBusyMessage)) Dispatcher.UIThread.Post(UpdateBusyOverlay);
        if (e.PropertyName == nameof(FileBrowserViewModel.SelectedItems))
        {
            if (_selectionSource is not null) _selectionSource.CollectionChanged -= BrowserSelectionChanged;
            _selectionSource = _browser?.SelectedItems;
            if (_selectionSource is not null) _selectionSource.CollectionChanged += BrowserSelectionChanged;
            SyncFromBrowser();
        }
    }

    private void OnItemRevealed(object? sender, FileSystemObject item) => Dispatcher.UIThread.Post(() =>
    {
        SyncFromBrowser();
        if (_browser?.Files.Contains(item) != true) return;
        _anchorIndex = _targetIndex = GetDisplayItems().IndexOf(item);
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
        var paths = SelectedPaths();
        _syncing = true;
        _anchorIndex = -1;
        _targetIndex = -1;
        try
        {
            _items = _browser is null ? null : new DataGridCollectionView(_browser.Files);
            // Sorting is a view concern, shared by all three presentations. The
            // browser's source collection is never reordered or mutated here.
            if (_items is not null) _items.SortDescriptions.Add(CreateSort());
            _details.ItemsSource = _items;
            _list.ItemsSource = _items;
            _icons.ItemsSource = _items;
            RestoreVisibleSelection(paths);
            if (!_renameBusy && _renaming is { } renaming && _browser?.Files.Any(file => PathSafety.Comparer.Equals(file.Path, renaming.Path)) != true) CloseRename();
        }
        finally { _syncing = false; }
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

    private void BrowserSelectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        QuickLook.OnSelectionChanged();
        // A VM Select All may emit one notification per item. Coalesce the burst
        // instead of repeatedly restoring an ever-growing visual selection.
        if (_syncing || _selectionSyncQueued) return;
        _selectionSyncQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _selectionSyncQueued = false;
            SyncFromBrowser();
        });
    }

    private void SyncFromBrowser()
    {
        if (_syncing) return;
        _syncing = true;
        try { RestoreVisibleSelection(SelectedPaths()); }
        finally { _syncing = false; }
    }

    private void RestoreVisibleSelection(HashSet<string> paths)
    {
        var selection = VisibleSelection;
        selection.Clear();
        if (_browser is null) return;
        foreach (var item in _browser.Files.Where(item => paths.Contains(item.Path))) selection.Add(item);
    }

    private void SelectionChanged(Control source)
    {
        if (_syncing || _browser is null || !ReferenceEquals(source, VisibleView)) return;
        // Snapshot first: the VM can synchronously notify while updating its collection.
        var selected = VisibleSelection.Cast<FileSystemObject>().ToArray();
        _syncing = true;
        try { _browser.SetSelectedItems(selected); }
        finally { _syncing = false; }
    }

    private void Activate() => Activated?.Invoke(this, EventArgs.Empty);

    private List<FileSystemObject> GetDisplayItems()
    {
        if (_items is not null)
            return _items.Cast<FileSystemObject>().ToList();
        return _browser?.Files.ToList() ?? new List<FileSystemObject>();
    }

    private void ScrollItemIntoView(FileSystemObject item)
    {
        if (VisibleView == _details) _details.ScrollIntoView(item, null);
        else if (VisibleView == _list) _list.ScrollIntoView(item);
        else if (VisibleView == _icons) _icons.ScrollIntoView(item);
    }

    private void SelectSingle(FileSystemObject item)
    {
        _syncing = true;
        try
        {
            VisibleSelection.Clear();
            VisibleSelection.Add(item);
            if (VisibleView is DataGrid grid) grid.SelectedItem = item;
            else if (VisibleView is ListBox box) box.SelectedItem = item;
        }
        finally { _syncing = false; }
        SelectionChanged(VisibleView);
        ScrollItemIntoView(item);
    }

    private void SelectRange(int fromIndex, int toIndex)
    {
        var items = GetDisplayItems();
        if (items.Count == 0) return;
        fromIndex = Math.Clamp(fromIndex, 0, items.Count - 1);
        toIndex = Math.Clamp(toIndex, 0, items.Count - 1);
        var start = Math.Min(fromIndex, toIndex);
        var end = Math.Max(fromIndex, toIndex);
        _syncing = true;
        try
        {
            VisibleSelection.Clear();
            for (var i = start; i <= end; i++)
            {
                VisibleSelection.Add(items[i]);
            }
        }
        finally { _syncing = false; }
        SelectionChanged(VisibleView);
        ScrollItemIntoView(items[toIndex]);
    }

    private async void OnPaneKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        _renameDelay.Stop();
        var top = TopLevel.GetTopLevel(this);
        var focused = top?.FocusManager?.GetFocusedElement() as Control;
        if (focused is TextBox or NumericUpDown or ComboBox
            || focused?.GetVisualAncestors().Any(c => c is TextBox or NumericUpDown or ComboBox) == true)
            return;

        var items = GetDisplayItems();
        if (items.Count == 0) return;

        // Shift + Up/Down (Requirement 2 & 3: select multiple items)
        if (e.KeyModifiers == KeyModifiers.Shift && (e.Key == Key.Up || e.Key == Key.Down))
        {
            if (_anchorIndex < 0 || _anchorIndex >= items.Count)
            {
                var cur = VisibleSelection.Cast<FileSystemObject>().FirstOrDefault();
                _anchorIndex = cur is not null ? Math.Max(0, items.IndexOf(cur)) : 0;
                _targetIndex = _anchorIndex;
            }
            else if (_targetIndex < 0 || _targetIndex >= items.Count)
            {
                _targetIndex = _anchorIndex;
            }

            if (e.Key == Key.Down)
                _targetIndex = Math.Min(items.Count - 1, _targetIndex + 1);
            else if (e.Key == Key.Up)
                _targetIndex = Math.Max(0, _targetIndex - 1);

            SelectRange(_anchorIndex, _targetIndex);
            e.Handled = true;
            return;
        }

        // Shift + Left/Right in Icon view
        if (ViewModeIndex == 2 && e.KeyModifiers == KeyModifiers.Shift && (e.Key == Key.Left || e.Key == Key.Right))
        {
            if (_anchorIndex < 0 || _anchorIndex >= items.Count)
            {
                var cur = VisibleSelection.Cast<FileSystemObject>().FirstOrDefault();
                _anchorIndex = cur is not null ? Math.Max(0, items.IndexOf(cur)) : 0;
                _targetIndex = _anchorIndex;
            }
            else if (_targetIndex < 0 || _targetIndex >= items.Count)
            {
                _targetIndex = _anchorIndex;
            }

            if (e.Key == Key.Right)
                _targetIndex = Math.Min(items.Count - 1, _targetIndex + 1);
            else if (e.Key == Key.Left)
                _targetIndex = Math.Max(0, _targetIndex - 1);

            SelectRange(_anchorIndex, _targetIndex);
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers == KeyModifiers.None && MoveSelection(e.Key))
        {
            e.Handled = true;
            return;
        }

        // Home and End keys
        if (e.KeyModifiers == KeyModifiers.None && (e.Key == Key.Home || e.Key == Key.End))
        {
            int target = e.Key == Key.Home ? 0 : items.Count - 1;
            _anchorIndex = target;
            _targetIndex = target;
            SelectSingle(items[target]);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape) _typeAhead.Clear();
        if (App.QuickLook is not null && e.KeyModifiers == KeyModifiers.None && e.Key == Key.Space && !_typeAhead.IsActive)
        {
            if (focused is Button || !VisibleView.IsKeyboardFocusWithin) return;
            e.Handled = true;
            await QuickLook.ToggleAsync();
            return;
        }
        if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.Space && !_typeAhead.IsActive)
        {
            if (_targetIndex >= 0 && _targetIndex < items.Count)
            {
                var item = items[_targetIndex];
                _syncing = true;
                try
                {
                    if (VisibleSelection.Cast<FileSystemObject>().Any(x => x.Path == item.Path))
                    {
                        var match = VisibleSelection.Cast<FileSystemObject>().FirstOrDefault(x => x.Path == item.Path);
                        if (match is not null) VisibleSelection.Remove(match);
                    }
                    else
                    {
                        VisibleSelection.Add(item);
                    }
                }
                finally { _syncing = false; }
                SelectionChanged(VisibleView);
                e.Handled = true;
                return;
            }
        }
    }

    private bool MoveSelection(Key key)
    {
        var step = key switch
        {
            Key.Up => -1, Key.Down => 1,
            Key.Left when ViewModeIndex == 2 => -1, Key.Right when ViewModeIndex == 2 => 1, _ => 0
        };
        var items = GetDisplayItems();
        if (step == 0 || items.Count == 0) return false;
        var current = VisibleSelection.Cast<FileSystemObject>().FirstOrDefault();
        var index = current is null ? -1 : items.IndexOf(current);
        var next = index < 0 ? (step > 0 ? 0 : items.Count - 1) : Math.Clamp(index + step, 0, items.Count - 1);
        _anchorIndex = next;
        _targetIndex = next;
        SelectSingle(items[next]);
        return true;
    }

    private void OnTypeAhead(object? sender, TextInputEventArgs e)
    {
        if (e.Handled || e.Source is TextBox || string.IsNullOrEmpty(e.Text) || e.Text.Any(char.IsControl)) return;
        if (string.IsNullOrWhiteSpace(e.Text) && !_typeAhead.IsActive) return;
        var items = GetDisplayItems();
        var current = VisibleSelection.Cast<FileSystemObject>().FirstOrDefault();
        var target = _typeAhead.Find(e.Text, items.Select(item => item.Name).ToArray(), current is null ? -1 : items.IndexOf(current));
        e.Handled = true;
        if (target < 0) return;
        _anchorIndex = target;
        _targetIndex = target;
        SelectSingle(items[target]);
    }

    private void OnPanePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _typeAhead.Clear();
        Activate();
        if (e.Source is Visual source && _renameLayer.IsVisualAncestorOf(source)) return;
        var item = ItemAt(e.Source);
        TrackRenameClick(e, item);
        if (!IsKeyboardFocusWithin || IsRenaming) VisibleView.Focus();
        var point = e.GetCurrentPoint(this);
        _pendingSingleSelection = null;

        if (point.Properties.IsLeftButtonPressed)
        {
            _dragStart = e.GetPosition(this);
            _dragCandidate = item;
            _dragTrigger = e;
        }
        else
        {
            _dragCandidate = null;
            _dragTrigger = null;
        }

        if (item is null && ClearsSelection(point.Properties, e.KeyModifiers) && IsEmptySpace(e)) ClearSelection();

        if (point.Properties.IsRightButtonPressed)
        {
            if (item is null) return;
            if (!VisibleSelection.Cast<FileSystemObject>().Any(selected => selected.Path == item.Path))
            {
                SelectSingle(item);
                var items = GetDisplayItems();
                _anchorIndex = items.IndexOf(item);
                _targetIndex = _anchorIndex;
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
                    OpenRequested?.Invoke(this, new FileOpenRequestedEventArgs(item));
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
                if (_anchorIndex < 0 || _anchorIndex >= items.Count)
                    _anchorIndex = itemIndex;
                _targetIndex = itemIndex;
                SelectRange(_anchorIndex, _targetIndex);
                e.Handled = true;
            }
            else if (isPrimary)
            {
                _syncing = true;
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
                finally { _syncing = false; }
                SelectionChanged(VisibleView);
                _anchorIndex = itemIndex;
                _targetIndex = itemIndex;
                e.Handled = true;
            }
            else if (VisibleSelection.Count > 1 && SelectedMatch(item) is not null)
            {
                _pendingSingleSelection = item;
                e.Handled = true;
            }
            else
            {
                _anchorIndex = itemIndex;
                _targetIndex = itemIndex;
                SelectSingle(item);
                e.Handled = true;
            }
        }
    }

    private void OnPanePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        StartRenameDelay(e);
        var pending = _pendingSingleSelection;
        _pendingSingleSelection = null;
        _dragCandidate = null;
        _dragTrigger = null;
        if (pending is null || e.InitialPressMouseButton != MouseButton.Left || ExceedsDragThreshold(e.GetPosition(this))) return;
        if (SelectedMatch(pending) is not { } item) return;
        _anchorIndex = GetDisplayItems().IndexOf(item);
        _targetIndex = _anchorIndex;
        SelectSingle(item);
    }

    private FileSystemObject? SelectedMatch(FileSystemObject item) =>
        VisibleSelection.Cast<FileSystemObject>().FirstOrDefault(selected => PathSafety.Comparer.Equals(selected.Path, item.Path));

    private bool ExceedsDragThreshold(Point position) =>
        Math.Abs(position.X - _dragStart.X) >= 8 || Math.Abs(position.Y - _dragStart.Y) >= 8;

    private async void OnPanePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragCandidate is not { } candidate || _browser is not { IsBusy: false } browser) return;
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) { _dragCandidate = null; _pendingSingleSelection = null; return; }
        if (!ExceedsDragThreshold(e.GetPosition(this))) return;
        _dragCandidate = null;
        _pendingSingleSelection = null;
        var selected = browser.SelectedItems.Any(item => PathSafety.Comparer.Equals(item.Path, candidate.Path))
            ? browser.SelectedItems.Select(item => item.Path).ToArray()
            : new[] { candidate.Path };
        e.Handled = true;
        if (_dragTrigger is not { } trigger) return;
        try
        {
            var transfer = await CreateDragAsync(selected);
            // Looking up the files can outlast the drag gesture.
            if (!ReferenceEquals(_dragTrigger, trigger)) return;
            _dragTrigger = null;
            var effect = await DragDrop.DoDragDropAsync(trigger, transfer, DragDropEffects.Move | DragDropEffects.Copy);
            if (effect != DragDropEffects.Move) return;
            await Task.Delay(500);
            if (!browser.IsBusy) await browser.RefreshIfAffectedAsync([browser.CurrentPath]);
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Unable to drag files"); }
    }

    /// <summary>One entry per file for other apps. The first also carries the private format, which marks an internal drag.</summary>
    private async Task<DataTransfer> CreateDragAsync(string[] paths)
    {
        var text = string.Join('\n', paths);
        var first = DataTransferItem.Create(DragPathsFormat, text);
        first.SetText(text);
        var transfer = new DataTransfer();
        transfer.Add(first);
        var isFirst = true;
        foreach (var path in paths)
        {
            if (await FindStorageItem(path) is not { } file) continue;
            if (isFirst) first.SetFile(file);
            else transfer.Add(DataTransferItem.CreateFile(file));
            isFirst = false;
        }
        return transfer;
    }

    private async Task<IStorageItem?> FindStorageItemAsync(string path)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return null;
        return System.IO.Directory.Exists(path)
            ? await storage.TryGetFolderFromPathAsync(path) : await storage.TryGetFileFromPathAsync(path);
    }

    private bool TryGetDropPaths(DragEventArgs e, out string[] paths, out bool external)
    {
        paths = Array.Empty<string>();
        external = false;
        var data = e.DataTransfer;
        if (data is null) return false;
        if (data.Contains(DragPathsFormat) && data.TryGetValue(DragPathsFormat) is string raw && !string.IsNullOrWhiteSpace(raw))
        {
            paths = raw.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            return paths.Length > 0;
        }
        try
        {
            var files = data.TryGetFiles()?.Select(file => file.TryGetLocalPath())
                .Where(path => !string.IsNullOrWhiteSpace(path)).Cast<string>().ToArray();
            if (files is { Length: > 0 })
            {
                paths = files;
                external = true;
                return true;
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Debug(ex, "Unable to read dropped files");
        }
        return false;
    }

    private string? DropTargetFolder(DragEventArgs e)
    {
        var visual = this.GetVisualAt(e.GetPosition(this));
        var item = ItemAt(visual);
        if (item is { OpensAsFolder: true }) return item.Path;
        return _browser?.CurrentPath;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        SetDropTarget(null);
        if (_browser is null || _browser.IsBusy || !TryGetDropPaths(e, out var paths, out var external))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }
        var destination = DropTargetFolder(e);
        if (string.IsNullOrWhiteSpace(destination) || _browser.IsInTrash)
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }
        var copy = external || e.KeyModifiers.HasFlag(KeyModifiers.Alt) || _dragVolumes.AnyCrossVolume(paths, destination);
        if (!CanDrop(paths, destination, copy))
        {
            e.DragEffects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        var visual = this.GetVisualAt(e.GetPosition(this));
        var container = visual?.GetVisualAncestors().Prepend(visual).OfType<Control>()
            .FirstOrDefault(control => control is DataGridRow or ListBoxItem);
        SetDropTarget(container?.DataContext is FileSystemObject { OpensAsFolder: true } ? container : _paneBorder);
        e.DragEffects = copy ? DragDropEffects.Copy : DragDropEffects.Move;
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        OnDragLeave(sender, e);
        if (_browser is null || _browser.IsBusy || !TryGetDropPaths(e, out var paths, out var external)) return;
        var destination = DropTargetFolder(e);
        if (string.IsNullOrWhiteSpace(destination) || _browser.IsInTrash) return;
        var copy = external || e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        if (!copy && _dragVolumes.AnyCrossVolume(paths, destination))
        {
            copy = true;
            paths = paths.Where(path => !DragVolumeCache.IsAlreadyIn(path, destination)).ToArray();
        }
        if (!CanDrop(paths, destination, copy)) { e.DragEffects = DragDropEffects.None; e.Handled = true; return; }
        e.DragEffects = copy ? DragDropEffects.Copy : DragDropEffects.Move;
        e.Handled = true;
        try { await _browser.TransferPathsAsync(paths, destination, copy); }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Drop onto {Destination} failed", destination);
            _browser.StatusMessage = $"Drop failed: {ex.Message}";
        }
    }

    private void OnDragLeave(object? sender, RoutedEventArgs e)
    {
        SetDropTarget(null);
        _isDragInside = false;
        Dispatcher.UIThread.Post(() => { if (!_isDragInside) _dragVolumes.Clear(); });
    }

    private void SetDropTarget(Control? target)
    {
        if (ReferenceEquals(_dropTarget, target)) return;
        _dropTarget?.Classes.Remove("dropTarget");
        _dropTarget = target;
        _dropTarget?.Classes.Add("dropTarget");
    }

    private static bool CanDrop(IEnumerable<string> paths, string destination, bool copy)
    {
        try
        {
            var dest = PathSafety.FullPath(destination);
            foreach (var path in paths)
            {
                var source = PathSafety.FullPath(path);
                PathSafety.EnsureNotRoot(source);
                PathSafety.EnsureOutside(source, dest);
                if (!copy && PathSafety.Comparer.Equals(System.IO.Path.GetDirectoryName(source), dest)) return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is System.IO.IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    private static FileSystemObject? ItemAt(object? source)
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

    private void ClearSelection()
    {
        _anchorIndex = -1;
        _targetIndex = -1;
        _syncing = true;
        try { VisibleSelection.Clear(); }
        finally { _syncing = false; }
        SelectionChanged(VisibleView);
    }

    private void OnPrivacySettingsClick(object? sender, RoutedEventArgs e) => PrivacySettingsRequested?.Invoke(this, EventArgs.Empty);

    private ContextMenu CreateContextMenu(FileBrowserViewModel browser)
    {
        var menu = new ContextMenu { DataContext = browser };
        // The menu outlives any one selection, so selection-specific items are decided each time it opens.
        var conditional = new List<(Control Item, Func<bool> IsShown)>();
        var tagMenu = MenuItem("Tags", null, "IconFile");
        void AddWhen(Control item, Func<bool> isShown)
        {
            item.IsVisible = isShown();
            conditional.Add((item, isShown));
            menu.Items.Add(item);
        }
        bool HasSelection() => browser.SelectedItems.Count > 0;
        bool CanChangeSelection() => HasSelection() && !browser.IsInTrash;
        void AddForSelection(Control item) => AddWhen(item, HasSelection);
        void AddForChange(Control item) => AddWhen(item, CanChangeSelection);
        MenuItem Requested(string header, ExplorerAction action, string iconKey, string? availability = null) =>
            ActionItem(browser, header, action, iconKey, availability, () => ActionRequested?.Invoke(this, action));
        menu.Opening += (_, _) =>
        {
            Activate();
            RefreshItems();
        };
        void RefreshItems()
        {
            foreach (var (item, isShown) in conditional) item.IsVisible = isShown();
            FillTags();
        }
        _menuRefreshers[menu] = RefreshItems;
        void FillTags()
        {
            tagMenu.Items.Clear();
            var selected = browser.SelectedItems;
            foreach (var tag in FinderTag.Standard.Concat(selected.SelectMany(item => item.Tags)).DistinctBy(tag => tag.Name))
            {
                var item = new MenuItem
                {
                    Header = tag.Name, ToggleType = MenuItemToggleType.CheckBox,
                    IsChecked = selected.Count > 0 && selected.All(file => file.Tags.Any(existing => existing.Name == tag.Name)),
                    Icon = new Ellipse { Width = 10, Height = 10, Fill = tag.Brush }
                };
                item.Click += async (_, _) => await browser.ToggleTagAsync(tag);
                tagMenu.Items.Add(item);
            }
            var add = new MenuItem { Header = "New Tag…" };
            add.Click += async (_, _) => await browser.AddNewTagAsync();
            tagMenu.Items.Add(add);
        }
        FillTags();
        bool IsArchive() => browser.SelectedFile is { } file && MainWindowViewModel.IsSupportedArchive(file.Path);
        AddForSelection(ActionItem(browser, "Open", ExplorerAction.Open, "IconFile", "HasSingleSelection", () =>
        {
            if (browser.SelectedItems.Count == 1)
                OpenRequested?.Invoke(this, new FileOpenRequestedEventArgs(browser.SelectedItems[0]));
        }));
        AddWhen(Requested("Open in New Tab", ExplorerAction.OpenInNewTab, "IconNewTab"), () => browser.SelectedFile is { OpensAsFolder: true });
        if (ExplorerShortcuts.IsMacOS) AddForSelection(Requested("Quick Look", ExplorerAction.QuickLook, "IconFile"));
        AddWhen(ActionItem(browser, "Show Package Contents", null, "IconFolder", "HasSingleSelection", async () =>
        {
            if (browser.SelectedFile is { IsPackage: true } package) await browser.NavigateToAsync(package.Path);
        }), () => browser.SelectedFile is { IsPackage: true });
        AddWhen(Requested("Open With…", ExplorerAction.OpenWith, "IconFile"),
            () => browser.SelectedFile is { OpensAsFolder: false } && ExternalAppService.Platform != HostPlatform.Other);
        AddWhen(ActionItem(browser, "Open Archive", ExplorerAction.Open, "IconFile", "HasSingleSelection", () =>
            ArchiveRequested?.Invoke(this, EventArgs.Empty)), IsArchive);
        AddWhen(ActionItem(browser, "Extract Archive…", null, "IconFile", "HasSingleSelection", () =>
            ArchiveExtractRequested?.Invoke(this, EventArgs.Empty)), IsArchive);
        AddWhen(ActionItem(browser, "Create Archive…", null, "IconFile", "CanOperateOnSelection", () =>
            ArchiveCreateRequested?.Invoke(this, EventArgs.Empty)), CanChangeSelection);
        AddWhen(ActionItem(browser, "Show in Enclosing Folder", null, "IconFolder", "HasSingleSelection", async () =>
        {
            if (browser.SelectedFile is { } result) await browser.ShowInEnclosingFolderAsync(result.Path);
        }), () => browser is { IsShowingSearchResults: true, SelectedFile: not null });
        AddForSelection(Requested(ExternalAppService.Platform switch
        {
            HostPlatform.MacOS => "Reveal in Finder", HostPlatform.Windows => "Show in File Explorer", _ => "Open Containing Folder"
        }, ExplorerAction.Reveal, "IconFolder", "HasSingleSelection"));
        menu.Items.Add(Requested("Open in Terminal", ExplorerAction.OpenTerminal, "IconFile"));
        menu.Items.Add(Requested("Disk Usage…", ExplorerAction.DiskUsage, "IconFolder"));
        AddWhen(tagMenu, () => browser.SupportsTags && HasSelection());
        menu.Items.Add(new Separator());
        AddForSelection(CommandItem(browser, "Cut", ExplorerAction.Cut, "IconCut", "CutCommand"));
        AddForSelection(CommandItem(browser, "Copy", ExplorerAction.Copy, "IconCopy", "CopyCommand"));
        AddForSelection(PathItem(browser, "Copy path", false));
        AddForSelection(PathItem(browser, "Copy relative path", true));
        menu.Items.Add(CommandItem(browser, "Paste", ExplorerAction.Paste, "IconPaste", "PasteCommand"));
        AddForChange(Requested("Duplicate", ExplorerAction.Duplicate, "IconCopy", "CanOperateOnSelection"));
        AddForSelection(new Separator());
        AddForChange(ActionItem(browser, "Rename…", ExplorerAction.Rename, "IconRename", "CanOperateOnSelection", () => RenameRequested?.Invoke(this, EventArgs.Empty)));
        AddWhen(ActionItem(browser, "Put Back", null, "IconFolder", "CanPutBack", () => PutBackRequested?.Invoke(this, EventArgs.Empty)),
            () => HasSelection() && browser.IsInTrash);
        AddForChange(ActionItem(browser, "Move to Trash", ExplorerAction.Delete, "IconDelete", "CanOperateOnSelection", () => TrashRequested?.Invoke(this, EventArgs.Empty)));
        AddForChange(ActionItem(browser, "Permanently delete…", ExplorerAction.PermanentDelete, "IconDelete", "CanOperateOnSelection", () => DeleteRequested?.Invoke(this, EventArgs.Empty)));
        AddWhen(ActionItem(browser, "Delete Immediately…", ExplorerAction.PermanentDelete, "IconDelete", "CanOperateOnSelection", () => DeleteRequested?.Invoke(this, EventArgs.Empty)),
            () => HasSelection() && browser.IsInTrash);
        AddWhen(ActionItem(browser, "Empty Trash…", null, "IconDelete", "CanEmptyTrash", () => EmptyTrashRequested?.Invoke(this, EventArgs.Empty)),
            () => browser.IsTrash);
        AddForSelection(ActionItem(browser, "Properties", ExplorerAction.Properties, "IconFile", "HasSingleSelection", () => PropertiesRequested?.Invoke(this, EventArgs.Empty)));
        menu.Items.Add(new Separator());
        var newFolder = ActionItem(browser, "New folder…", ExplorerAction.NewFolder, "IconNewFolder", null, () => NewFolderRequested?.Invoke(this, EventArgs.Empty));
        newFolder.Bind(IsEnabledProperty, new Binding(nameof(FileBrowserViewModel.CanCreate)) { Source = browser });
        menu.Items.Add(newFolder);
        var newFile = Requested("New file…", ExplorerAction.NewFile, "IconFile");
        newFile.Bind(IsEnabledProperty, new Binding(nameof(FileBrowserViewModel.CanCreate)) { Source = browser });
        menu.Items.Add(newFile);
        return menu;
    }

    private MenuItem PathItem(FileBrowserViewModel browser, string header, bool relative)
    {
        var item = MenuItem(header, null, "IconCopy");
        item.Bind(IsEnabledProperty, new Binding(nameof(FileBrowserViewModel.CanOperateOnSelection)) { Source = browser });
        item.Click += async (_, _) =>
        {
            Activate();
            try
            {
                var clipboard = TopLevel.GetTopLevel(this)?.Clipboard
                    ?? throw new InvalidOperationException("The operating system clipboard is unavailable.");
                var paths = browser.SelectedItems.Select(selected => relative
                    ? System.IO.Path.GetRelativePath(browser.CurrentPath, selected.Path)
                    : System.IO.Path.GetFullPath(selected.Path)).ToArray();
                if (paths.Length == 0) return;
                await clipboard.SetTextAsync(string.Join(Environment.NewLine, paths));
                await browser.RefreshClipboardAvailabilityAsync();
                browser.StatusMessage = relative ? "Copied relative path" : "Copied path";
            }
            catch (Exception ex)
            {
                browser.StatusMessage = $"Could not copy path: {ex.Message}";
            }
        };
        return item;
    }

    private MenuItem MenuItem(string header, ExplorerAction? action, string iconKey)
    {
        var icon = new Path
        {
            Data = (Geometry)Application.Current!.FindResource(iconKey)!, Width = 16, Height = 16,
            Stretch = Stretch.Uniform, StrokeThickness = 0
        };
        icon.Bind(Shape.FillProperty, this.GetResourceObservable("ExplorerTextBrush"));
        var label = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinWidth = 230 };
        label.Children.Add(new TextBlock { Text = header });
        var hint = new TextBlock { Text = action is { } shortcut ? ExplorerShortcuts.GetHint(shortcut) : string.Empty, Margin = new Thickness(20, 0, 0, 0), Opacity = 0.65 };
        Grid.SetColumn(hint, 1);
        label.Children.Add(hint);
        var item = new MenuItem { Header = label, Icon = icon };
        AutomationProperties.SetName(item, header);
        return item;
    }

    private MenuItem ActionItem(FileBrowserViewModel browser, string header, ExplorerAction? shortcut,
        string iconKey, string? availability, Action action)
    {
        var item = MenuItem(header, shortcut, iconKey);
        if (availability is not null) item.Bind(IsEnabledProperty, new Binding(availability) { Source = browser });
        item.Click += (_, _) => { Activate(); action(); };
        return item;
    }

    private MenuItem CommandItem(FileBrowserViewModel browser, string header, ExplorerAction shortcut,
        string iconKey, string command)
    {
        var item = MenuItem(header, shortcut, iconKey);
        // Popup roots do not inherit a reliable pane DataContext. Always target the owner.
        item.Bind(Avalonia.Controls.MenuItem.CommandProperty, new Binding(command) { Source = browser });
        return item;
    }
}
