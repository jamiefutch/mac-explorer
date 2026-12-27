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

/// <summary>The sidebar: its menu, dropping folders on it, and opening its items.</summary>
internal sealed class QuickAccessList(MainWindow window)
{
    private SidebarItem? _sidebarContextItem;

    public void Configure()
    {
        if (window.FindControl<ListBox>("SidebarList") is not { } sidebar) return;
        // Avalonia 12 marks Enter/Space handled when a ListBoxItem updates selection, so the
        // activation handler must also observe already-handled key events.
        sidebar.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
        var menu = new ContextMenu();
        var eject = new MenuItem { Header = "Eject" };
        var add = new MenuItem { Header = "Add Quick Access Shortcut…" };
        var remove = new MenuItem { Header = "Remove from Quick Access" };
        eject.Click += async (_, _) => await window.RunGuardedAsync(() => window.ViewModel?.EjectDriveAsync(_sidebarContextItem) ?? Task.CompletedTask);
        add.Click += async (_, _) =>
        {
            try
            {
                var folders = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                    { Title = "Add Quick Access Shortcut", AllowMultiple = true });
                window.ViewModel?.AddQuickAccessPaths(folders.Select(folder => folder.TryGetLocalPath()).OfType<string>());
            }
            catch (Exception ex) { if (window.ViewModel is { } vm) vm.ActiveBrowser.StatusMessage = $"Could not add shortcut: {ex.Message}"; }
        };
        var emptyTrash = new MenuItem { Header = "Empty Trash…" };
        emptyTrash.Click += async (_, _) => await window.ExecuteCommandAsync(window.ViewModel?.EmptyTrashCommand);
        var finder = new MenuItem { Header = "Open in Finder" };
        finder.Click += (_, _) => window.ViewModel?.OpenTrashInFinder(_sidebarContextItem);
        remove.Click += (_, _) => window.ViewModel?.RemoveQuickAccessItem(_sidebarContextItem);
        menu.Items.Add(eject);
        menu.Items.Add(emptyTrash);
        menu.Items.Add(finder);
        menu.Items.Add(add);
        menu.Items.Add(remove);
        menu.Opening += (_, _) =>
        {
            eject.IsVisible = window.ViewModel?.CanEject(_sidebarContextItem) == true;
            emptyTrash.IsVisible = finder.IsVisible = _sidebarContextItem?.ItemType == SidebarItemType.Trash;
            remove.IsVisible = _sidebarContextItem?.IsUserAdded == true;
        };
        sidebar.ContextMenu = menu;
        // Without a position the menu was requested by keyboard, for the selected row.
        sidebar.AddHandler(Control.ContextRequestedEvent, (sender, e) => _sidebarContextItem = e.TryGetPosition(sidebar, out _)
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
        if (paths.Length > 0) window.ViewModel?.AddQuickAccessPaths(paths);
        e.Handled = true;
    }

    public async void OnTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is not Avalonia.Visual visual) return;
        var item = visual.GetVisualAncestors().Prepend(visual).OfType<ListBoxItem>()
            .FirstOrDefault()?.DataContext as SidebarItem;
        if (item is null || window.ViewModel is not { } vm) return;
        e.Handled = true;
        await window.RunGuardedAsync(() => ExplorerShortcuts.ExecuteAsync(vm.ActivateSidebarItemCommand, item));
    }

    private async void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Enter or Key.Space)
            || sender is not ListBox { SelectedItem: SidebarItem item } || window.ViewModel is not { } vm) return;
        e.Handled = true;
        await window.RunGuardedAsync(() => ExplorerShortcuts.ExecuteAsync(vm.ActivateSidebarItemCommand, item));
    }
}
