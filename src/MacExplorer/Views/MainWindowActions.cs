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

/// <summary>Runs an action from a shortcut or a menu in the pane or box it belongs to.</summary>
internal sealed class MainWindowActions(MainWindow window)
{
    public async Task ExecuteAsync(ExplorerAction action)
    {
        if (window.ViewModel is not { } vm) return;
        if (action == ExplorerAction.FocusAddress) { FocusAddressBox(); return; }
        if (action == ExplorerAction.FocusSearch) { FocusSearchBox(); return; }
        if (action == ExplorerAction.TogglePreview) { vm.TogglePreviewCommand.Execute(null); return; }
        if (action == ExplorerAction.QuickJump) { await vm.QuickJumpCommand.ExecuteAsync(null); return; }
        if (action == ExplorerAction.QuickLook) { if ((window.FocusedPane ?? window.ActivePane)?.QuickLook is { } quickLook) await quickLook.ToggleAsync(); return; }
        if (action == ExplorerAction.FilterFolder) { (window.FocusedPane ?? window.ActivePane)?.ShowFilter(); return; }
        if (action == ExplorerAction.ToggleHiddenFiles) { vm.ToggleShowDotFilesCommand.Execute(null); return; }
        if (action == ExplorerAction.ToggleStatusMessages) { vm.ToggleShowStatusMessagesCommand.Execute(null); return; }
        if (action == ExplorerAction.FocusQuickAccess) { FocusQuickAccess(); return; }
        if (action == ExplorerAction.ToggleQuickAccess) { ToggleQuickAccessFocus(); return; }
        if (action == ExplorerAction.NewTab) { await ExplorerShortcuts.ExecuteAsync(vm.NewTabCommand); return; }
        if (action == ExplorerAction.CloseTab)
        {
            if (vm.Tabs.Count == 1)
            {
                if (vm.HasRunningOperation || (!vm.ActiveBrowser.IsBusy && !vm.RightBrowser.IsBusy)) window.Close();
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
        if (action == ExplorerAction.MinimizeWindow) { WindowRegistryService.Minimize(window); return; }
        if (action == ExplorerAction.FillWindow) { App.Windows?.Fill(window); return; }
        if (action == ExplorerAction.ToggleFullScreen) { WindowRegistryService.ToggleFullScreen(window); return; }
        if (action == ExplorerAction.CycleWindows) { App.Windows?.CycleWindows(window); return; }
        if (action == ExplorerAction.ContextMenu && window.FindControl<ListBox>("SidebarList") is { IsKeyboardFocusWithin: true } sidebar)
        {
            var row = sidebar.SelectedItem is { } selected ? sidebar.ContainerFromItem(selected) : null;
            (row ?? sidebar).RaiseEvent(new ContextRequestedEventArgs());
            return;
        }
        if (action == ExplorerAction.ContextMenu) { (window.FocusedPane ?? window.ActivePane)?.OpenSelectionContextMenu(); return; }
        if (!ExplorerShortcuts.IsGlobal(action))
        {
            if (window.IsEditing)
            {
                if (window.FocusedTextBox is not { } text) return;
                switch (action)
                {
                    case ExplorerAction.Copy: text.Copy(); break;
                    case ExplorerAction.Cut: text.Cut(); break;
                    case ExplorerAction.Paste: text.Paste(); break;
                    case ExplorerAction.SelectAll: text.SelectAll(); break;
                }
                return;
            }
            if (window.FocusedPane is { DataContext: FileBrowserViewModel paneBrowser })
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

    public static ICommand? CommandFor(MainWindowViewModel vm, FileBrowserViewModel browser, ExplorerAction action) => action switch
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

    public bool CanExecute(ExplorerAction action)
    {
        if (window.ViewModel is not { } vm) return false;
        if (action == ExplorerAction.NewWindow) return vm.CanCreateNewWindow;
        if (action == ExplorerAction.QuickLook) return App.QuickLook is not null && vm.ActiveBrowser.SelectedItems.Count > 0;
        if (action == ExplorerAction.MinimizeWindow) return window.WindowState is not (WindowState.Minimized or WindowState.FullScreen);
        if (action == ExplorerAction.FillWindow) return !window.IsEditing && CanArrangeWindow();
        if (action == ExplorerAction.ToggleFullScreen) return true;
        if (action == ExplorerAction.CycleWindows) return (App.Windows?.Windows.Count ?? 0) > 1;
        if (action == ExplorerAction.NewTab) return vm.NewTabCommand.CanExecute(null);
        if (action == ExplorerAction.CloseTab) return true;
        if (action is ExplorerAction.NextTab or ExplorerAction.PreviousTab) return vm.Tabs.Count > 1;
        if (ExplorerShortcuts.IsGlobal(action)) return true;
        if (window.IsEditing) return window.FocusedTextBox is not null && action is ExplorerAction.Copy or ExplorerAction.Cut or ExplorerAction.Paste or ExplorerAction.SelectAll;
        var browser = window.FocusedPane is { DataContext: FileBrowserViewModel paneBrowser } ? paneBrowser : vm.ActiveBrowser;
        return CommandFor(vm, browser, action)?.CanExecute(null) ?? !browser.IsBusy;
    }

    public bool CanArrangeWindow() =>
        App.Windows is not null && window.WindowState is not (WindowState.FullScreen or WindowState.Minimized);


    private void FocusAddressBox()
    {
        var pane = window.FocusedPane ?? window.ActivePane;
        if (pane is null) return;
        var text = pane.FindControl<TextBox>("PaneAddressTextBox");
        text?.Focus();
    }

    private void FocusSearchBox()
    {
        var text = window.FindControl<TextBox>("SearchTextBox");
        text?.Focus();
        text?.SelectAll();
    }

    private void ToggleQuickAccessFocus()
    {
        var sidebar = window.FindControl<ListBox>("SidebarList");
        if (sidebar is null) return;
        if (sidebar.IsKeyboardFocusWithin)
        {
            window.FocusActivePane();
            return;
        }
        FocusQuickAccess();
    }

    private void FocusQuickAccess()
    {
        if (window.FindControl<ListBox>("SidebarList") is not { } sidebar) return;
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
}
