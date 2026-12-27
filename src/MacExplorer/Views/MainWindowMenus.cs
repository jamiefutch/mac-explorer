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

namespace MacExplorer.Views;

/// <summary>The menu bar of one window.</summary>
internal sealed class MainWindowMenus(MainWindow window)
{
    private readonly List<AsyncRelayCommand> _menuCommands = new();
    private NativeMenuItem? _dualPaneMenu;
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

    public void Create()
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
        view.Items.Add(MenuItem("Color Theme…", () => { window.OpenThemeMenu(); return Task.CompletedTask; }));
        foreach (var (name, index) in new[] { ("Details", 0), ("List", 1), ("Icons", 2) })
        {
            var item = MenuItem(name, () => { if (window.ViewModel is { } vm) vm.ViewModeIndex = index; return Task.CompletedTask; });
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
                window.ViewModel?.ToggleColumn(id);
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
            window.ViewModel?.ResetColumns();
            return Task.CompletedTask;
        }));
        view.Items.Add(new NativeMenuItem("Columns") { Menu = columns });
        view.Items.Add(MenuItem("Use as Default", () => { window.ViewModel?.UseViewAsDefault(); return Task.CompletedTask; }, () => window.ViewModel?.HasOwnView == true));
        view.Items.Add(MenuItem("Reset This Folder", () => { window.ViewModel?.ResetFolderView(); return Task.CompletedTask; }, () => window.ViewModel?.HasOwnView == true));
        view.Items.Add(new NativeMenuItemSeparator());
        _dualPaneMenu = MenuItem("Dual Pane", async () => { if (window.ViewModel is { } vm) await ExplorerShortcuts.ExecuteAsync(vm.ToggleDualPaneCommand); });
        _dualPaneMenu.ToggleType = MenuItemToggleType.CheckBox;
        view.Items.Add(_dualPaneMenu);
        _statusMessagesMenu = ActionMenu("Status Messages", ExplorerAction.ToggleStatusMessages);
        _statusMessagesMenu.ToggleType = MenuItemToggleType.CheckBox;
        view.Items.Add(_statusMessagesMenu);
        _liveRefreshMenu = MenuItem("Live Refresh", () => { window.ViewModel?.ToggleLiveRefresh(); return Task.CompletedTask; });
        _liveRefreshMenu.ToggleType = MenuItemToggleType.CheckBox;
        view.Items.Add(_liveRefreshMenu);
        _previewMenu = ActionMenu("Preview", ExplorerAction.TogglePreview);
        _previewMenu.ToggleType = MenuItemToggleType.CheckBox;
        view.Items.Add(_previewMenu);
        _restoreSessionMenu = MenuItem("Restore Tabs at Launch", () => { window.ViewModel?.ToggleRestoreSession(); return Task.CompletedTask; });
        _restoreSessionMenu.ToggleType = MenuItemToggleType.CheckBox;
        view.Items.Add(_restoreSessionMenu);
        _gitStatusMenu = MenuItem("Git Status", () => { _ = window.ViewModel?.ToggleGitStatusAsync(); return Task.CompletedTask; });
        _gitStatusMenu.ToggleType = MenuItemToggleType.CheckBox;
        view.Items.Add(_gitStatusMenu);
        _folderSizesMenu = MenuItem("Folder Sizes", () =>
        {
            // Measuring can take minutes; the menu must not wait for it.
            _ = window.ViewModel?.ToggleFolderSizesAsync();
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
        _windowMenu.Items.Add(MenuItem("Zoom", () => { WindowRegistryService.ToggleZoom(window); return Task.CompletedTask; }));
        _windowMenu.Items.Add(MenuItem("Fill", () => { App.Windows?.Fill(window); return Task.CompletedTask; }, window.Actions.CanArrangeWindow));
        _windowMenu.Items.Add(MenuItem("Center", () => { App.Windows?.Center(window); return Task.CompletedTask; }, window.Actions.CanArrangeWindow));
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
        }, () => window.ViewModel?.CanMoveActiveTabToNewWindow == true);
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

        NativeMenu.SetMenu(window, root);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => MacWindowMenuShortcutHelper.TryApplyFinderWindowShortcuts());
    }

    private NativeMenu BuildMoveAndResizeMenu()
    {
        var menu = new NativeMenu();
        menu.Items.Add(MenuItem("Left", () => { App.Windows?.MoveAndResize(window, WindowTileRegion.LeftHalf); return Task.CompletedTask; }, window.Actions.CanArrangeWindow));
        menu.Items.Add(MenuItem("Right", () => { App.Windows?.MoveAndResize(window, WindowTileRegion.RightHalf); return Task.CompletedTask; }, window.Actions.CanArrangeWindow));
        menu.Items.Add(MenuItem("Top", () => { App.Windows?.MoveAndResize(window, WindowTileRegion.TopHalf); return Task.CompletedTask; }, window.Actions.CanArrangeWindow));
        menu.Items.Add(MenuItem("Bottom", () => { App.Windows?.MoveAndResize(window, WindowTileRegion.BottomHalf); return Task.CompletedTask; }, window.Actions.CanArrangeWindow));
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(MenuItem("Top Left", () => { App.Windows?.MoveAndResize(window, WindowTileRegion.TopLeftQuarter); return Task.CompletedTask; }, window.Actions.CanArrangeWindow));
        menu.Items.Add(MenuItem("Top Right", () => { App.Windows?.MoveAndResize(window, WindowTileRegion.TopRightQuarter); return Task.CompletedTask; }, window.Actions.CanArrangeWindow));
        menu.Items.Add(MenuItem("Bottom Left", () => { App.Windows?.MoveAndResize(window, WindowTileRegion.BottomLeftQuarter); return Task.CompletedTask; }, window.Actions.CanArrangeWindow));
        menu.Items.Add(MenuItem("Bottom Right", () => { App.Windows?.MoveAndResize(window, WindowTileRegion.BottomRightQuarter); return Task.CompletedTask; }, window.Actions.CanArrangeWindow));
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(MenuItem("Left & Right", () => { App.Windows?.ArrangeTwoWindows(window, WindowTileRegion.LeftHalf); return Task.CompletedTask; }, CanArrangeTwoWindows));
        menu.Items.Add(MenuItem("Right & Left", () => { App.Windows?.ArrangeTwoWindows(window, WindowTileRegion.RightHalf); return Task.CompletedTask; }, CanArrangeTwoWindows));
        menu.Items.Add(MenuItem("Top & Bottom", () => { App.Windows?.ArrangeTwoWindows(window, WindowTileRegion.TopHalf); return Task.CompletedTask; }, CanArrangeTwoWindows));
        menu.Items.Add(MenuItem("Bottom & Top", () => { App.Windows?.ArrangeTwoWindows(window, WindowTileRegion.BottomHalf); return Task.CompletedTask; }, CanArrangeTwoWindows));
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(MenuItem("Return to Previous Size", () => { App.Windows?.ReturnToPreviousSize(window); return Task.CompletedTask; }, () => App.Windows?.CanReturnToPreviousSize(window) == true));
        return menu;
    }

    private bool CanArrangeTwoWindows() =>
        window.Actions.CanArrangeWindow()
        && App.Windows!.GetOtherWindows(window).Any(w => w.WindowState is not (WindowState.Minimized or WindowState.FullScreen));

    private bool CanMergeAllWindows()
    {
        if (App.Windows is not { } windows || window.ViewModel is not { } vm) return false;
        if (!windows.CanMergeAllWindows(window) || vm.HasBusyTab || vm.HasRunningOperation) return false;
        return windows.GetOtherWindows(window).All(w => w.ViewModel is not ({ HasBusyTab: true } or { HasRunningOperation: true }));
    }

    private void MergeAllWindows()
    {
        if (App.Windows is not { } windows || window.ViewModel is not { } vm) return;
        if (!CanMergeAllWindows()) return;

        var otherWindows = windows.GetOtherWindows(window);
        foreach (var other in otherWindows)
        {
            if (other.ViewModel is not { } otherVm) continue;
            var detached = otherVm.DetachAllTabs();
            other.Close();
            vm.AdoptTabs(detached);
        }

        windows.Activate(window);
        Update();
    }

    private string FullScreenMenuLabel() =>
        window.WindowState == WindowState.FullScreen ? "Exit Full Screen" : "Enter Full Screen";

    public void UpdateWindowList()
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
        if (window.ViewModel is not { CanMoveActiveTabToNewWindow: true } vm) return;
        var nextVm = vm.CreateViewModelForActiveTab();
        var nextWindow = new MainWindow(nextVm);
        nextWindow.Show();
        vm.CloseActiveTab();
    }

    private NativeMenuItem MenuItem(string label, Func<Task> execute, Func<bool>? canExecute = null)
    {
        var command = new AsyncRelayCommand(() => window.RunGuardedAsync(execute), canExecute ?? (() => true));
        _menuCommands.Add(command);
        return new NativeMenuItem(label) { Command = command };
    }
    private NativeMenuItem ActionMenu(string label, ExplorerAction action)
    {
        var item = MenuItem(label, () => window.Actions.ExecuteAsync(action), () => window.Actions.CanExecute(action));
        item.Gesture = ExplorerShortcuts.GetGesture(action);
        return item;
    }

    public void Update()
    {
        foreach (var command in _menuCommands) command.NotifyCanExecuteChanged();
        if (_dualPaneMenu is not null) _dualPaneMenu.IsChecked = window.ViewModel?.IsDualPaneVisible == true;
        if (_statusMessagesMenu is not null) _statusMessagesMenu.IsChecked = window.ViewModel?.ShowStatusMessages == true;
        if (_liveRefreshMenu is not null) _liveRefreshMenu.IsChecked = window.ViewModel?.LiveRefreshEnabled == true;
        if (_previewMenu is not null) _previewMenu.IsChecked = window.ViewModel?.IsPreviewVisible == true;
        if (_gitStatusMenu is not null) _gitStatusMenu.IsChecked = window.ViewModel?.ShowGitStatus == true;
        if (_folderSizesMenu is not null) _folderSizesMenu.IsChecked = window.ViewModel?.ShowFolderSizes == true;
        if (_restoreSessionMenu is not null) _restoreSessionMenu.IsChecked = window.ViewModel?.RestoreSession == true;
        if (_fullScreenMenu is not null) _fullScreenMenu.Header = FullScreenMenuLabel();
        for (var i = 0; i < _viewItems.Count; i++) _viewItems[i].IsChecked = window.ViewModel?.ViewModeIndex == i;
        var visibleColumns = window.ViewModel?.VisibleColumns;
        foreach (var (id, item) in _columnItems) item.IsChecked = visibleColumns?.Contains(id) == true;
    }
}
