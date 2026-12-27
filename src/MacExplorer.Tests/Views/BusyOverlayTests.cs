using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using MacExplorer.Views;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Views;

public class BusyOverlayTests
{
    private static async Task WaitAsync(Func<bool> condition, int milliseconds = 5000)
    {
        for (var i = 0; i < milliseconds / 10 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    private static string? Shown(FolderPaneView pane) => pane.FindControl<StackPanel>("BusyOverlay") is { IsVisible: true } overlay
        ? overlay.Children.OfType<TextBlock>().Single().Text : null;

    [AvaloniaFact]
    public async Task SlowLoadsAndSearchesShowTheirOwnMessage()
    {
        var f = new ExplorerFixture();
        var load = new TaskCompletionSource<IEnumerable<object>>();
        var search = new TaskCompletionSource<IEnumerable<object>>();
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(f.Root, It.IsAny<CancellationToken>())).Returns(load.Task);
        f.Search.Setup(x => x.SearchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>())).Returns(search.Task);
        var browser = f.Browser();
        var pane = new FolderPaneView { DataContext = browser };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        window.Show();
        try
        {
            var navigate = browser.NavigateToAsync(f.Root);
            await WaitAsync(() => Shown(pane) is not null);
            Assert.Equal("Loading folder…", Shown(pane));
            load.SetResult([f.File("a.txt")]);
            await navigate;
            await WaitAsync(() => Shown(pane) is null);
            Assert.Null(Shown(pane));

            browser.SearchQuery = "a";
            await WaitAsync(() => Shown(pane) is not null);
            Assert.Equal("Searching this folder…", Shown(pane));
            browser.SearchQuery = "ab";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Searching this folder…", Shown(pane));
            search.SetResult([]);
            await WaitAsync(() => Shown(pane) is null);
            Assert.Null(Shown(pane));
        }
        finally { window.Close(); browser.Dispose(); }
    }

    [AvaloniaFact]
    public async Task AQuickLoadShowsNothing()
    {
        var f = new ExplorerFixture();
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(f.Root, It.IsAny<CancellationToken>())).Returns(async () =>
        {
            await Task.Delay(60);
            return new object[] { f.File("a.txt") };
        });
        var browser = f.Browser();
        var pane = new FolderPaneView { DataContext = browser };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        window.Show();
        var shown = false;
        pane.FindControl<StackPanel>("BusyOverlay")!.PropertyChanged += (_, e) => shown |= e.Property == Avalonia.Visual.IsVisibleProperty && e.NewValue is true;
        try
        {
            var navigate = browser.NavigateToAsync(f.Root);
            await WaitAsync(() => navigate.IsCompleted);
            await WaitAsync(() => false, 400);
            Assert.Single(browser.Files);
            Assert.False(shown);
        }
        finally { window.Close(); browser.Dispose(); }
    }

    [AvaloniaTheory]
    [InlineData("trash")]
    [InlineData("delete")]
    [InlineData("paste")]
    [InlineData("undo")]
    public async Task AFileOperationShowsNothing(string operation)
    {
        var f = new ExplorerFixture();
        var work = new TaskCompletionSource();
        var item = f.File("a.txt");
        f.Listings[f.Root] = [item];
        f.FileSystem.Setup(x => x.DeleteAsync(It.IsAny<string>(), It.IsAny<bool>())).Returns(work.Task);
        f.FileSystem.Setup(x => x.MoveToTrashAsync(It.IsAny<string>())).Returns(async () => { await work.Task; return null; });
        f.Clipboard.Setup(x => x.PasteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>(),
                It.IsAny<IProgress<PasteProgressEventArgs>?>(), It.IsAny<PasteConflictResolver?>(), It.IsAny<PasteSnapshot?>()))
            .Returns(async () => { await work.Task; return new PasteResult([]); });
        var undo = new Mock<IUndoRedoService>();
        undo.Setup(x => x.CanUndo).Returns(true);
        undo.Setup(x => x.UndoAsync()).Returns(work.Task);
        var browser = new FileBrowserViewModel(f.FileSystem.Object, f.Clipboard.Object, f.Search.Object, undo.Object);
        await browser.NavigateToAsync(f.Root);
        await f.Clipboard.Object.CopyAsync([f.File("b.txt").Path]);
        var pane = new FolderPaneView { DataContext = browser };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        window.Show();
        var shown = false;
        pane.FindControl<StackPanel>("BusyOverlay")!.PropertyChanged += (_, e) => shown |= e.Property == Avalonia.Visual.IsVisibleProperty && e.NewValue is true;
        try
        {
            await WaitAsync(() => browser.CanPaste);
            var running = operation switch
            {
                "undo" => browser.UndoCommand.ExecuteAsync(null),
                "paste" => browser.PasteCommand.ExecuteAsync(null),
                "delete" => browser.DeleteItemsPermanentlyAsync([item.Path]),
                _ => browser.DeleteItemsAsync([item.Path])
            };
            await WaitAsync(() => false, 500);
            Assert.True(browser.HasRunningOperation);
            Assert.False(browser.IsBusy);
            work.SetResult();
            await running;
            await WaitAsync(() => false, 300);
            Assert.False(shown);
        }
        finally { window.Close(); browser.Dispose(); }
    }
}
