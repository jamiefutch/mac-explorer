using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using MacExplorer.Services;
using MacExplorer.Tests.Services;
using MacExplorer.ViewModels;
using MacExplorer.Views;
using Xunit;

namespace MacExplorer.Tests.Views;

public class CrossVolumeDropTests
{
    [AvaloniaTheory]
    [InlineData("/", "/", RawInputModifiers.None, DragDropEffects.Move)]
    [InlineData("/", "/", RawInputModifiers.Alt, DragDropEffects.Copy)]
    [InlineData("/Volumes/USB", "/Volumes/USB", RawInputModifiers.None, DragDropEffects.Copy)]
    [InlineData("/", "/Volumes/USB", RawInputModifiers.None, DragDropEffects.Copy)]
    public async Task DropMatchesTheEffectShownWhileDragging(
        string firstVolume, string secondVolume, RawInputModifiers modifiers, DragDropEffects expected)
    {
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("source");
        var target = temp.Folder("target");
        var first = temp.File(Path.Combine("source", "a.txt"), "a");
        var second = temp.File(Path.Combine("source", "b.txt"), "b");
        var fileSystem = new FileSystemService();
        using var browser = new FileBrowserViewModel(fileSystem, new ClipboardService(fileSystem),
            new SearchService(fileSystem), new UndoRedoService(fileSystem));
        await browser.NavigateToAsync(target);
        var pane = new FolderPaneView
        {
            DataContext = browser,
            VolumeLocator = new FakeVolumeLocator((first, firstVolume), (second, secondVolume), (target, "/"))
        };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        DragDropEffects? shown = null;
        DragDropEffects? dropped = null;
        pane.AddHandler(DragDrop.DragOverEvent, (_, e) => shown = e.DragEffects, handledEventsToo: true);
        pane.AddHandler(DragDrop.DropEvent, (_, e) => dropped = e.DragEffects, handledEventsToo: true);
        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.Create(FolderPaneView.DragPathsFormat, string.Join('\n', first, second)));
            var point = new Point(450, 400);
            var allowed = DragDropEffects.Move | DragDropEffects.Copy;
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, allowed, modifiers);
            window.DragDrop(point, RawDragEventType.DragOver, transfer, allowed, modifiers);
            window.DragDrop(point, RawDragEventType.Drop, transfer, allowed, modifiers);
            for (var i = 0; i < 300 && (browser.IsBusy || Directory.GetFiles(target).Length < 2); i++)
                await Task.Delay(10, TestContext.Current.CancellationToken);

            Assert.Equal(expected, shown);
            Assert.Equal(expected, dropped);
            Assert.Equal(new[] { "a.txt", "b.txt" }, Directory.GetFiles(target).Select(Path.GetFileName).Order());
            Assert.Equal(expected == DragDropEffects.Copy ? 2 : 0, Directory.GetFiles(source).Length);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task VolumesAreLookedUpOncePerDragWhileCrossingItems(int viewMode)
    {
        using var temp = new TemporaryDirectory();
        var target = temp.Folder("target");
        for (var i = 0; i < 30; i++) temp.File(Path.Combine("target", $"file{i:00}.txt"));
        var sources = Enumerable.Range(0, 5).Select(i => temp.File($"source{i}.txt")).ToArray();
        var fileSystem = new FileSystemService();
        using var browser = new FileBrowserViewModel(fileSystem, new ClipboardService(fileSystem),
            new SearchService(fileSystem), new UndoRedoService(fileSystem));
        await browser.NavigateToAsync(target);
        var volumes = new FakeVolumeLocator(sources.Append(target).Select(path => (path, "/")).ToArray());
        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = viewMode, VolumeLocator = volumes };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        var entered = 0;
        pane.AddHandler(DragDrop.DragEnterEvent, (_, _) => entered++, handledEventsToo: true);
        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.Create(FolderPaneView.DragPathsFormat, string.Join('\n', sources)));
            var allowed = DragDropEffects.Move | DragDropEffects.Copy;
            void Drag(RawDragEventType type, double y)
            {
                window.DragDrop(new Point(200, y), type, transfer, allowed, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }

            Drag(RawDragEventType.DragEnter, 100);
            for (var y = 100; y <= 400; y += 10) Drag(RawDragEventType.DragOver, y);
            Assert.True(entered > 3);
            Assert.Equal(sources.Length + 1, volumes.Lookups);

            Drag(RawDragEventType.DragLeave, 400);
            Drag(RawDragEventType.DragEnter, 100);
            Drag(RawDragEventType.DragOver, 100);
            Assert.Equal(2 * (sources.Length + 1), volumes.Lookups);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DroppingItemsFromTwoDrivesDoesNotDuplicateTheOneAlreadyThere()
    {
        using var temp = new TemporaryDirectory();
        var target = temp.Folder("target");
        temp.Folder("source");
        var present = temp.File(Path.Combine("target", "a.txt"), "a");
        var foreign = temp.File(Path.Combine("source", "c.txt"), "c");
        var fileSystem = new FileSystemService();
        using var browser = new FileBrowserViewModel(fileSystem, new ClipboardService(fileSystem),
            new SearchService(fileSystem), new UndoRedoService(fileSystem));
        await browser.NavigateToAsync(target);
        var pane = new FolderPaneView
        {
            DataContext = browser,
            VolumeLocator = new FakeVolumeLocator((present, "/"), (target, "/"), (foreign, "/Volumes/USB"))
        };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.Create(FolderPaneView.DragPathsFormat, string.Join('\n', present, foreign)));
            var point = new Point(450, 400);
            var allowed = DragDropEffects.Move | DragDropEffects.Copy;
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, allowed, RawInputModifiers.None);
            window.DragDrop(point, RawDragEventType.DragOver, transfer, allowed, RawInputModifiers.None);
            window.DragDrop(point, RawDragEventType.Drop, transfer, allowed, RawInputModifiers.None);
            for (var i = 0; i < 300 && (browser.IsBusy || Directory.GetFiles(target).Length < 2); i++)
                await Task.Delay(10, TestContext.Current.CancellationToken);

            Assert.Equal(new[] { "a.txt", "c.txt" }, Directory.GetFiles(target).Select(Path.GetFileName).Order());
            Assert.True(File.Exists(foreign));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DroppingItemsBackIntoTheirOwnFolderDoesNothingWhenTheVolumeIsUnknown()
    {
        using var temp = new TemporaryDirectory();
        var file = temp.File("a.txt", "a");
        var fileSystem = new FileSystemService();
        using var browser = new FileBrowserViewModel(fileSystem, new ClipboardService(fileSystem),
            new SearchService(fileSystem), new UndoRedoService(fileSystem));
        await browser.NavigateToAsync(temp.Path);
        var pane = new FolderPaneView { DataContext = browser, VolumeLocator = new FakeVolumeLocator() };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        DragDropEffects? shown = null;
        DragDropEffects? dropped = null;
        pane.AddHandler(DragDrop.DragOverEvent, (_, e) => shown = e.DragEffects, handledEventsToo: true);
        pane.AddHandler(DragDrop.DropEvent, (_, e) => dropped = e.DragEffects, handledEventsToo: true);
        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.Create(FolderPaneView.DragPathsFormat, file));
            var point = new Point(450, 400);
            var allowed = DragDropEffects.Move | DragDropEffects.Copy;
            window.DragDrop(point, RawDragEventType.DragEnter, transfer, allowed, RawInputModifiers.None);
            window.DragDrop(point, RawDragEventType.DragOver, transfer, allowed, RawInputModifiers.None);
            window.DragDrop(point, RawDragEventType.Drop, transfer, allowed, RawInputModifiers.None);

            Assert.Equal(DragDropEffects.None, shown);
            Assert.Equal(DragDropEffects.None, dropped);
            Assert.Empty(browser.OperationHistory);
            Assert.Equal(new[] { file }, Directory.GetFiles(temp.Path));
        }
        finally { window.Close(); }
    }
}
