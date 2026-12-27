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

/// <summary>The context menu of a pane. It asks the window to run what the pane cannot do itself.</summary>
internal sealed class PaneContextMenu(FolderPaneView pane)
{
    public event EventHandler<ExplorerAction>? ActionRequested;
    public event EventHandler<FileOpenRequestedEventArgs>? OpenRequested;
    public event EventHandler? RenameRequested;
    public event EventHandler? DeleteRequested;
    public event EventHandler? TrashRequested;
    public event EventHandler? PutBackRequested;
    public event EventHandler? EmptyTrashRequested;
    public event EventHandler? PropertiesRequested;
    public event EventHandler? NewFolderRequested;
    public event EventHandler? ArchiveRequested;
    public event EventHandler? ArchiveExtractRequested;
    public event EventHandler? ArchiveCreateRequested;

    private readonly Dictionary<ContextMenu, Action> _menuRefreshers = new();

    public void RequestOpen(FileSystemObject item) => OpenRequested?.Invoke(pane, new FileOpenRequestedEventArgs(item));
    public void Clear() => _menuRefreshers.Clear();
    /// <summary>Avalonia raises Opening for pointer requests but not for Open().</summary>
    public void Refresh(ContextMenu menu)
    {
        if (_menuRefreshers.TryGetValue(menu, out var refresh)) refresh();
    }

    public ContextMenu Create(FileBrowserViewModel browser)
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
            ActionItem(browser, header, action, iconKey, availability, () => ActionRequested?.Invoke(pane, action));
        menu.Opening += (_, _) =>
        {
            pane.Activate();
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
                OpenRequested?.Invoke(pane, new FileOpenRequestedEventArgs(browser.SelectedItems[0]));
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
            ArchiveRequested?.Invoke(pane, EventArgs.Empty)), IsArchive);
        AddWhen(ActionItem(browser, "Extract Archive…", null, "IconFile", "HasSingleSelection", () =>
            ArchiveExtractRequested?.Invoke(pane, EventArgs.Empty)), IsArchive);
        AddWhen(ActionItem(browser, "Create Archive…", null, "IconFile", "CanOperateOnSelection", () =>
            ArchiveCreateRequested?.Invoke(pane, EventArgs.Empty)), CanChangeSelection);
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
        AddForChange(ActionItem(browser, "Rename…", ExplorerAction.Rename, "IconRename", "CanOperateOnSelection", () => RenameRequested?.Invoke(pane, EventArgs.Empty)));
        AddWhen(ActionItem(browser, "Put Back", null, "IconFolder", "CanPutBack", () => PutBackRequested?.Invoke(pane, EventArgs.Empty)),
            () => HasSelection() && browser.IsInTrash);
        AddForChange(ActionItem(browser, "Move to Trash", ExplorerAction.Delete, "IconDelete", "CanOperateOnSelection", () => TrashRequested?.Invoke(pane, EventArgs.Empty)));
        AddForChange(ActionItem(browser, "Permanently delete…", ExplorerAction.PermanentDelete, "IconDelete", "CanOperateOnSelection", () => DeleteRequested?.Invoke(pane, EventArgs.Empty)));
        AddWhen(ActionItem(browser, "Delete Immediately…", ExplorerAction.PermanentDelete, "IconDelete", "CanOperateOnSelection", () => DeleteRequested?.Invoke(pane, EventArgs.Empty)),
            () => HasSelection() && browser.IsInTrash);
        AddWhen(ActionItem(browser, "Empty Trash…", null, "IconDelete", "CanEmptyTrash", () => EmptyTrashRequested?.Invoke(pane, EventArgs.Empty)),
            () => browser.IsTrash);
        AddForSelection(ActionItem(browser, "Properties", ExplorerAction.Properties, "IconFile", "HasSingleSelection", () => PropertiesRequested?.Invoke(pane, EventArgs.Empty)));
        menu.Items.Add(new Separator());
        var newFolder = ActionItem(browser, "New folder…", ExplorerAction.NewFolder, "IconNewFolder", null, () => NewFolderRequested?.Invoke(pane, EventArgs.Empty));
        newFolder.Bind(InputElement.IsEnabledProperty, new Binding(nameof(FileBrowserViewModel.CanCreate)) { Source = browser });
        menu.Items.Add(newFolder);
        var newFile = Requested("New file…", ExplorerAction.NewFile, "IconFile");
        newFile.Bind(InputElement.IsEnabledProperty, new Binding(nameof(FileBrowserViewModel.CanCreate)) { Source = browser });
        menu.Items.Add(newFile);
        return menu;
    }

    private MenuItem PathItem(FileBrowserViewModel browser, string header, bool relative)
    {
        var item = MenuItem(header, null, "IconCopy");
        item.Bind(InputElement.IsEnabledProperty, new Binding(nameof(FileBrowserViewModel.CanOperateOnSelection)) { Source = browser });
        item.Click += async (_, _) =>
        {
            pane.Activate();
            try
            {
                var clipboard = TopLevel.GetTopLevel(pane)?.Clipboard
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
        icon.Bind(Shape.FillProperty, pane.GetResourceObservable("ExplorerTextBrush"));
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
        if (availability is not null) item.Bind(InputElement.IsEnabledProperty, new Binding(availability) { Source = browser });
        item.Click += (_, _) => { pane.Activate(); action(); };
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
