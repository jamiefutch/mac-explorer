using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using MacExplorer.Dialogs;
using MacExplorer.Input;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using MacExplorer.Views;

namespace MacExplorer;

public partial class MainWindow : Window
{
    private readonly ExplorerDialogService _dialogs;
    private SidebarItem? _sidebarContextItem;
    private readonly List<AsyncRelayCommand> _menuCommands = new();
    private MainWindowViewModel? _configuredViewModel;
    private FileBrowserViewModel? _leftBrowserSubscription;
    private FileBrowserViewModel? _rightBrowserSubscription;
    private NativeMenuItem? _dualPaneMenu;
    private Flyout? _themeFlyout;
    private TextBox? _themeFilterBox;
    private ListBox? _themeListBox;
    private readonly List<ThemePickerItem> _allThemePickerItems = new();
    private bool _themeMenuReady;
    private bool _themeSelecting;
    private NativeMenuItem? _statusMessagesMenu;
    private NativeMenuItem? _liveRefreshMenu;
    private NativeMenuItem? _minimizeMenu;
    private NativeMenuItem? _fullScreenMenu;
    private NativeMenuItem? _prevTabMenu;
    private NativeMenuItem? _nextTabMenu;
    private NativeMenuItem? _moveTabToWindowMenu;
    private NativeMenuItem? _bringAllToFrontMenu;
    private NativeMenuItem? _previewMenu;
    private NativeMenuItem? _gitStatusMenu;
    private NativeMenuItem? _folderSizesMenu;
    private NativeMenuItem? _restoreSessionMenu;
    private NativeMenu? _windowMenu;
    private int _windowListStartIndex;
    private readonly List<NativeMenuItem> _viewItems = new();
    private readonly Dictionary<string, NativeMenuItem> _columnItems = new(StringComparer.Ordinal);

    private sealed record ThemePickerItem(string Id, string Name, string Group, bool IsSelected)
    {
        public string DisplayLabel => IsSelected ? $"✓  {Name}" : $"     {Name}";
        public string GroupLabel => Group;
    }

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        _dialogs = new ExplorerDialogService(this);
        _dialogs.ArchiveBusyChanged += (_, _) => ViewModel?.NotifyRunningOperation();
        DataContextChanged += (_, _) => ConfigureViewModel();
        Opened += OnOpened;
        Closing += OnWindowClosing;
        Closed += (_, _) =>
        {
            if (_configuredViewModel is { } vm)
            {
                vm.CloseWindowRequested -= OnCloseWindowRequested;
                vm.PropertyChanged -= OnViewModelChanged;
                UnsubscribeBrowsers();
                vm.SaveSession();
                vm.Dispose();
            }
        };
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        // Avalonia 12 marks Enter/Space handled when a ListBoxItem updates selection, so the
        // sidebar activation handler must also observe already-handled key events.
        this.FindControl<ListBox>("SidebarList")?.AddHandler(KeyDownEvent, OnSidebarKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
        ConfigureQuickAccess();
        InitializeLayout();
        AddHandler(GotFocusEvent, (_, _) => UpdateMenuState(), RoutingStrategies.Bubble);
        Activated += OnWindowActivated;
        CreateNativeMenus();
        BuildThemeMenu();
        PropertyChanged += OnWindowPropertyChanged;
        PositionChanged += OnWindowPositionChanged;
        if (App.Windows is { } windows)
        {
            windows.Register(this);
            windows.Changed += OnWindowRegistryChanged;
            RebuildWindowListMenu();
        }
        Closed += (_, _) =>
        {
            PropertyChanged -= OnWindowPropertyChanged;
            PositionChanged -= OnWindowPositionChanged;
            if (App.Windows is { } w)
                w.Changed -= OnWindowRegistryChanged;
        };
        if (App.Themes is { } themes)
        {
            themes.Changed += OnThemesChanged;
            themes.Reloaded += OnThemesReloaded;
            Closed += (_, _) =>
            {
                themes.Changed -= OnThemesChanged;
                themes.Reloaded -= OnThemesReloaded;
                themes.CancelPreview();
            };
        }
    }

    public MainWindow(MainWindowViewModel viewModel) : this()
    {
        DataContext = viewModel;
        RestoreLayout();
    }

    private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

    private void ConfigureViewModel()
    {
        if (_configuredViewModel is not null)
        {
            _configuredViewModel.CloseWindowRequested -= OnCloseWindowRequested;
            _configuredViewModel.PropertyChanged -= OnViewModelChanged;
            UnsubscribeBrowsers();
        }
        _configuredViewModel = ViewModel;
        if (ViewModel is not { } vm) return;
        vm.ConfigureDialogs(_dialogs);
        vm.CloseWindowRequested += OnCloseWindowRequested;
        vm.PropertyChanged += OnViewModelChanged;
        SubscribeBrowsers(vm);
        Title = vm.Title;
        UpdateFolderColumns();
        UpdateMenuState();
    }

    private void OnCloseWindowRequested(object? sender, EventArgs e) => Close();

    internal bool HasRunningOperation => ViewModel?.HasRunningOperation == true;
    private static bool IsLastWindow => App.Windows is not { Windows.Count: > 1 };
    private bool MustStopBeforeClosing => ViewModel is { } vm && (vm.HasRunningArchive || (IsLastWindow && vm.HasRunningOperation));
    internal IExplorerDialogService Dialogs => _dialogs;
    internal Task<bool>? PendingStop => ViewModel?.PendingStop;
    internal void BringForward()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        OwnedWindows.LastOrDefault()?.Activate();
    }

    internal bool IsOnlyCopying => ViewModel?.IsOnlyCopying == true;
    internal Task<bool> ConfirmQuitAsync(bool copying, Func<Task<bool>> stopAll)
    {
        if (ViewModel is not { } vm) return Task.FromResult(false);
        BringForward();
        return vm.ConfirmStopAsync(StopOperationScope.Application, copying, stopAll);
    }
    internal Task<bool> StopOperationsAsync() => ViewModel?.StopOperationsAsync() ?? Task.FromResult(true);

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (e.Cancel) return;
        if (!MustStopBeforeClosing)
        {
            SaveLayout();
            return;
        }
        e.Cancel = true;
        Dispatcher.UIThread.Post(async () => await RunGuardedAsync(ConfirmAndCloseAsync));
    }

    private async Task ConfirmAndCloseAsync()
    {
        if (ViewModel is not { } vm || !IsVisible) return;
        if (MustStopBeforeClosing && !await vm.ConfirmStopAsync(StopOperationScope.Window, IsLastWindow ? null : false,
                IsLastWindow ? null : vm.StopArchiveAsync)) return;
        Close();
    }

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (ViewModel is { } vm)
        {
            if (e.PropertyName == nameof(MainWindowViewModel.Title)) Title = vm.Title;
            if (e.PropertyName == nameof(MainWindowViewModel.IsDualPaneVisible)) UpdateFolderColumns();
            if (e.PropertyName == nameof(MainWindowViewModel.ActiveTab))
            {
                SubscribeBrowsers(vm);
                Avalonia.Threading.Dispatcher.UIThread.Post(FocusActivePane);
            }
        }
        UpdateMenuState();
    }
    private void OnBrowserChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => UpdateMenuState();

    private async void OnWindowActivated(object? sender, EventArgs e)
    {
        UpdateMenuState();
        Avalonia.Threading.Dispatcher.UIThread.Post(() => MacWindowMenuShortcutHelper.TryApplyFinderWindowShortcuts());
        if (ViewModel is not { } vm) return;
        await Task.WhenAll(vm.Tabs.SelectMany(tab => new[]
        {
            tab.LeftBrowser.RefreshClipboardAvailabilityAsync(),
            tab.RightBrowser.RefreshClipboardAvailabilityAsync()
        }));
    }

    private void SubscribeBrowsers(MainWindowViewModel vm)
    {
        UnsubscribeBrowsers();
        _leftBrowserSubscription = vm.LeftBrowser;
        _rightBrowserSubscription = vm.RightBrowser;
        _leftBrowserSubscription.PropertyChanged += OnBrowserChanged;
        _rightBrowserSubscription.PropertyChanged += OnBrowserChanged;
    }

    private void UnsubscribeBrowsers()
    {
        if (_leftBrowserSubscription is not null) _leftBrowserSubscription.PropertyChanged -= OnBrowserChanged;
        if (_rightBrowserSubscription is not null) _rightBrowserSubscription.PropertyChanged -= OnBrowserChanged;
        _leftBrowserSubscription = null;
        _rightBrowserSubscription = null;
    }

    private void UpdateFolderColumns()
    {
        // Grid.ColumnDefinitions is a CLR collection, not an Avalonia bindable property.
        if (this.FindControl<Grid>("FolderGrid") is not { } grid || ViewModel is not { } vm) return;
        CapturePaneSplit();
        grid.ColumnDefinitions = vm.FolderColumns;
        ApplyPaneSplit();
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        Activated += (_, _) => _ = ViewModel?.RefreshMarksAsync();
        MacApplicationIconHelper.TrySetApplicationIcon();
        ConfigureViewModel();
        Avalonia.Threading.Dispatcher.UIThread.Post(() => MacWindowMenuShortcutHelper.TryApplyFinderWindowShortcuts());
        if (App.Themes?.TakeStartupError() is { } themeError)
            await _dialogs.ShowMessageAsync("Could not load themes", $"{themeError}\n\nEdit themes.json and choose Reload Themes to try again.");
        await RunGuardedAsync(async () => { if (ViewModel is { } vm) await vm.InitializeAsync(); });
        if (FocusedControl is null || ReferenceEquals(FocusedControl, this)) FocusActivePane();
        if (Program.ScreenshotPath is { } capturePath)
            _ = CaptureForDiagnosticsAsync(capturePath);
    }

    // Dev-only self-capture: renders this window's own pixels (no screen-recording permission needed).
    private async Task CaptureForDiagnosticsAsync(string path)
    {
        try
        {
            // Allow bindings and initial folder load to settle before rendering.
            if (Program.DiagnosticDualPane && ViewModel is { } vm)
                await ExplorerShortcuts.ExecuteAsync(vm.ToggleDualPaneCommand);
            await Task.Delay(1200);
            var scaling = RenderScaling > 0 ? RenderScaling : 1;
            var size = new Avalonia.PixelSize(
                Math.Max(1, (int)Math.Ceiling(ClientSize.Width * scaling)),
                Math.Max(1, (int)Math.Ceiling(ClientSize.Height * scaling)));
            using var frame = new Avalonia.Media.Imaging.RenderTargetBitmap(size, new Avalonia.Vector(96 * scaling, 96 * scaling));
            frame.Render(this);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            frame.Save(path, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Diagnostic capture failed");
        }
        finally
        {
            if (Program.ExitAfterCapture)
                Avalonia.Threading.Dispatcher.UIThread.Post(Close);
        }
    }

    private async Task RunGuardedAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) { if (ViewModel is { } vm) vm.ActiveBrowser.StatusMessage = ex.Message; }
        finally { UpdateMenuState(); }
    }

    private async Task ExecuteCommandAsync(ICommand? command)
    {
        if (command is not null) await RunGuardedAsync(() => ExplorerShortcuts.ExecuteAsync(command));
    }

    private void OnPaneActivated(object? sender, EventArgs e)
    {
        if (sender is FolderPaneView { DataContext: FileBrowserViewModel browser }) ViewModel?.ActivateBrowser(browser);
    }
    private async void OnPaneOpenRequested(object? sender, FileOpenRequestedEventArgs e)
    {
        if (sender is FolderPaneView { DataContext: FileBrowserViewModel browser } && ViewModel is { } vm)
            await RunGuardedAsync(() => vm.OpenItemAsync(browser, e.Item));
    }
    private async void OnPaneActionRequested(object? sender, ExplorerAction action)
    {
        OnPaneActivated(sender, EventArgs.Empty);
        if (action == ExplorerAction.QuickLook && sender is FolderPaneView pane)
        {
            await RunGuardedAsync(pane.QuickLook.ToggleAsync);
            return;
        }
        // A menu choice is explicit, so it runs even while the address box still has focus.
        if (ViewModel is { } vm) await ExecuteCommandAsync(CommandFor(vm, vm.ActiveBrowser, action));
    }
    private async void OnPaneRenameRequested(object? sender, EventArgs e)
    {
        OnPaneActivated(sender, e);
        await ExecuteCommandAsync(ViewModel?.RenameCommand);
    }
    private async void OnPaneDeleteRequested(object? sender, EventArgs e)
    {
        OnPaneActivated(sender, e);
        await ExecuteCommandAsync(ViewModel?.PermanentlyDeleteCommand);
    }
    private async void OnPaneTrashRequested(object? sender, EventArgs e)
    {
        OnPaneActivated(sender, e);
        await ExecuteCommandAsync(ViewModel?.DeleteCommand);
    }
    private async void OnPanePutBackRequested(object? sender, EventArgs e)
    {
        OnPaneActivated(sender, e);
        await RunGuardedAsync(() => ExecuteCommandAsync(ViewModel?.PutBackCommand));
    }
    private void OnPanePrivacySettingsRequested(object? sender, EventArgs e)
    {
        OnPaneActivated(sender, e);
        ViewModel?.OpenPrivacySettings();
    }
    private async void OnPaneEmptyTrashRequested(object? sender, EventArgs e)
    {
        OnPaneActivated(sender, e);
        await ExecuteCommandAsync(ViewModel?.EmptyTrashCommand);
    }
    private async void OnPanePropertiesRequested(object? sender, EventArgs e)
    {
        OnPaneActivated(sender, e);
        await ExecuteCommandAsync(ViewModel?.PropertiesCommand);
    }
    private async void OnPaneNewFolderRequested(object? sender, EventArgs e)
    {
        OnPaneActivated(sender, e);
        await ExecuteCommandAsync(ViewModel?.NewFolderCommand);
    }
    private async void OnPaneArchiveRequested(object? sender, EventArgs e)
    {
        OnPaneActivated(sender, e);
        if (ViewModel is { } vm) await vm.OpenArchiveAsync(vm.ActiveBrowser);
    }
    private async void OnPaneArchiveExtractRequested(object? sender, EventArgs e)
    {
        OnPaneActivated(sender, e);
        if (ViewModel is { } vm) await vm.ExtractArchiveAsync(vm.ActiveBrowser);
    }
    private async void OnPaneArchiveCreateRequested(object? sender, EventArgs e)
    {
        OnPaneActivated(sender, e);
        if (ViewModel is { } vm) await vm.CreateArchiveAsync(vm.ActiveBrowser);
    }

    private void ConfigureQuickAccess()
    {
        if (this.FindControl<ListBox>("SidebarList") is not { } sidebar) return;
        var menu = new ContextMenu();
        var eject = new MenuItem { Header = "Eject" };
        var add = new MenuItem { Header = "Add Quick Access Shortcut…" };
        var remove = new MenuItem { Header = "Remove from Quick Access" };
        eject.Click += async (_, _) => await RunGuardedAsync(() => ViewModel?.EjectDriveAsync(_sidebarContextItem) ?? Task.CompletedTask);
        add.Click += async (_, _) =>
        {
            try
            {
                var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                    { Title = "Add Quick Access Shortcut", AllowMultiple = true });
                ViewModel?.AddQuickAccessPaths(folders.Select(folder => folder.TryGetLocalPath()).OfType<string>());
            }
            catch (Exception ex) { if (ViewModel is { } vm) vm.ActiveBrowser.StatusMessage = $"Could not add shortcut: {ex.Message}"; }
        };
        var emptyTrash = new MenuItem { Header = "Empty Trash…" };
        emptyTrash.Click += async (_, _) => await ExecuteCommandAsync(ViewModel?.EmptyTrashCommand);
        var finder = new MenuItem { Header = "Open in Finder" };
        finder.Click += (_, _) => ViewModel?.OpenTrashInFinder(_sidebarContextItem);
        remove.Click += (_, _) => ViewModel?.RemoveQuickAccessItem(_sidebarContextItem);
        menu.Items.Add(eject);
        menu.Items.Add(emptyTrash);
        menu.Items.Add(finder);
        menu.Items.Add(add);
        menu.Items.Add(remove);
        menu.Opening += (_, _) =>
        {
            eject.IsVisible = ViewModel?.CanEject(_sidebarContextItem) == true;
            emptyTrash.IsVisible = finder.IsVisible = _sidebarContextItem?.ItemType == SidebarItemType.Trash;
            remove.IsVisible = _sidebarContextItem?.IsUserAdded == true;
        };
        sidebar.ContextMenu = menu;
        // Without a position the menu was requested by keyboard, for the selected row.
        sidebar.AddHandler(ContextRequestedEvent, (sender, e) => _sidebarContextItem = e.TryGetPosition(sidebar, out _)
            ? (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault()?.DataContext as SidebarItem
            : sidebar.SelectedItem as SidebarItem, RoutingStrategies.Tunnel);
        DragDrop.SetAllowDrop(sidebar, true);
        sidebar.AddHandler(DragDrop.DragOverEvent, OnQuickAccessDragOver);
        sidebar.AddHandler(DragDrop.DropEvent, OnQuickAccessDrop);
    }

    private static string[] QuickAccessDropPaths(DragEventArgs e)
    {
        var data = e.DataTransfer;
        if (data is null) return Array.Empty<string>();
        try
        {
            if (data.Contains(FolderPaneView.DragPathsFormat) && data.TryGetValue(FolderPaneView.DragPathsFormat) is string raw)
                return raw.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(Directory.Exists).ToArray();
            return data.TryGetFiles()?.Select(file => file.TryGetLocalPath()).OfType<string>()
                .Where(Directory.Exists).ToArray() ?? Array.Empty<string>();
        }
        catch (Exception ex)
        {
            Serilog.Log.Debug(ex, "Unable to read quick access drop");
            return Array.Empty<string>();
        }
    }

    private void OnQuickAccessDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = QuickAccessDropPaths(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnQuickAccessDrop(object? sender, DragEventArgs e)
    {
        var paths = QuickAccessDropPaths(e);
        e.DragEffects = paths.Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        if (paths.Length > 0) ViewModel?.AddQuickAccessPaths(paths);
        e.Handled = true;
    }

    private async void OnSidebarTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is not Avalonia.Visual visual) return;
        var item = visual.GetVisualAncestors().Prepend(visual).OfType<ListBoxItem>()
            .FirstOrDefault()?.DataContext as SidebarItem;
        if (item is null || ViewModel is not { } vm) return;
        e.Handled = true;
        await RunGuardedAsync(() => ExplorerShortcuts.ExecuteAsync(vm.ActivateSidebarItemCommand, item));
    }

    private async void OnSidebarKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Enter or Key.Space)
            || sender is not ListBox { SelectedItem: SidebarItem item } || ViewModel is not { } vm) return;
        e.Handled = true;
        await RunGuardedAsync(() => ExplorerShortcuts.ExecuteAsync(vm.ActivateSidebarItemCommand, item));
    }

    private async void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm || e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key == Key.Enter) { e.Handled = true; await ExecuteCommandAsync(vm.ActiveBrowser.SearchCommand); }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            await ExecuteCommandAsync(vm.ActiveBrowser.CancelSearchCommand);
            vm.ActiveBrowser.SearchQuery = string.Empty;
            FocusActivePane();
        }
    }

    private Control? FocusedControl => FocusManager?.GetFocusedElement() as Control;
    private TextBox? FocusedTextBox => FocusedControl as TextBox
        ?? FocusedControl?.GetVisualAncestors().OfType<TextBox>().FirstOrDefault();
    private bool IsEditing => FocusedControl is { } focused &&
        (focused is TextBox or NumericUpDown or ComboBox
         || focused.GetVisualAncestors().Any(control => control is TextBox or NumericUpDown or ComboBox));
    private FolderPaneView? FocusedPane => FocusedControl as FolderPaneView
        ?? FocusedControl?.GetVisualAncestors().OfType<FolderPaneView>().FirstOrDefault();
    private FolderPaneView? ActivePane => this.GetVisualDescendants().OfType<FolderPaneView>()
        .FirstOrDefault(pane => pane.DataContext == ViewModel?.ActiveBrowser);

    private async void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || !ExplorerShortcuts.TryResolve(e, out var action)) return;
        if (action == ExplorerAction.FillWindow && IsEditing) return;
        if (!ExplorerShortcuts.IsGlobal(action) && (IsEditing || (action == ExplorerAction.Open && FocusedPane is null))) return;
        e.Handled = true;
        await RunGuardedAsync(() => ExecuteActionAsync(action));
    }

    private async Task ExecuteActionAsync(ExplorerAction action)
    {
        if (ViewModel is not { } vm) return;
        if (action == ExplorerAction.FocusAddress) { FocusAddressBox(); return; }
        if (action == ExplorerAction.FocusSearch) { FocusSearchBox(); return; }
        if (action == ExplorerAction.TogglePreview) { vm.TogglePreviewCommand.Execute(null); return; }
        if (action == ExplorerAction.QuickJump) { await vm.QuickJumpCommand.ExecuteAsync(null); return; }
        if (action == ExplorerAction.QuickLook) { if ((FocusedPane ?? ActivePane)?.QuickLook is { } quickLook) await quickLook.ToggleAsync(); return; }
        if (action == ExplorerAction.FilterFolder) { (FocusedPane ?? ActivePane)?.ShowFilter(); return; }
        if (action == ExplorerAction.ToggleHiddenFiles) { vm.ToggleShowDotFilesCommand.Execute(null); return; }
        if (action == ExplorerAction.ToggleStatusMessages) { vm.ToggleShowStatusMessagesCommand.Execute(null); return; }
        if (action == ExplorerAction.FocusQuickAccess) { FocusQuickAccess(); return; }
        if (action == ExplorerAction.ToggleQuickAccess) { ToggleQuickAccessFocus(); return; }
        if (action == ExplorerAction.NewTab) { await ExplorerShortcuts.ExecuteAsync(vm.NewTabCommand); return; }
        if (action == ExplorerAction.CloseTab)
        {
            if (vm.Tabs.Count == 1)
            {
                if (vm.HasRunningOperation || (!vm.ActiveBrowser.IsBusy && !vm.RightBrowser.IsBusy)) Close();
            }
            else if (vm.CloseTabCommand.CanExecute(vm.ActiveTab))
            {
                await vm.CloseTabCommand.ExecuteAsync(vm.ActiveTab);
            }
            return;
        }
        if (action == ExplorerAction.NextTab) { vm.ActivateAdjacentTab(1); return; }
        if (action == ExplorerAction.PreviousTab) { vm.ActivateAdjacentTab(-1); return; }
        if (action == ExplorerAction.NewWindow)
        {
            if (vm.CanCreateNewWindow) new MainWindow(vm.CreateNewWindowViewModel()).Show();
            return;
        }
        if (action == ExplorerAction.OpenSettings) { (Avalonia.Application.Current as App)?.ShowSettings(); return; }
        if (action == ExplorerAction.MinimizeWindow) { WindowRegistryService.Minimize(this); return; }
        if (action == ExplorerAction.FillWindow) { App.Windows?.Fill(this); return; }
        if (action == ExplorerAction.ToggleFullScreen) { WindowRegistryService.ToggleFullScreen(this); return; }
        if (action == ExplorerAction.CycleWindows) { App.Windows?.CycleWindows(this); return; }
        if (action == ExplorerAction.ContextMenu && this.FindControl<ListBox>("SidebarList") is { IsKeyboardFocusWithin: true } sidebar)
        {
            var row = sidebar.SelectedItem is { } selected ? sidebar.ContainerFromItem(selected) : null;
            (row ?? sidebar).RaiseEvent(new ContextRequestedEventArgs());
            return;
        }
        if (action == ExplorerAction.ContextMenu) { (FocusedPane ?? ActivePane)?.OpenSelectionContextMenu(); return; }
        if (!ExplorerShortcuts.IsGlobal(action))
        {
            if (IsEditing)
            {
                if (FocusedTextBox is not { } text) return;
                switch (action)
                {
                    case ExplorerAction.Copy: text.Copy(); break;
                    case ExplorerAction.Cut: text.Cut(); break;
                    case ExplorerAction.Paste: text.Paste(); break;
                    case ExplorerAction.SelectAll: text.SelectAll(); break;
                }
                return;
            }
            if (FocusedPane is { DataContext: FileBrowserViewModel paneBrowser })
                vm.ActivateBrowser(paneBrowser);
        }
        var browser = vm.ActiveBrowser;
        if (action == ExplorerAction.SelectAll)
        {
            // The focused pane observes browser selection and synchronizes its visible
            // DataGrid/ListBox. Do not select hidden presentations independently.
            browser.SetSelectedItems(browser.Files.ToArray());
            return;
        }
        var command = CommandFor(vm, browser, action);
        if (command is not null) await ExplorerShortcuts.ExecuteAsync(command);
    }

    private static ICommand? CommandFor(MainWindowViewModel vm, FileBrowserViewModel browser, ExplorerAction action) => action switch
        {
            ExplorerAction.Back => browser.GoBackCommand, ExplorerAction.Forward => browser.GoForwardCommand,
            ExplorerAction.Up => browser.UpCommand, ExplorerAction.Refresh => browser.RefreshCommand,
            ExplorerAction.Copy => browser.CopyCommand, ExplorerAction.Cut => browser.CutCommand,
            ExplorerAction.Paste => browser.PasteCommand, ExplorerAction.Open => vm.OpenCommand,
            ExplorerAction.Rename => vm.RenameCommand, ExplorerAction.Delete => vm.DeleteCommand,
            ExplorerAction.PermanentDelete => vm.PermanentlyDeleteCommand,
            ExplorerAction.Undo => browser.UndoCommand, ExplorerAction.Redo => browser.RedoCommand,
            ExplorerAction.Properties => vm.PropertiesCommand,
            ExplorerAction.NewFolder => vm.NewFolderCommand,
            ExplorerAction.CopyToOtherPane => vm.CopyToOtherPaneCommand,
            ExplorerAction.MoveToOtherPane => vm.MoveToOtherPaneCommand,
            ExplorerAction.NewFile => vm.NewFileCommand, ExplorerAction.Duplicate => vm.DuplicateCommand,
            ExplorerAction.OpenInNewTab => vm.OpenInNewTabCommand, ExplorerAction.OpenWith => vm.OpenWithCommand,
            ExplorerAction.Reveal => vm.RevealCommand, ExplorerAction.OpenTerminal => vm.OpenTerminalCommand,
            ExplorerAction.DiskUsage => vm.DiskUsageCommand,
            ExplorerAction.ClearMessages => browser.ClearMessagesCommand, _ => null
        };

    private void FocusAddressBox()
    {
        var pane = FocusedPane ?? ActivePane;
        if (pane is null) return;
        var text = pane.FindControl<TextBox>("PaneAddressTextBox");
        text?.Focus();
    }

    public async Task HandlePaneAddressKeyAsync(FolderPaneView pane, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || pane.DataContext is not FileBrowserViewModel browser
            || ViewModel is not { } vm) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await RunGuardedAsync(() => vm.NavigateAddressAsync(browser));
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            vm.RestoreAddress(browser);
            FocusPaneContents(pane);
        }
    }

    public void FocusPaneContents(FolderPaneView pane)
    {
        var selector = pane.GetVisualDescendants().OfType<Control>()
            .FirstOrDefault(control => (control is DataGrid or ListBox) && control.IsVisible
                && control.GetVisualAncestors().OfType<Control>().All(ancestor => ancestor.IsVisible));
        if (selector is not null) selector.Focus(); else pane.Focus();
    }
    private void FocusSearchBox()
    {
        var text = this.FindControl<TextBox>("SearchTextBox");
        text?.Focus();
        text?.SelectAll();
    }

    private void ToggleQuickAccessFocus()
    {
        var sidebar = this.FindControl<ListBox>("SidebarList");
        if (sidebar is null) return;
        if (sidebar.IsKeyboardFocusWithin)
        {
            FocusActivePane();
            return;
        }
        FocusQuickAccess();
    }

    private void FocusQuickAccess()
    {
        if (this.FindControl<ListBox>("SidebarList") is not { } sidebar) return;
        // Selection is chrome state: choosing a landing item never navigates.
        if (sidebar.SelectedIndex < 0 && sidebar.ItemCount > 0) sidebar.SelectedIndex = 0;
        var index = sidebar.SelectedIndex;
        if (index >= 0)
        {
            sidebar.ScrollIntoView(index);
            if (sidebar.ContainerFromIndex(index)?.Focus() == true) return;
        }
        sidebar.Focus();
    }
    private void FocusActivePane()
    {
        var pane = ActivePane;
        var selector = pane?.GetVisualDescendants().OfType<Control>()
            .FirstOrDefault(control => (control is DataGrid or ListBox) && control.IsVisible
                && control.GetVisualAncestors().OfType<Control>().All(ancestor => ancestor.IsVisible));
        if (selector is not null) selector.Focus(); else pane?.Focus();
    }

    private void CreateNativeMenus()
    {
        var root = new NativeMenu();

        var file = new NativeMenu();
        file.Items.Add(ActionMenu("Open", ExplorerAction.Open));
        if (ExplorerShortcuts.IsMacOS) file.Items.Add(ActionMenu("Quick Look", ExplorerAction.QuickLook));
        file.Items.Add(ActionMenu("New tab", ExplorerAction.NewTab));
        file.Items.Add(ActionMenu("New window", ExplorerAction.NewWindow));
        file.Items.Add(ActionMenu("Close tab", ExplorerAction.CloseTab));
        file.Items.Add(ActionMenu("New Folder…", ExplorerAction.NewFolder));
        file.Items.Add(ActionMenu("New File…", ExplorerAction.NewFile));
        file.Items.Add(ActionMenu("Duplicate", ExplorerAction.Duplicate));
        file.Items.Add(ActionMenu("Open in Terminal", ExplorerAction.OpenTerminal));
        file.Items.Add(ActionMenu("Rename…", ExplorerAction.Rename));
        file.Items.Add(ActionMenu("Move to Trash", ExplorerAction.Delete));
        file.Items.Add(ActionMenu("Delete Permanently…", ExplorerAction.PermanentDelete));
        file.Items.Add(ActionMenu("Properties", ExplorerAction.Properties));
        root.Items.Add(new NativeMenuItem("File") { Menu = file });
        var edit = new NativeMenu();
        edit.Items.Add(ActionMenu("Undo", ExplorerAction.Undo));
        edit.Items.Add(ActionMenu("Redo", ExplorerAction.Redo));
        edit.Items.Add(new NativeMenuItemSeparator());
        edit.Items.Add(ActionMenu("Cut", ExplorerAction.Cut));
        edit.Items.Add(ActionMenu("Copy", ExplorerAction.Copy));
        edit.Items.Add(ActionMenu("Paste", ExplorerAction.Paste));
        edit.Items.Add(ActionMenu("Copy to Other Pane", ExplorerAction.CopyToOtherPane));
        edit.Items.Add(ActionMenu("Move to Other Pane", ExplorerAction.MoveToOtherPane));
        edit.Items.Add(new NativeMenuItemSeparator());
        edit.Items.Add(ActionMenu("Select All", ExplorerAction.SelectAll));
        root.Items.Add(new NativeMenuItem("Edit") { Menu = edit });
        var view = new NativeMenu();
        view.Items.Add(MenuItem("Color Theme…", () => { OpenThemeMenu(); return Task.CompletedTask; }));
        foreach (var (name, index) in new[] { ("Details", 0), ("List", 1), ("Icons", 2) })
        {
            var item = MenuItem(name, () => { if (ViewModel is { } vm) vm.ViewModeIndex = index; return Task.CompletedTask; });
            item.ToggleType = MenuItemToggleType.Radio;
            _viewItems.Add(item);
            view.Items.Add(item);
        }
        view.Items.Add(new NativeMenuItemSeparator());
        var columns = new NativeMenu();
        foreach (var (id, header) in ExplorerColumnCatalog.All)
        {
            var item = MenuItem(header, () =>
            {
                ViewModel?.ToggleColumn(id);
                return Task.CompletedTask;
            });
            item.ToggleType = MenuItemToggleType.CheckBox;
            item.IsEnabled = id != ExplorerColumnCatalog.Name;
            _columnItems[id] = item;
            columns.Items.Add(item);
        }
        columns.Items.Add(new NativeMenuItemSeparator());
        columns.Items.Add(MenuItem("Reset Columns", () =>
        {
            ViewModel?.ResetColumns();
            return Task.CompletedTask;
        }));
        view.Items.Add(new NativeMenuItem("Columns") { Menu = columns });
        view.Items.Add(MenuItem("Use as Default", () => { ViewModel?.UseViewAsDefault(); return Task.CompletedTask; }, () => ViewModel?.HasOwnView == true));
        view.Items.Add(MenuItem("Reset This Folder", () => { ViewModel?.ResetFolderView(); return Task.CompletedTask; }, () => ViewModel?.HasOwnView == true));
        view.Items.Add(new NativeMenuItemSeparator());
        _dualPaneMenu = MenuItem("Dual Pane", async () => { if (ViewModel is { } vm) await ExplorerShortcuts.ExecuteAsync(vm.ToggleDualPaneCommand); });
        _dualPaneMenu.ToggleType = MenuItemToggleType.CheckBox;
        view.Items.Add(_dualPaneMenu);
        _statusMessagesMenu = ActionMenu("Status Messages", ExplorerAction.ToggleStatusMessages);
        _statusMessagesMenu.ToggleType = MenuItemToggleType.CheckBox;
        view.Items.Add(_statusMessagesMenu);
        _liveRefreshMenu = MenuItem("Live Refresh", () => { ViewModel?.ToggleLiveRefresh(); return Task.CompletedTask; });
        _liveRefreshMenu.ToggleType = MenuItemToggleType.CheckBox;
        view.Items.Add(_liveRefreshMenu);
        _previewMenu = ActionMenu("Preview", ExplorerAction.TogglePreview);
        _previewMenu.ToggleType = MenuItemToggleType.CheckBox;
        view.Items.Add(_previewMenu);
        _restoreSessionMenu = MenuItem("Restore Tabs at Launch", () => { ViewModel?.ToggleRestoreSession(); return Task.CompletedTask; });
        _restoreSessionMenu.ToggleType = MenuItemToggleType.CheckBox;
        view.Items.Add(_restoreSessionMenu);
        _gitStatusMenu = MenuItem("Git Status", () => { _ = ViewModel?.ToggleGitStatusAsync(); return Task.CompletedTask; });
        _gitStatusMenu.ToggleType = MenuItemToggleType.CheckBox;
        view.Items.Add(_gitStatusMenu);
        _folderSizesMenu = MenuItem("Folder Sizes", () =>
        {
            // Measuring can take minutes; the menu must not wait for it.
            _ = ViewModel?.ToggleFolderSizesAsync();
            return Task.CompletedTask;
        });
        _folderSizesMenu.ToggleType = MenuItemToggleType.CheckBox;
        view.Items.Add(_folderSizesMenu);
        view.Items.Add(ActionMenu("Disk Usage…", ExplorerAction.DiskUsage));
        view.Items.Add(ActionMenu("Go to Folder…", ExplorerAction.QuickJump));
        view.Items.Add(ActionMenu("Filter Folder", ExplorerAction.FilterFolder));
        view.Items.Add(ActionMenu("Focus Quick Access", ExplorerAction.FocusQuickAccess));
        view.Items.Add(ActionMenu("Toggle Quick Access", ExplorerAction.ToggleQuickAccess));
        view.Items.Add(ActionMenu("Clear Messages", ExplorerAction.ClearMessages));
        view.Items.Add(ActionMenu("Refresh", ExplorerAction.Refresh));
        root.Items.Add(new NativeMenuItem("View") { Menu = view });

        _windowMenu = new NativeMenu();
        _minimizeMenu = ActionMenu("Minimize", ExplorerAction.MinimizeWindow);
        _windowMenu.Items.Add(_minimizeMenu);
        _windowMenu.Items.Add(MenuItem("Zoom", () => { WindowRegistryService.ToggleZoom(this); return Task.CompletedTask; }));
        _windowMenu.Items.Add(MenuItem("Fill", () => { App.Windows?.Fill(this); return Task.CompletedTask; }, CanArrangeCurrentWindow));
        _windowMenu.Items.Add(MenuItem("Center", () => { App.Windows?.Center(this); return Task.CompletedTask; }, CanArrangeCurrentWindow));
        _windowMenu.Items.Add(new NativeMenuItem("Move & Resize") { Menu = BuildMoveAndResizeMenu() });
        _windowMenu.Items.Add(new NativeMenuItemSeparator());
        _fullScreenMenu = ActionMenu(FullScreenMenuLabel(), ExplorerAction.ToggleFullScreen);
        _windowMenu.Items.Add(_fullScreenMenu);
        _windowMenu.Items.Add(new NativeMenuItemSeparator());
        _windowMenu.Items.Add(ActionMenu("Cycle Through Windows", ExplorerAction.CycleWindows));
        _windowMenu.Items.Add(new NativeMenuItemSeparator());
        _prevTabMenu = ActionMenu("Show Previous Tab", ExplorerAction.PreviousTab);
        _windowMenu.Items.Add(_prevTabMenu);
        _nextTabMenu = ActionMenu("Show Next Tab", ExplorerAction.NextTab);
        _windowMenu.Items.Add(_nextTabMenu);
        _moveTabToWindowMenu = MenuItem("Move Tab to New Window", () =>
        {
            MoveActiveTabToNewWindow();
            return Task.CompletedTask;
        }, () => ViewModel?.CanMoveActiveTabToNewWindow == true);
        _windowMenu.Items.Add(_moveTabToWindowMenu);
        _windowMenu.Items.Add(MenuItem("Merge All Windows", () =>
        {
            MergeAllWindows();
            return Task.CompletedTask;
        }, CanMergeAllWindows));
        _windowMenu.Items.Add(new NativeMenuItemSeparator());
        _bringAllToFrontMenu = MenuItem("Bring All to Front", () =>
        {
            App.Windows?.BringAllToFront();
            return Task.CompletedTask;
        }, () => (App.Windows?.Windows.Count ?? 0) > 0);
        _windowMenu.Items.Add(_bringAllToFrontMenu);
        _windowMenu.Items.Add(new NativeMenuItemSeparator());
        _windowListStartIndex = _windowMenu.Items.Count;
        root.Items.Add(new NativeMenuItem("Window") { Menu = _windowMenu });

        NativeMenu.SetMenu(this, root);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => MacWindowMenuShortcutHelper.TryApplyFinderWindowShortcuts());
    }

    private NativeMenu BuildMoveAndResizeMenu()
    {
        var menu = new NativeMenu();
        menu.Items.Add(MenuItem("Left", () => { App.Windows?.MoveAndResize(this, WindowTileRegion.LeftHalf); return Task.CompletedTask; }, CanArrangeCurrentWindow));
        menu.Items.Add(MenuItem("Right", () => { App.Windows?.MoveAndResize(this, WindowTileRegion.RightHalf); return Task.CompletedTask; }, CanArrangeCurrentWindow));
        menu.Items.Add(MenuItem("Top", () => { App.Windows?.MoveAndResize(this, WindowTileRegion.TopHalf); return Task.CompletedTask; }, CanArrangeCurrentWindow));
        menu.Items.Add(MenuItem("Bottom", () => { App.Windows?.MoveAndResize(this, WindowTileRegion.BottomHalf); return Task.CompletedTask; }, CanArrangeCurrentWindow));
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(MenuItem("Top Left", () => { App.Windows?.MoveAndResize(this, WindowTileRegion.TopLeftQuarter); return Task.CompletedTask; }, CanArrangeCurrentWindow));
        menu.Items.Add(MenuItem("Top Right", () => { App.Windows?.MoveAndResize(this, WindowTileRegion.TopRightQuarter); return Task.CompletedTask; }, CanArrangeCurrentWindow));
        menu.Items.Add(MenuItem("Bottom Left", () => { App.Windows?.MoveAndResize(this, WindowTileRegion.BottomLeftQuarter); return Task.CompletedTask; }, CanArrangeCurrentWindow));
        menu.Items.Add(MenuItem("Bottom Right", () => { App.Windows?.MoveAndResize(this, WindowTileRegion.BottomRightQuarter); return Task.CompletedTask; }, CanArrangeCurrentWindow));
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(MenuItem("Left & Right", () => { App.Windows?.ArrangeTwoWindows(this, WindowTileRegion.LeftHalf); return Task.CompletedTask; }, CanArrangeTwoWindows));
        menu.Items.Add(MenuItem("Right & Left", () => { App.Windows?.ArrangeTwoWindows(this, WindowTileRegion.RightHalf); return Task.CompletedTask; }, CanArrangeTwoWindows));
        menu.Items.Add(MenuItem("Top & Bottom", () => { App.Windows?.ArrangeTwoWindows(this, WindowTileRegion.TopHalf); return Task.CompletedTask; }, CanArrangeTwoWindows));
        menu.Items.Add(MenuItem("Bottom & Top", () => { App.Windows?.ArrangeTwoWindows(this, WindowTileRegion.BottomHalf); return Task.CompletedTask; }, CanArrangeTwoWindows));
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(MenuItem("Return to Previous Size", () => { App.Windows?.ReturnToPreviousSize(this); return Task.CompletedTask; }, () => App.Windows?.CanReturnToPreviousSize(this) == true));
        return menu;
    }

    private bool CanArrangeCurrentWindow() =>
        App.Windows is not null && WindowState is not (WindowState.FullScreen or WindowState.Minimized);

    private bool CanArrangeTwoWindows() =>
        CanArrangeCurrentWindow()
        && App.Windows!.GetOtherWindows(this).Any(w => w.WindowState is not (WindowState.Minimized or WindowState.FullScreen));

    private bool CanMergeAllWindows()
    {
        if (App.Windows is not { } windows || ViewModel is not { } vm) return false;
        if (!windows.CanMergeAllWindows(this) || vm.HasBusyTab || vm.HasRunningOperation) return false;
        return windows.GetOtherWindows(this).All(w => w.ViewModel is not ({ HasBusyTab: true } or { HasRunningOperation: true }));
    }

    private void MergeAllWindows()
    {
        if (App.Windows is not { } windows || ViewModel is not { } vm) return;
        if (!CanMergeAllWindows()) return;

        var otherWindows = windows.GetOtherWindows(this);
        foreach (var other in otherWindows)
        {
            if (other.ViewModel is not { } otherVm) continue;
            var detached = otherVm.DetachAllTabs();
            other.Close();
            vm.AdoptTabs(detached);
        }

        windows.Activate(this);
        UpdateMenuState();
    }

    private string FullScreenMenuLabel() =>
        WindowState == WindowState.FullScreen ? "Exit Full Screen" : "Enter Full Screen";

    private void OnWindowPositionChanged(object? sender, PixelPointEventArgs e)
    {
        UpdateMenuState();
        ScheduleLayoutSave();
    }

    private void OnWindowPropertyChanged(object? sender, Avalonia.AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != WindowStateProperty && e.Property != ClientSizeProperty) return;
        UpdateMenuState();
        ScheduleLayoutSave();
    }

    private void OnWindowRegistryChanged(object? sender, EventArgs e)
    {
        RebuildWindowListMenu();
        UpdateMenuState();
    }

    private void RebuildWindowListMenu()
    {
        if (_windowMenu is null) return;
        while (_windowMenu.Items.Count > _windowListStartIndex)
            _windowMenu.Items.RemoveAt(_windowMenu.Items.Count - 1);

        var windows = App.Windows?.Windows;
        if (windows is null || windows.Count == 0) return;

        var active = App.Windows?.ActiveWindow;
        foreach (var win in windows)
        {
            var title = string.IsNullOrWhiteSpace(win.Title) ? "Mac Explorer" : win.Title;
            var target = win;
            var item = MenuItem(title, () =>
            {
                App.Windows?.Activate(target);
                return Task.CompletedTask;
            });
            item.ToggleType = MenuItemToggleType.CheckBox;
            item.IsChecked = ReferenceEquals(target, active);
            _windowMenu.Items.Add(item);
        }
        Avalonia.Threading.Dispatcher.UIThread.Post(() => MacWindowMenuShortcutHelper.TryApplyFinderWindowShortcuts());
    }

    private void MoveActiveTabToNewWindow()
    {
        if (ViewModel is not { CanMoveActiveTabToNewWindow: true } vm) return;
        var nextVm = vm.CreateViewModelForActiveTab();
        var nextWindow = new MainWindow(nextVm);
        nextWindow.Show();
        vm.CloseActiveTab();
    }

    private void OnThemesChanged(object? sender, EventArgs e) => UpdateThemeChecks();
    private void OnThemesReloaded(object? sender, EventArgs e) => RebuildThemeItems();

    private void BuildThemeMenu()
    {
        _themeFilterBox = new TextBox
        {
            PlaceholderText = "Filter themes…",
            Margin = new Avalonia.Thickness(0, 0, 0, 6)
        };
        AutomationProperties.SetName(_themeFilterBox, "Filter color themes");
        _themeFilterBox.TextChanged += (_, _) => ApplyThemeFilter();
        _themeFilterBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Down)
            {
                e.Handled = true;
                MoveThemeSelection(1);
            }
            else if (e.Key == Key.Up)
            {
                e.Handled = true;
                MoveThemeSelection(-1);
            }
            else if (e.Key == Key.Enter && _themeListBox?.SelectedItem is ThemePickerItem item)
            {
                e.Handled = true;
                CommitThemeSelection(item.Id);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                _themeFlyout?.Hide();
            }
        };

        _themeListBox = new ListBox
        {
            MaxHeight = 360,
            MinWidth = 280,
            BorderThickness = new Avalonia.Thickness(0),
            Background = Avalonia.Media.Brushes.Transparent
        };
        AutomationProperties.SetName(_themeListBox, "Color themes");
        _themeListBox.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<ThemePickerItem>((item, _) =>
        {
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 12,
                Margin = new Avalonia.Thickness(4, 2)
            };
            var nameText = new TextBlock
            {
                Text = item?.DisplayLabel ?? string.Empty,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis
            };
            var groupText = new TextBlock
            {
                Text = item?.GroupLabel ?? string.Empty,
                FontSize = 11,
                Opacity = 0.65,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
            Grid.SetColumn(groupText, 1);
            grid.Children.Add(nameText);
            grid.Children.Add(groupText);
            grid.PointerEntered += (_, _) =>
            {
                if (_themeMenuReady && item is not null)
                    App.Themes?.Preview(item.Id);
            };
            return grid;
        });
        _themeListBox.SelectionChanged += (_, _) =>
        {
            if (!_themeMenuReady || _themeSelecting) return;
            if (_themeListBox.SelectedItem is ThemePickerItem item)
                App.Themes?.Preview(item.Id);
        };
        _themeListBox.Tapped += (_, e) =>
        {
            if (e.Source is not Avalonia.Visual visual) return;
            var listItem = visual.GetVisualAncestors().Prepend(visual).OfType<ListBoxItem>().FirstOrDefault();
            if (listItem?.DataContext is ThemePickerItem item)
            {
                e.Handled = true;
                CommitThemeSelection(item.Id);
            }
        };
        _themeListBox.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Down)
            {
                e.Handled = true;
                MoveThemeSelection(1);
            }
            else if (e.Key == Key.Up)
            {
                e.Handled = true;
                MoveThemeSelection(-1);
            }
            else if (e.Key == Key.Enter && _themeListBox.SelectedItem is ThemePickerItem item)
            {
                e.Handled = true;
                CommitThemeSelection(item.Id);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                _themeFlyout?.Hide();
            }
        }, RoutingStrategies.Tunnel);

        var editButton = new Button { Content = "Edit Themes…", Padding = new Avalonia.Thickness(8, 4) };
        editButton.PointerEntered += (_, _) => App.Themes?.CancelPreview();
        editButton.Click += async (_, _) =>
        {
            _themeFlyout?.Hide();
            if (App.Themes is { } themes)
                await RunGuardedAsync(() => new ShellOpenService().OpenAsync(themes.Path));
        };
        var reloadButton = new Button { Content = "Reload Themes", Padding = new Avalonia.Thickness(8, 4) };
        reloadButton.PointerEntered += (_, _) => App.Themes?.CancelPreview();
        reloadButton.Click += async (_, _) =>
        {
            if (App.Themes is not { } themes) return;
            await RunGuardedAsync(async () =>
            {
                themes.Reload();
                if (themes.Error is { } error) await _dialogs.ShowMessageAsync("Could not load themes", error);
            });
        };

        var footer = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 6,
            Margin = new Avalonia.Thickness(0, 6, 0, 0),
            Children = { editButton, reloadButton }
        };

        var content = new DockPanel
        {
            MinWidth = 300,
            Children =
            {
                _themeFilterBox,
                footer,
                _themeListBox
            }
        };
        DockPanel.SetDock(_themeFilterBox, Avalonia.Controls.Dock.Top);
        DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);

        _themeFlyout = new Flyout { Content = content };
        _themeFlyout.Opened += (_, _) =>
        {
            _themeMenuReady = false;
            _themeFilterBox.Text = string.Empty;
            ApplyThemeFilter();
            Dispatcher.UIThread.Post(() =>
            {
                _themeMenuReady = true;
                _themeFilterBox.Focus();
            }, DispatcherPriority.Input);
        };
        _themeFlyout.Closed += (_, _) =>
        {
            _themeMenuReady = false;
            App.Themes?.CancelPreview();
        };

        if (this.FindControl<Button>("ThemeButton") is { } button)
            button.Click += OnThemeButtonClick;
        RebuildThemeItems();
    }

    private void CommitThemeSelection(string id)
    {
        if (App.Themes is not { } themes) return;
        _themeSelecting = true;
        try
        {
            themes.Select(id);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Unable to select theme {ThemeId}", id);
            if (ViewModel is { } vm) vm.ActiveBrowser.StatusMessage = $"Could not save theme selection: {ex.Message}";
        }
        finally
        {
            _themeSelecting = false;
        }
        UpdateThemeChecks();
        _themeFlyout?.Hide();
    }

    private void OnThemeButtonClick(object? sender, RoutedEventArgs e)
    {
        if (_themeFlyout is null || sender is not Control control) return;
        if (_themeFlyout.IsOpen) _themeFlyout.Hide();
        else _themeFlyout.ShowAt(control);
    }

    internal TextBox? ThemeFilterBox => _themeFilterBox;
    internal ListBox? ThemeListBox => _themeListBox;

    internal void OpenThemeMenu()
    {
        if (_themeFlyout is null || this.FindControl<Button>("ThemeButton") is not { } button) return;
        _themeFlyout.ShowAt(button);
    }

    private void RebuildThemeItems()
    {
        if (App.Themes is not { } themes) return;
        _allThemePickerItems.Clear();
        _allThemePickerItems.Add(new ThemePickerItem("system", "System", "System",
            string.Equals(themes.SelectedId, "system", StringComparison.OrdinalIgnoreCase)));
        foreach (var entry in themes.Catalog)
        {
            _allThemePickerItems.Add(new ThemePickerItem(entry.Id, entry.Name, entry.Group,
                string.Equals(themes.SelectedId, entry.Id, StringComparison.OrdinalIgnoreCase)));
        }
        ApplyThemeFilter();
    }

    private void MoveThemeSelection(int delta)
    {
        if (_themeListBox is not { ItemCount: > 0 }) return;
        var count = _themeListBox.ItemCount;
        var current = _themeListBox.SelectedIndex;
        var next = current < 0
            ? (delta > 0 ? 0 : count - 1)
            : Math.Clamp(current + delta, 0, count - 1);
        _themeListBox.SelectedIndex = next;
        _themeListBox.ScrollIntoView(next);
        if (_themeListBox.IsKeyboardFocusWithin
            && _themeListBox.ContainerFromIndex(next) is Control container)
            container.Focus();
    }

    private void ApplyThemeFilter()
    {
        if (_themeListBox is null) return;
        var previousId = (_themeListBox.SelectedItem as ThemePickerItem)?.Id;
        var query = _themeFilterBox?.Text?.Trim();
        var filtered = string.IsNullOrWhiteSpace(query)
            ? _allThemePickerItems
            : _allThemePickerItems
                .Where(item => item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || item.Group.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();
        _themeSelecting = true;
        try
        {
            _themeListBox.ItemsSource = filtered;
            var index = -1;
            if (!string.IsNullOrEmpty(previousId))
                index = filtered.FindIndex(item => string.Equals(item.Id, previousId, StringComparison.OrdinalIgnoreCase));
            if (index < 0 && filtered.Count > 0)
            {
                if (!string.IsNullOrWhiteSpace(query))
                    index = 0;
                else
                    index = filtered.FindIndex(item => item.IsSelected);
            }
            _themeListBox.SelectedIndex = index;
            if (index >= 0) _themeListBox.ScrollIntoView(index);
        }
        finally
        {
            _themeSelecting = false;
        }
    }

    private void UpdateThemeChecks()
    {
        if (App.Themes is not { } themes) return;
        for (var i = 0; i < _allThemePickerItems.Count; i++)
        {
            var entry = _allThemePickerItems[i];
            var selected = string.Equals(themes.SelectedId, entry.Id, StringComparison.OrdinalIgnoreCase);
            if (entry.IsSelected != selected)
                _allThemePickerItems[i] = entry with { IsSelected = selected };
        }
        ApplyThemeFilter();
    }

    private NativeMenuItem MenuItem(string label, Func<Task> execute, Func<bool>? canExecute = null)
    {
        var command = new AsyncRelayCommand(() => RunGuardedAsync(execute), canExecute ?? (() => true));
        _menuCommands.Add(command);
        return new NativeMenuItem(label) { Command = command };
    }
    private NativeMenuItem ActionMenu(string label, ExplorerAction action)
    {
        var item = MenuItem(label, () => ExecuteActionAsync(action), () => CanExecuteAction(action));
        item.Gesture = ExplorerShortcuts.GetGesture(action);
        return item;
    }
    private bool CanExecuteAction(ExplorerAction action)
    {
        if (ViewModel is not { } vm) return false;
        if (action == ExplorerAction.NewWindow) return vm.CanCreateNewWindow;
        if (action == ExplorerAction.QuickLook) return App.QuickLook is not null && vm.ActiveBrowser.SelectedItems.Count > 0;
        if (action == ExplorerAction.MinimizeWindow) return WindowState is not (WindowState.Minimized or WindowState.FullScreen);
        if (action == ExplorerAction.FillWindow) return !IsEditing && CanArrangeCurrentWindow();
        if (action == ExplorerAction.ToggleFullScreen) return true;
        if (action == ExplorerAction.CycleWindows) return (App.Windows?.Windows.Count ?? 0) > 1;
        if (action == ExplorerAction.NewTab) return vm.NewTabCommand.CanExecute(null);
        if (action == ExplorerAction.CloseTab) return true;
        if (action is ExplorerAction.NextTab or ExplorerAction.PreviousTab) return vm.Tabs.Count > 1;
        if (ExplorerShortcuts.IsGlobal(action)) return true;
        if (IsEditing) return FocusedTextBox is not null && action is ExplorerAction.Copy or ExplorerAction.Cut or ExplorerAction.Paste or ExplorerAction.SelectAll;
        var browser = FocusedPane is { DataContext: FileBrowserViewModel paneBrowser } ? paneBrowser : vm.ActiveBrowser;
        return CommandFor(vm, browser, action)?.CanExecute(null) ?? !browser.IsBusy;
    }
    private void UpdateMenuState()
    {
        foreach (var command in _menuCommands) command.NotifyCanExecuteChanged();
        if (_dualPaneMenu is not null) _dualPaneMenu.IsChecked = ViewModel?.IsDualPaneVisible == true;
        if (_statusMessagesMenu is not null) _statusMessagesMenu.IsChecked = ViewModel?.ShowStatusMessages == true;
        if (_liveRefreshMenu is not null) _liveRefreshMenu.IsChecked = ViewModel?.LiveRefreshEnabled == true;
        if (_previewMenu is not null) _previewMenu.IsChecked = ViewModel?.IsPreviewVisible == true;
        if (_gitStatusMenu is not null) _gitStatusMenu.IsChecked = ViewModel?.ShowGitStatus == true;
        if (_folderSizesMenu is not null) _folderSizesMenu.IsChecked = ViewModel?.ShowFolderSizes == true;
        if (_restoreSessionMenu is not null) _restoreSessionMenu.IsChecked = ViewModel?.RestoreSession == true;
        if (_fullScreenMenu is not null) _fullScreenMenu.Header = FullScreenMenuLabel();
        for (var i = 0; i < _viewItems.Count; i++) _viewItems[i].IsChecked = ViewModel?.ViewModeIndex == i;
        var visibleColumns = ViewModel?.VisibleColumns;
        foreach (var (id, item) in _columnItems) item.IsChecked = visibleColumns?.Contains(id) == true;
    }

    // Compatibility for command surfaces while the UI lane replaces its markup.
    private async void OnDeleteClick(object? sender, RoutedEventArgs e) => await ExecuteCommandAsync(ViewModel?.DeleteCommand);
    private async void OnRenameClick(object? sender, RoutedEventArgs e) => await ExecuteCommandAsync(ViewModel?.RenameCommand);
    private async void OnNewFolderClick(object? sender, RoutedEventArgs e) => await ExecuteCommandAsync(ViewModel?.NewFolderCommand);
    private async void OnDualPaneClick(object? sender, RoutedEventArgs e) => await ExecuteCommandAsync(ViewModel?.ToggleDualPaneCommand);
    private async void OnContextOpenClick(object? sender, RoutedEventArgs e) => await ExecuteCommandAsync(ViewModel?.OpenCommand);
    private async void OnFileDoubleTapped(object? sender, RoutedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: FileSystemObject item } && ViewModel is { } vm)
            await RunGuardedAsync(() => vm.OpenItemAsync(vm.LeftBrowser, item));
    }
    private async void OnRightFileDoubleTapped(object? sender, RoutedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: FileSystemObject item } && ViewModel is { } vm)
            await RunGuardedAsync(() => vm.OpenItemAsync(vm.RightBrowser, item));
    }
}
