using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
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
    private readonly List<AsyncRelayCommand> _menuCommands = new();
    private MainWindowViewModel? _configuredViewModel;
    private FileBrowserViewModel? _leftBrowserSubscription;
    private FileBrowserViewModel? _rightBrowserSubscription;
    private NativeMenuItem? _dualPaneMenu;
    private ContextMenu? _themeMenuControl;
    private readonly List<(MenuItem Item, string Id)> _themeMenuItems = new();
    private bool _themeMenuReady;
    private NativeMenuItem? _statusMessagesMenu;
    private NativeMenuItem? _liveRefreshMenu;
    private readonly List<NativeMenuItem> _viewItems = new();
    private readonly Dictionary<string, NativeMenuItem> _columnItems = new(StringComparer.Ordinal);

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        _dialogs = new ExplorerDialogService(this);
        DataContextChanged += (_, _) => ConfigureViewModel();
        Opened += OnOpened;
        Closed += (_, _) =>
        {
            if (_configuredViewModel is { } vm)
            {
                vm.CloseWindowRequested -= OnCloseWindowRequested;
                vm.PropertyChanged -= OnViewModelChanged;
                UnsubscribeBrowsers();
                vm.Dispose();
            }
        };
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        // Avalonia 12 marks Enter/Space handled when a ListBoxItem updates selection, so the
        // sidebar activation handler must also observe already-handled key events.
        this.FindControl<ListBox>("SidebarList")?.AddHandler(KeyDownEvent, OnSidebarKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(GotFocusEvent, (_, _) => UpdateMenuState(), RoutingStrategies.Bubble);
        Activated += OnWindowActivated;
        CreateNativeMenus();
        BuildThemeMenu();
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

    public MainWindow(MainWindowViewModel viewModel) : this() => DataContext = viewModel;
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
        ApplyVisibleColumns();
        UpdateMenuState();
    }

    private void OnCloseWindowRequested(object? sender, EventArgs e) => Close();

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (ViewModel is { } vm)
        {
            if (e.PropertyName == nameof(MainWindowViewModel.Title)) Title = vm.Title;
            if (e.PropertyName == nameof(MainWindowViewModel.IsDualPaneVisible)) UpdateFolderColumns();
            if (e.PropertyName == nameof(MainWindowViewModel.VisibleColumns)) ApplyVisibleColumns();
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
        if (this.FindControl<Grid>("FolderGrid") is { } grid && ViewModel is { } vm)
            grid.ColumnDefinitions = vm.FolderColumns;
    }

    private void ApplyVisibleColumns()
    {
        if (ViewModel is not { } vm) return;
        this.FindControl<FolderPaneView>("LeftPane")?.ApplyVisibleColumns(vm.VisibleColumns);
        this.FindControl<FolderPaneView>("RightPane")?.ApplyVisibleColumns(vm.VisibleColumns);
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        MacApplicationIconHelper.TrySetApplicationIcon();
        ConfigureViewModel();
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
        if (!ExplorerShortcuts.IsGlobal(action) && (IsEditing || (action == ExplorerAction.Open && FocusedPane is null))) return;
        e.Handled = true;
        await RunGuardedAsync(() => ExecuteActionAsync(action));
    }

    private async Task ExecuteActionAsync(ExplorerAction action)
    {
        if (ViewModel is not { } vm) return;
        if (action == ExplorerAction.FocusAddress) { FocusAddressBox(); return; }
        if (action == ExplorerAction.FocusSearch) { FocusSearchBox(); return; }
        if (action == ExplorerAction.ToggleHiddenFiles) { vm.ToggleShowDotFilesCommand.Execute(null); return; }
        if (action == ExplorerAction.ToggleStatusMessages) { vm.ToggleShowStatusMessagesCommand.Execute(null); return; }
        if (action == ExplorerAction.ToggleQuickAccess) { ToggleQuickAccessFocus(); return; }
        if (action == ExplorerAction.NewTab) { await ExplorerShortcuts.ExecuteAsync(vm.NewTabCommand); return; }
        if (action == ExplorerAction.CloseTab)
        {
            if (vm.Tabs.Count == 1)
            {
                if (!vm.ActiveBrowser.IsBusy && !vm.RightBrowser.IsBusy) Close();
            }
            else
            {
                vm.CloseActiveTab();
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
        ICommand? command = action switch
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
            ExplorerAction.ClearMessages => browser.ClearMessagesCommand, _ => null
        };
        if (command is not null) await ExplorerShortcuts.ExecuteAsync(command);
    }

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
            FocusPaneContents(pane);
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
        sidebar.Focus();
        if (sidebar.SelectedItem is { } selected) sidebar.ScrollIntoView(selected);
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
        file.Items.Add(ActionMenu("New tab", ExplorerAction.NewTab));
        file.Items.Add(ActionMenu("New window", ExplorerAction.NewWindow));
        file.Items.Add(ActionMenu("Close tab", ExplorerAction.CloseTab));
        file.Items.Add(ActionMenu("New Folder…", ExplorerAction.NewFolder));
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
        view.Items.Add(ActionMenu("Toggle Quick Access", ExplorerAction.ToggleQuickAccess));
        view.Items.Add(ActionMenu("Clear Messages", ExplorerAction.ClearMessages));
        view.Items.Add(ActionMenu("Refresh", ExplorerAction.Refresh));
        root.Items.Add(new NativeMenuItem("View") { Menu = view });
        NativeMenu.SetMenu(this, root);
    }

    private void OnThemesChanged(object? sender, EventArgs e) => UpdateThemeChecks();
    private void OnThemesReloaded(object? sender, EventArgs e) => RebuildThemeItems();

    private void BuildThemeMenu()
    {
        _themeMenuControl = new ContextMenu();
        _themeMenuControl.Opened += (_, _) =>
        {
            _themeMenuReady = false;
            Dispatcher.UIThread.Post(() => _themeMenuReady = true, DispatcherPriority.Input);
        };
        _themeMenuControl.Closed += (_, _) =>
        {
            _themeMenuReady = false;
            App.Themes?.CancelPreview();
        };
        _themeMenuControl.PointerExited += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (_themeMenuControl is { IsPointerOver: false }) App.Themes?.CancelPreview();
        });
        if (this.FindControl<Button>("ThemeButton") is { } button)
            button.Click += OnThemeButtonClick;
        RebuildThemeItems();
    }

    private void OnThemeButtonClick(object? sender, RoutedEventArgs e)
    {
        if (_themeMenuControl is null || sender is not Control control) return;
        if (_themeMenuControl.IsOpen) _themeMenuControl.Close();
        else _themeMenuControl.Open(control);
    }

    private void OpenThemeMenu()
    {
        if (_themeMenuControl is null || this.FindControl<Button>("ThemeButton") is not { } button) return;
        _themeMenuControl.Open(button);
    }

    private void RebuildThemeItems()
    {
        if (_themeMenuControl is null || App.Themes is not { } themes) return;
        _themeMenuControl.Items.Clear();
        _themeMenuItems.Clear();
        void AddTheme(string id, string name)
        {
            var item = new MenuItem
            {
                Header = name,
                ToggleType = MenuItemToggleType.Radio,
                GroupName = "ColorTheme",
                IsChecked = string.Equals(themes.SelectedId, id, StringComparison.OrdinalIgnoreCase)
            };
            AutomationProperties.SetName(item, name);
            item.PointerEntered += (_, _) => themes.Preview(id);
            item.GotFocus += (_, _) => { if (_themeMenuReady) themes.Preview(id); };
            item.Click += (_, _) =>
            {
                try { themes.Select(id); }
                catch (Exception ex)
                {
                    Serilog.Log.Error(ex, "Unable to select theme {ThemeId}", id);
                    if (ViewModel is { } vm) vm.ActiveBrowser.StatusMessage = $"Could not save theme selection: {ex.Message}";
                }
                UpdateThemeChecks();
            };
            _themeMenuItems.Add((item, id));
            _themeMenuControl.Items.Add(item);
        }
        AddTheme("system", "System");
        foreach (var theme in themes.Themes) AddTheme(theme.Id, theme.Name);
        _themeMenuControl.Items.Add(new Separator());
        var edit = new MenuItem { Header = "Edit Themes…" };
        edit.PointerEntered += (_, _) => themes.CancelPreview();
        edit.GotFocus += (_, _) => themes.CancelPreview();
        edit.Click += async (_, _) => await RunGuardedAsync(() => new ShellOpenService().OpenAsync(themes.Path));
        _themeMenuControl.Items.Add(edit);
        var reload = new MenuItem { Header = "Reload Themes" };
        reload.PointerEntered += (_, _) => themes.CancelPreview();
        reload.GotFocus += (_, _) => themes.CancelPreview();
        reload.Click += async (_, _) => await RunGuardedAsync(async () =>
        {
            themes.Reload();
            if (themes.Error is { } error) await _dialogs.ShowMessageAsync("Could not load themes", error);
        });
        _themeMenuControl.Items.Add(reload);
    }

    private void UpdateThemeChecks()
    {
        if (App.Themes is not { } themes) return;
        foreach (var (item, id) in _themeMenuItems)
            item.IsChecked = string.Equals(themes.SelectedId, id, StringComparison.OrdinalIgnoreCase);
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
        if (action == ExplorerAction.NewTab) return vm.NewTabCommand.CanExecute(null);
        if (action == ExplorerAction.CloseTab) return true;
        if (action is ExplorerAction.NextTab or ExplorerAction.PreviousTab) return vm.Tabs.Count > 1;
        if (ExplorerShortcuts.IsGlobal(action)) return true;
        if (IsEditing) return FocusedTextBox is not null && action is ExplorerAction.Copy or ExplorerAction.Cut or ExplorerAction.Paste or ExplorerAction.SelectAll;
        var browser = FocusedPane is { DataContext: FileBrowserViewModel paneBrowser } ? paneBrowser : vm.ActiveBrowser;
        return action switch
        {
            ExplorerAction.Open => vm.OpenCommand.CanExecute(null), ExplorerAction.Rename => vm.RenameCommand.CanExecute(null),
            ExplorerAction.Delete => vm.DeleteCommand.CanExecute(null), ExplorerAction.NewFolder => vm.NewFolderCommand.CanExecute(null),
            ExplorerAction.PermanentDelete => vm.PermanentlyDeleteCommand.CanExecute(null),
            ExplorerAction.Properties => vm.PropertiesCommand.CanExecute(null),
            ExplorerAction.Undo => browser.UndoCommand.CanExecute(null),
            ExplorerAction.Redo => browser.RedoCommand.CanExecute(null),
            ExplorerAction.Copy => browser.CopyCommand.CanExecute(null), ExplorerAction.Cut => browser.CutCommand.CanExecute(null),
            ExplorerAction.Paste => browser.PasteCommand.CanExecute(null),
            ExplorerAction.ClearMessages => browser.ClearMessagesCommand.CanExecute(null), _ => !browser.IsBusy
        };
    }
    private void UpdateMenuState()
    {
        foreach (var command in _menuCommands) command.NotifyCanExecuteChanged();
        if (_dualPaneMenu is not null) _dualPaneMenu.IsChecked = ViewModel?.IsDualPaneVisible == true;
        if (_statusMessagesMenu is not null) _statusMessagesMenu.IsChecked = ViewModel?.ShowStatusMessages == true;
        if (_liveRefreshMenu is not null) _liveRefreshMenu.IsChecked = ViewModel?.LiveRefreshEnabled == true;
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
