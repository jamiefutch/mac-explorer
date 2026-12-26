using Avalonia.Platform.Storage;
using Moq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Automation;
using Avalonia.Interactivity;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Converters;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using MacExplorer.Views;
using SkiaSharp;
using Xunit;

namespace MacExplorer.Tests.Views;

public class FolderPaneViewTests
{
    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task RightClickOpensContextMenuForClickedItem(int viewMode)
    {
        var f = new ExplorerFixture();
        var browser = f.Browser();
        var file = f.File("notes.txt");
        f.Listings[f.Root] = new FileSystemObject[] { file };
        await browser.NavigateToAsync(f.Root);
        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = viewMode };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var host = viewMode switch
            {
                1 => (Control)pane.FindControl<ListBox>("List")!,
                2 => pane.FindControl<ListBox>("Icons")!,
                _ => pane.FindControl<DataGrid>("Details")!
            };
            var row = host.GetVisualDescendants().OfType<Control>()
                .First(control => control is DataGridRow or ListBoxItem && ReferenceEquals(control.DataContext, file));
            var point = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Right);
            window.MouseUp(point, MouseButton.Right);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(file, browser.SelectedFile);
            Assert.True(host.ContextMenu!.IsOpen);
            Assert.Contains(host.ContextMenu.Items.OfType<MenuItem>(), item => AutomationProperties.GetName(item) == "Copy path" && item.IsEnabled);
            Assert.Contains(host.ContextMenu.Items.OfType<MenuItem>(), item => AutomationProperties.GetName(item) == "Copy relative path" && item.IsEnabled);
        }
        finally { window.Close(); browser.Dispose(); }
    }

    [AvaloniaFact]
    public async Task PathMenuCopiesSelectedFilesAndFoldersAsTextRelativeToCurrentFolder()
    {
        var f = new ExplorerFixture();
        var browser = f.Browser();
        var file = f.File(System.IO.Path.Combine("nested", "notes.txt"));
        var folder = new DirectoryItem(f.Folder("folder"));
        f.Listings[f.Root] = new FileSystemObject[] { file, folder };
        await browser.NavigateToAsync(f.Root);
        var pane = new FolderPaneView { DataContext = browser };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var menu = pane.FindControl<DataGrid>("Details")!.ContextMenu!;
            var full = menu.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == "Copy path");
            var relative = menu.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == "Copy relative path");
            Assert.False(full.IsEnabled);
            Assert.False(relative.IsEnabled);

            browser.SetSelectedItems(new FileSystemObject[] { file, folder });
            Dispatcher.UIThread.RunJobs();
            Assert.True(full.IsEnabled);
            full.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.Equal(string.Join(Environment.NewLine, file.Path, folder.Path), await window.Clipboard!.TryGetTextAsync());

            relative.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.Equal(string.Join(Environment.NewLine, System.IO.Path.Combine("nested", "notes.txt"), "folder"),
                await window.Clipboard!.TryGetTextAsync());
        }
        finally { window.Close(); browser.Dispose(); }
    }

    [AvaloniaFact]
    public void IconThumbnailLoadsSupportedImagesAndIgnoresOtherFiles()
    {
        using var directory = new TemporaryDirectory();
        var imagePath = directory.File("preview.png");
        using (var bitmap = new SKBitmap(1, 1))
        using (var image = SKImage.FromBitmap(bitmap))
        using (var png = image.Encode(SKEncodedImageFormat.Png, 100))
            File.WriteAllBytes(imagePath, png.ToArray());
        Assert.True(File.Exists(imagePath));
        using var directThumbnail = new Bitmap(imagePath);
        var textPath = directory.File("notes.txt");
        using var thumbnail = ThumbnailService.Decode(imagePath);

        Assert.NotNull(thumbnail);
        Assert.True(new FileItem(imagePath).HasImagePreview);
        Assert.False(new FileItem(textPath).HasImagePreview);
    }

    [AvaloniaFact]
    public async Task IconViewShowsImageThumbnailsAndFileIconsForOtherItems()
    {
        using var directory = new TemporaryDirectory();
        var imagePath = directory.File("preview.png");
        using (var bitmap = new SKBitmap(1, 1))
        using (var image = SKImage.FromBitmap(bitmap))
        using (var png = image.Encode(SKEncodedImageFormat.Png, 100))
            File.WriteAllBytes(imagePath, png.ToArray());
        var textPath = directory.File("notes.txt");

        var fixture = new ExplorerFixture();
        var browser = fixture.Browser();
        fixture.Listings[fixture.Root] = new FileSystemObject[] { new FileItem(imagePath), new FileItem(textPath) };
        await browser.NavigateToAsync(fixture.Root);

        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = 2 };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var icons = pane.FindControl<ListBox>("Icons")!;
            for (var attempt = 0; attempt < 500 && !icons.GetVisualDescendants().OfType<Image>().Any(image => image.IsVisible); attempt++)
            {
                await Task.Delay(20);
                Dispatcher.UIThread.RunJobs();
            }
            var thumbnail = icons.GetVisualDescendants().OfType<Image>().Single(image => image.IsVisible);

            Assert.IsType<Bitmap>(thumbnail.Source);
            Assert.Single(icons.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>(), path => path.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task MultiSelectionSurvivesAllPresentationsAndHiddenSelectorsCannotClearIt()
    {
        var f = new ExplorerFixture();
        var browser = f.Browser();
        var first = f.File("one.txt");
        var second = f.File("two.txt");
        f.Listings[f.Root] = new FileSystemObject[] { first, second };
        await browser.NavigateToAsync(f.Root);
        var pane = new FolderPaneView { DataContext = browser };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var details = pane.FindControl<DataGrid>("Details")!;
            var list = pane.FindControl<ListBox>("List")!;
            var icons = pane.FindControl<ListBox>("Icons")!;
            details.SelectedItems.Add(first);
            details.SelectedItems.Add(second);
            Assert.Equal(2, browser.SelectedItemCount);
            pane.ViewModeIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.False(details.IsVisible);
            Assert.True(list.IsVisible);
            Assert.Equal(2, list.SelectedItems!.Count);
            Assert.Empty(details.SelectedItems);
            Assert.Equal(2, browser.SelectedItemCount);
            pane.ViewModeIndex = 2;
            Dispatcher.UIThread.RunJobs();
            Assert.True(icons.IsVisible);
            Assert.False(list.IsVisible);
            Assert.Equal(2, icons.SelectedItems!.Count);
            Assert.Empty(list.SelectedItems!);
            icons.SelectedItems.Remove(first);
            Assert.Same(second, browser.SelectedFile);
            // Selection in a hidden view is not authoritative.
            list.SelectedItems!.Add(first);
            list.SelectedItems.Clear();
            Assert.Same(second, browser.SelectedFile);
            pane.ViewModeIndex = 0;
            Dispatcher.UIThread.RunJobs();
            Assert.Same(second, Assert.Single(details.SelectedItems.Cast<FileSystemObject>()));
            Assert.Empty(icons.SelectedItems!);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task RefreshRebindsRetainedSelectionToNewInstancesInVisiblePresentation()
    {
        var f = new ExplorerFixture();
        var browser = f.Browser();
        var first = f.File("keep.txt");
        f.Listings[f.Root] = new FileSystemObject[] { first };
        await browser.NavigateToAsync(f.Root);
        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = 1 };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        try
        {
            window.Show();
            browser.SetSelectedItems(new[] { first });
            Dispatcher.UIThread.RunJobs();
            var replacement = f.File("keep.txt");
            f.Listings[f.Root] = new FileSystemObject[] { replacement };
            await browser.RefreshCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            var list = pane.FindControl<ListBox>("List")!;
            Assert.Same(replacement, browser.SelectedFile);
            Assert.Same(replacement, Assert.Single(list.SelectedItems!.Cast<FileSystemObject>()));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DetailsHasRealColumnHeadersAndFolderFirstSortWithoutMutatingSource()
    {
        var f = new ExplorerFixture();
        var browser = f.Browser();
        var file = f.File("a.txt");
        var folder = new DirectoryItem(f.Folder("z-folder"));
        f.Listings[f.Root] = new FileSystemObject[] { file, folder };
        await browser.NavigateToAsync(f.Root);
        var pane = new FolderPaneView { DataContext = browser };
        var window = new Window { Width = 1000, Height = 500, Content = pane };
        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var details = pane.FindControl<DataGrid>("Details")!;
            Assert.Equal(new[] { "Name", "Location", "Date modified", "Type", "Size", "Date created", "Date accessed", "Path", "Extension", "Attributes" },
                details.Columns.Select(c => c.Header?.ToString()));
            Assert.Equal(new[] { "Name", "Date modified", "Type", "Size" },
                details.Columns.Where(c => c.IsVisible).Select(c => c.Header?.ToString()));
            Assert.Equal(DataGridHeadersVisibility.Column, details.HeadersVisibility);
            Assert.True(details.CanUserResizeColumns);
            Assert.True(details.CanUserSortColumns);
            Assert.True(details.Bounds.Width > 500);
            Assert.True(details.Bounds.Height > 100);
            var renderedHeaders = details.GetVisualDescendants().OfType<DataGridColumnHeader>().Where(h => h.IsVisible).ToArray();
            Assert.True(renderedHeaders.Length >= 4, "DataGrid Fluent template must materialize the four headers.");
            Assert.All(renderedHeaders, header => Assert.True(header.Bounds.Height >= 30));
            Assert.Same(folder, details.ItemsSource.Cast<FileSystemObject>().First());
            Assert.Same(file, browser.Files[0]);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DetailsColumnVisibilityCanShowMetadataAndAlwaysKeepsNameVisible()
    {
        var f = new ExplorerFixture();
        var browser = f.Browser();
        await browser.NavigateToAsync(f.Root);
        var pane = new FolderPaneView { DataContext = browser };
        var window = new Window { Width = 1000, Height = 500, Content = pane };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            pane.ApplyVisibleColumns(new[] { ExplorerColumnCatalog.Name, ExplorerColumnCatalog.Path });
            Dispatcher.UIThread.RunJobs();

            var columns = pane.FindControl<DataGrid>("Details")!.Columns;
            Assert.True(columns.Single(column => column.Header?.ToString() == "Name").IsVisible);
            Assert.True(columns.Single(column => column.Header?.ToString() == "Path").IsVisible);
            Assert.False(columns.Single(column => column.Header?.ToString() == "Date modified").IsVisible);
            Assert.False(columns.Single(column => column.Header?.ToString() == "Type").IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(0, "Details")]
    [InlineData(1, "List")]
    [InlineData(2, "Icons")]
    public void EmptyPaneKeyboardEntryAndPresentationSwitchKeepFocus(int mode, string name)
    {
        var pane = new FolderPaneView { DataContext = new ExplorerFixture().Browser(), ViewModeIndex = mode };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        var activations = 0;
        pane.Activated += (_, _) => activations++;
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            // Avalonia 12 redirects tab focus on a container to its first tab stop, so the
            // return value is false while focus still lands inside the pane.
            pane.Focus(Avalonia.Input.NavigationMethod.Tab);
            Dispatcher.UIThread.RunJobs();
            Assert.True(pane.IsKeyboardFocusWithin);
            Assert.True(pane.FindControl<Control>(name)!.IsKeyboardFocusWithin);
            Assert.True(activations > 0);
            foreach (var (nextMode, nextName) in new[] { (0, "Details"), (1, "List"), (2, "Icons") })
            {
                pane.ViewModeIndex = nextMode;
                Dispatcher.UIThread.RunJobs();
                Assert.True(pane.FindControl<Control>(nextName)!.IsKeyboardFocusWithin);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task JumpToLetterSelectsNextMatchingItemAndCycles()
    {
        var f = new ExplorerFixture();
        var browser = f.Browser();
        var apple = f.File("apple.txt");
        var archive = f.File("archive.zip");
        var avocado = f.File("avocado.png");
        var banana = f.File("banana.txt");
        f.Listings[f.Root] = new FileSystemObject[] { apple, archive, avocado, banana };
        await browser.NavigateToAsync(f.Root);

        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = 0 };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var details = pane.FindControl<DataGrid>("Details")!;
            Assert.True(details.Focus());
            Dispatcher.UIThread.RunJobs();

            // Press 'a' -> should select first item starting with 'a' (apple)
            TypeAheadTests.Type(window, PhysicalKey.A, "a");
            Assert.Equal("apple.txt", browser.SelectedFile?.Name);

            // Press 'a' -> should select next item starting with 'a' (archive)
            TypeAheadTests.Type(window, PhysicalKey.A, "a");
            Assert.Equal("archive.zip", browser.SelectedFile?.Name);

            // Press 'a' -> should select next item starting with 'a' (avocado)
            TypeAheadTests.Type(window, PhysicalKey.A, "a");
            Assert.Equal("avocado.png", browser.SelectedFile?.Name);

            // Press 'a' -> should cycle back to apple.txt
            TypeAheadTests.Type(window, PhysicalKey.A, "a");
            Assert.Equal("apple.txt", browser.SelectedFile?.Name);

            // Press 'b' -> should select banana.txt
            pane.TypeAheadClock = TimeProvider.System;
            TypeAheadTests.Type(window, PhysicalKey.B, "b");
            Assert.Equal("banana.txt", browser.SelectedFile?.Name);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ShiftArrowDownAndUpExtendsAndShrinksSelectionRange()
    {
        var f = new ExplorerFixture();
        var browser = f.Browser();
        var file0 = f.File("file0.txt");
        var file1 = f.File("file1.txt");
        var file2 = f.File("file2.txt");
        var file3 = f.File("file3.txt");
        var file4 = f.File("file4.txt");
        f.Listings[f.Root] = new FileSystemObject[] { file0, file1, file2, file3, file4 };
        await browser.NavigateToAsync(f.Root);

        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = 0 };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var details = pane.FindControl<DataGrid>("Details")!;
            Assert.True(details.Focus());
            browser.SetSelectedItems(new[] { file1 });
            Dispatcher.UIThread.RunJobs();

            // Press Shift+Down -> expands selection to file1 and file2
            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, browser.SelectedItemCount);
            Assert.Contains(file1, browser.SelectedItems);
            Assert.Contains(file2, browser.SelectedItems);

            // Press Shift+Down -> expands selection to file1, file2, file3
            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(3, browser.SelectedItemCount);
            Assert.Contains(file3, browser.SelectedItems);

            // Press Shift+Up -> shrinks selection back to file1 and file2
            window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.ArrowUp, RawInputModifiers.Shift);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, browser.SelectedItemCount);
            Assert.DoesNotContain(file3, browser.SelectedItems);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ArrowDownOnUnselectedPaneSelectsFirstItem()
    {
        var f = new ExplorerFixture();
        var browser = f.Browser();
        var file0 = f.File("file0.txt");
        var file1 = f.File("file1.txt");
        f.Listings[f.Root] = new FileSystemObject[] { file0, file1 };
        await browser.NavigateToAsync(f.Root);

        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = 0 };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var details = pane.FindControl<DataGrid>("Details")!;
            Assert.True(details.Focus());
            Assert.Empty(browser.SelectedItems);

            // Press Down arrow -> selects first item
            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("file0.txt", browser.SelectedFile?.Name);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task DoubleClickOpensAnItemOnceAndEmptySpaceOrHeadersOpenNothing(int viewMode, bool folder)
    {
        var f = new ExplorerFixture();
        using var browser = f.Browser();
        FileSystemObject item = folder ? new DirectoryItem(f.Folder("folder")) : f.File("notes.txt");
        f.Listings[f.Root] = new[] { item };
        await browser.NavigateToAsync(f.Root);
        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = viewMode };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        var opened = new List<FileSystemObject>();
        pane.OpenRequested += (_, e) => opened.Add(e.Item);
        void DoubleClick(Point point)
        {
            for (var click = 0; click < 2; click++)
            {
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
            }
            Dispatcher.UIThread.RunJobs();
        }
        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var row = pane.GetVisualDescendants().OfType<Control>()
                .First(control => control is DataGridRow or ListBoxItem && control.IsEffectivelyVisible && ReferenceEquals(control.DataContext, item));
            DoubleClick(row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value);
            Assert.Same(item, Assert.Single(opened));

            DoubleClick(new Point(450, 400));
            if (viewMode == 0)
            {
                var header = pane.GetVisualDescendants().OfType<DataGridColumnHeader>().First(control => control.IsEffectivelyVisible && control.Bounds.Width > 0);
                DoubleClick(header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), window)!.Value);
            }
            Assert.Single(opened);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DoubleClickItemTriggersOpenRequested()
    {
        var f = new ExplorerFixture();
        var browser = f.Browser();
        var file0 = f.File("file0.txt");
        f.Listings[f.Root] = new FileSystemObject[] { file0 };
        await browser.NavigateToAsync(f.Root);

        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = 1 };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        FileSystemObject? opened = null;
        pane.OpenRequested += (_, e) => opened = e.Item;
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var list = pane.FindControl<ListBox>("List")!;
            Assert.True(list.Focus());

            var container = list.ContainerFromIndex(0) as ListBoxItem;
            Assert.NotNull(container);

            var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            var properties = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
            var args = new PointerPressedEventArgs(container, pointer, container, new Point(5, 5), 0, properties, KeyModifiers.None, 2);
            container.RaiseEvent(args);
            Dispatcher.UIThread.RunJobs();

            Assert.Same(file0, opened);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task DraggingSelectedItemDragsWholeSelection(int viewMode)
    {
        using var h = await SelectionHarness.Create(viewMode);
        h.Select(0, 1, 2);
        string? dragged = null;
        h.Pane.AddHandler(DragDrop.DragOverEvent, (_, e) => dragged = e.DataTransfer.TryGetValue(FolderPaneView.DragPathsFormat),
            RoutingStrategies.Bubble, true);
        var start = h.Center(1);

        h.Window.MouseDown(start, MouseButton.Left);
        Assert.Equal(3, h.Browser.SelectedItemCount);
        h.Window.MouseMove(start + new Point(12, 0), RawInputModifiers.LeftMouseButton);
        h.Window.MouseMove(start + new Point(14, 0), RawInputModifiers.LeftMouseButton);
        h.Window.MouseMove(start + new Point(16, 0), RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(h.Files.Take(3).Select(file => file.Path), dragged?.Split('\n'));
        h.Window.MouseUp(start + new Point(16, 0), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        h.AssertSelected(0, 1, 2);
    }

    private static IStorageItem StorageItem(string path) =>
        Mock.Of<IStorageFile>(file => file.Path == new Uri(path) && file.Name == System.IO.Path.GetFileName(path));

    [AvaloniaFact]
    public async Task ADragCarriesOneFileEntryPerItemForOtherApps()
    {
        using var h = await SelectionHarness.Create(0);
        h.Select(0, 1, 2);
        h.Pane.FindStorageItem = path => Task.FromResult<IStorageItem?>(path == h.Files[1].Path ? null : StorageItem(path));
        IDataTransfer? dragged = null;
        h.Pane.AddHandler(DragDrop.DragOverEvent, (_, e) => dragged = e.DataTransfer, RoutingStrategies.Bubble, true);
        var start = h.Center(1);
        h.Window.MouseDown(start, MouseButton.Left);
        foreach (var x in new[] { 12, 14, 16 }) h.Window.MouseMove(start + new Point(x, 0), RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(dragged);
        var paths = string.Join('\n', h.Files.Take(3).Select(file => file.Path));
        Assert.Equal(paths, dragged.TryGetValue(FolderPaneView.DragPathsFormat));
        Assert.Equal(paths, dragged.TryGetText());
        Assert.Equal([h.Files[0].Path, h.Files[2].Path], dragged.TryGetFiles()!.Select(file => file.Path.LocalPath));
        h.Window.MouseUp(start + new Point(16, 0), MouseButton.Left);
    }

    [AvaloniaFact]
    public async Task ReleasingBeforeTheFilesAreFoundStartsNoDrag()
    {
        using var h = await SelectionHarness.Create(0);
        var lookup = new TaskCompletionSource<IStorageItem?>();
        h.Pane.FindStorageItem = _ => lookup.Task;
        var dragged = false;
        h.Pane.AddHandler(DragDrop.DragOverEvent, (_, _) => dragged = true, RoutingStrategies.Bubble, true);
        var start = h.Center(1);
        h.Window.MouseDown(start, MouseButton.Left);
        h.Window.MouseMove(start + new Point(12, 0), RawInputModifiers.LeftMouseButton);
        h.Window.MouseUp(start + new Point(12, 0), MouseButton.Left);
        lookup.SetResult(null);
        Dispatcher.UIThread.RunJobs();
        h.Window.MouseMove(start + new Point(20, 0), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(dragged);
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task DraggingUnselectedItemDragsOnlyThatItem(int viewMode)
    {
        using var h = await SelectionHarness.Create(viewMode);
        h.Select(0, 1);
        string? dragged = null;
        h.Pane.AddHandler(DragDrop.DragOverEvent, (_, e) => dragged = e.DataTransfer.TryGetValue(FolderPaneView.DragPathsFormat),
            RoutingStrategies.Bubble, true);
        var start = h.Center(3);

        h.Window.MouseDown(start, MouseButton.Left);
        h.Window.MouseMove(start + new Point(12, 0), RawInputModifiers.LeftMouseButton);
        h.Window.MouseMove(start + new Point(14, 0), RawInputModifiers.LeftMouseButton);
        h.Window.MouseMove(start + new Point(16, 0), RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(h.Files[3].Path, dragged);
        h.Window.MouseUp(start + new Point(16, 0), MouseButton.Left);
        h.AssertSelected(3);
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ReleasingSelectedItemWithoutDraggingSelectsOnlyThatItem(int viewMode)
    {
        using var h = await SelectionHarness.Create(viewMode);
        h.Select(0, 1, 2);
        var start = h.Center(1);

        h.Window.MouseDown(start, MouseButton.Left);
        h.AssertSelected(0, 1, 2);
        h.Window.MouseMove(start + new Point(3, 0), RawInputModifiers.LeftMouseButton);
        h.Window.MouseUp(start + new Point(3, 0), MouseButton.Left);
        h.AssertSelected(1);

        h.Click(3, RawInputModifiers.Shift);
        h.AssertSelected(1, 2, 3);
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ReleasingFarFromPressedItemKeepsSelection(int viewMode)
    {
        using var h = await SelectionHarness.Create(viewMode);
        h.Select(0, 1, 2);

        h.Window.MouseDown(h.Center(1), MouseButton.Left);
        h.Window.MouseUp(new Point(890, 490), MouseButton.Left);

        h.AssertSelected(0, 1, 2);
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task PressWithoutReleaseDoesNotAffectLaterClicks(int viewMode)
    {
        using var h = await SelectionHarness.Create(viewMode);
        h.Select(0, 1, 2);
        IPointer? pointer = null;
        h.Pane.AddHandler(InputElement.PointerPressedEvent, (_, e) => pointer = e.Pointer, RoutingStrategies.Tunnel, true);

        h.Window.MouseDown(h.Center(1), MouseButton.Left);
        pointer!.Capture(null);
        h.Window.MouseMove(h.Center(2), RawInputModifiers.None);
        h.Window.MouseUp(h.Center(1), MouseButton.Left);
        h.AssertSelected(0, 1, 2);

        h.Click(3, h.Primary);
        h.AssertSelected(0, 1, 2, 3);
        h.Click(2);
        h.AssertSelected(2);
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task RefreshBetweenPressAndReleaseSelectsTheReplacementItem(int viewMode)
    {
        using var h = await SelectionHarness.Create(viewMode);
        h.Select(0, 1, 2);
        var start = h.Center(1);
        h.Window.MouseDown(start, MouseButton.Left);
        var replacements = h.Files.Select(file => (FileSystemObject)new FileItem(file.Path)).ToArray();
        h.Fixture.Listings[h.Fixture.Root] = replacements;
        await h.Browser.RefreshCommand.ExecuteAsync(null);
        h.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        h.Window.MouseUp(start, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.Same(replacements[1], Assert.Single(h.Browser.SelectedItems));
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ModifierClicksOnMultiSelectionStillExtendAndToggle(int viewMode)
    {
        using var h = await SelectionHarness.Create(viewMode);
        h.Click(0);
        h.AssertSelected(0);
        h.Click(2, RawInputModifiers.Shift);
        h.AssertSelected(0, 1, 2);
        h.Click(1, h.Primary);
        h.AssertSelected(0, 2);
        h.Click(3, h.Primary);
        h.AssertSelected(0, 2, 3);
        h.Click(1, RawInputModifiers.Shift);
        h.AssertSelected(1, 2, 3);
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task RightClickOnMultiSelectionKeepsIt(int viewMode)
    {
        using var h = await SelectionHarness.Create(viewMode);
        h.Select(0, 1, 2);

        h.Window.MouseDown(h.Center(1), MouseButton.Right);
        h.Window.MouseUp(h.Center(1), MouseButton.Right);

        h.AssertSelected(0, 1, 2);
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task DoubleClickInMultiSelectionOpensOnlyThatItem(int viewMode)
    {
        using var h = await SelectionHarness.Create(viewMode);
        var opened = new System.Collections.Generic.List<FileSystemObject>();
        h.Pane.OpenRequested += (_, e) => opened.Add(e.Item);

        // On a slow machine the two clicks can be too far apart for a double-click.
        for (var attempt = 0; attempt < 5 && opened.Count == 0; attempt++)
        {
            h.Select(0, 1, 2);
            h.Click(1);
            h.Click(1);
        }

        Assert.Same(h.Files[1], Assert.Single(opened.Distinct()));
        h.AssertSelected(1);
    }

    private sealed class SelectionHarness : IDisposable
    {
        private readonly int _viewMode;
        public ExplorerFixture Fixture { get; } = new();
        public FileBrowserViewModel Browser { get; }
        public FileItem[] Files { get; }
        public FolderPaneView Pane { get; }
        public Window Window { get; }
        public RawInputModifiers Primary => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

        private SelectionHarness(int viewMode)
        {
            _viewMode = viewMode;
            Browser = Fixture.Browser();
            Files = Enumerable.Range(0, 4).Select(index => Fixture.File($"file{index}.txt")).ToArray();
            Fixture.Listings[Fixture.Root] = Files;
            Pane = new FolderPaneView { DataContext = Browser, ViewModeIndex = viewMode };
            Window = new Window { Width = 900, Height = 500, Content = Pane };
        }

        public static async Task<SelectionHarness> Create(int viewMode)
        {
            var harness = new SelectionHarness(viewMode);
            await harness.Browser.NavigateToAsync(harness.Fixture.Root);
            harness.Window.Show();
            harness.Window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            return harness;
        }

        private Control Host => _viewMode switch
        {
            1 => Pane.FindControl<ListBox>("List")!,
            2 => Pane.FindControl<ListBox>("Icons")!,
            _ => Pane.FindControl<DataGrid>("Details")!
        };

        public void Select(params int[] indexes)
        {
            Browser.SetSelectedItems(indexes.Select(index => Files[index]));
            Dispatcher.UIThread.RunJobs();
            AssertSelected(indexes);
        }

        public Point Center(int index)
        {
            var row = Host.GetVisualDescendants().OfType<Control>()
                .First(control => control is DataGridRow or ListBoxItem && ReferenceEquals(control.DataContext, Files[index]));
            return row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), Window)!.Value;
        }

        public void Click(int index, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            var point = Center(index);
            Window.MouseDown(point, MouseButton.Left, modifiers);
            Window.MouseUp(point, MouseButton.Left, modifiers);
            Dispatcher.UIThread.RunJobs();
        }

        public void AssertSelected(params int[] indexes)
        {
            Dispatcher.UIThread.RunJobs();
            var expected = indexes.Select(index => Files[index].Name).ToArray();
            var visible = Host is DataGrid grid ? grid.SelectedItems : ((ListBox)Host).SelectedItems!;
            Assert.Equal(expected, Browser.SelectedItems.Select(item => item.Name).Order());
            Assert.Equal(expected, visible.Cast<FileSystemObject>().Select(item => item.Name).Order());
        }

        public void Dispose()
        {
            Window.Close();
            Browser.Dispose();
        }
    }
}
