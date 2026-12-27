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
    private readonly ThemePicker _themePicker;
    private readonly QuickAccessList _quickAccess;
    private readonly MainWindowMenus _menus;
    internal MainWindowActions Actions { get; }
    private MainWindowViewModel? _configuredViewModel;
    private FileBrowserViewModel? _leftBrowserSubscription;
    private FileBrowserViewModel? _rightBrowserSubscription;

    public MainWindow()
    {
        (_themePicker, _quickAccess, _menus, Actions) = (new(this), new(this), new(this), new(this));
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
        _quickAccess.Configure();
        InitializeLayout();
        AddHandler(GotFocusEvent, (_, _) => UpdateMenuState(), RoutingStrategies.Bubble);
        Activated += OnWindowActivated;
        _menus.Create();
        _themePicker.Build();
        PropertyChanged += OnWindowPropertyChanged;
        PositionChanged += OnWindowPositionChanged;
        if (App.Windows is { } windows)
        {
            windows.Register(this);
            windows.Changed += OnWindowRegistryChanged;
            _menus.UpdateWindowList();
        }
        Closed += (_, _) =>
        {
            PropertyChanged -= OnWindowPropertyChanged;
            PositionChanged -= OnWindowPositionChanged;
            if (App.Windows is { } w)
                w.Changed -= OnWindowRegistryChanged;
        };
        if (App.Themes is { } themes) _themePicker.Attach(themes);
    }

    public MainWindow(MainWindowViewModel viewModel) : this()
    {
        DataContext = viewModel;
        RestoreLayout();
    }

    internal MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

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

    internal async Task RunGuardedAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) { if (ViewModel is { } vm) vm.ActiveBrowser.StatusMessage = ex.Message; }
        finally { UpdateMenuState(); }
    }

    internal async Task ExecuteCommandAsync(ICommand? command)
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
        if (ViewModel is { } vm) await ExecuteCommandAsync(MainWindowActions.CommandFor(vm, vm.ActiveBrowser, action));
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

    private void OnSidebarTapped(object? sender, TappedEventArgs e) => _quickAccess.OnTapped(sender, e);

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
    internal TextBox? FocusedTextBox => FocusedControl as TextBox
        ?? FocusedControl?.GetVisualAncestors().OfType<TextBox>().FirstOrDefault();
    internal bool IsEditing => FocusedControl is { } focused &&
        (focused is TextBox or NumericUpDown or ComboBox
         || focused.GetVisualAncestors().Any(control => control is TextBox or NumericUpDown or ComboBox));
    internal FolderPaneView? FocusedPane => FocusedControl as FolderPaneView
        ?? FocusedControl?.GetVisualAncestors().OfType<FolderPaneView>().FirstOrDefault();
    internal FolderPaneView? ActivePane => this.GetVisualDescendants().OfType<FolderPaneView>()
        .FirstOrDefault(pane => pane.DataContext == ViewModel?.ActiveBrowser);

    private async void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || !ExplorerShortcuts.TryResolve(e, out var action)) return;
        if (action == ExplorerAction.FillWindow && IsEditing) return;
        if (!ExplorerShortcuts.IsGlobal(action) && (IsEditing || (action == ExplorerAction.Open && FocusedPane is null))) return;
        e.Handled = true;
        await RunGuardedAsync(() => Actions.ExecuteAsync(action));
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
    internal void FocusActivePane()
    {
        var pane = ActivePane;
        var selector = pane?.GetVisualDescendants().OfType<Control>()
            .FirstOrDefault(control => (control is DataGrid or ListBox) && control.IsVisible
                && control.GetVisualAncestors().OfType<Control>().All(ancestor => ancestor.IsVisible));
        if (selector is not null) selector.Focus(); else pane?.Focus();
    }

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
        _menus.UpdateWindowList();
        UpdateMenuState();
    }

    private void UpdateMenuState() => _menus.Update();
    internal TextBox? ThemeFilterBox => _themePicker.FilterBox;
    internal ListBox? ThemeListBox => _themePicker.List;
    internal void OpenThemeMenu() => _themePicker.Open();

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
