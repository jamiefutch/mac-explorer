using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using MacExplorer.Dialogs;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.ViewModels;

public class BackgroundOperationTests
{
    private sealed class Drives : IVolumeLocator
    {
        public string? VolumeOf(string path) => path.Contains("other-drive") ? "other" : "main";
    }

    private sealed class HeldFiles : FileSystemService, IFileSystemService
    {
        public Dictionary<string, TaskCompletionSource> Held { get; } = [];
        public List<string> Started { get; } = [];

        async Task IFileSystemService.CopyAsync(string sourcePath, string destinationPath, bool overwrite,
            IProgress<TransferProgress>? progress, CancellationToken cancellationToken)
        {
            Started.Add(Path.GetFileName(sourcePath));
            if (Held.TryGetValue(Path.GetFileName(sourcePath), out var held)) await held.Task.WaitAsync(cancellationToken);
            await CopyAsync(sourcePath, destinationPath, overwrite, progress, cancellationToken);
        }
    }

    private readonly HeldFiles _files = new();
    private readonly FileOperationQueue _queue = new(new Drives());
    private readonly UndoRedoService _undo;
    private readonly ClipboardService _clipboard;

    public BackgroundOperationTests()
    {
        _undo = new UndoRedoService(_files);
        _clipboard = new ClipboardService(_files);
    }

    private FileBrowserViewModel Browser() => new(_files, _clipboard, new SearchService(_files), _undo, queue: _queue);

    private TaskCompletionSource Hold(string name) => _files.Held[name] = new TaskCompletionSource();

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++) await Task.Delay(5);
        Assert.True(condition());
    }

    [AvaloniaFact]
    public async Task ThePaneStaysUsableWhileFilesAreCopied()
    {
        using var temp = new TemporaryDirectory();
        var (a, target) = (temp.File("a.txt"), temp.Folder("target"));
        temp.File("rename-me.txt");
        using var browser = Browser();
        await browser.NavigateToAsync(temp.Path);
        var held = Hold("a.txt");
        var copy = browser.TransferPathsAsync([a], target, copy: true);
        Assert.True(browser.HasRunningOperation);
        Assert.False(browser.IsBusy);

        await browser.RenameItemAsync(Path.Combine(temp.Path, "rename-me.txt"), "renamed.txt");
        Assert.Contains(browser.Files, item => item.Name == "renamed.txt");
        await browser.NavigateToAsync(target);
        Assert.Equal(target, browser.CurrentPath);
        await Assert.ThrowsAsync<InvalidOperationException>(() => browser.RenameItemAsync(a, "b.txt"));

        held.SetResult();
        await copy;
        Assert.Equal("a.txt", Assert.Single(browser.Files).Name);
        Assert.False(browser.HasRunningOperation);
    }

    [AvaloniaFact]
    public async Task TransfersOnOneDriveWaitAndEachCanBeCancelledAlone()
    {
        using var temp = new TemporaryDirectory();
        var paths = new[] { "a", "b", "c" }.Select(name => temp.File(name)).ToArray();
        var targets = new[] { "1", "2", "other-drive" }.Select(temp.Folder).ToArray();
        using var browser = Browser();
        await browser.NavigateToAsync(temp.Path);
        var (heldA, heldB) = (Hold("a"), Hold("b"));
        var first = browser.TransferPathsAsync([paths[0]], targets[0], copy: true);
        var second = browser.TransferPathsAsync([paths[1]], targets[1], copy: true);
        await Until(() => _files.Started.Count == 1);
        var (waiting, running) = (browser.OperationHistory[0], browser.OperationHistory[1]);
        Assert.Equal("Waiting", waiting.Status);
        Assert.Equal("Copying “b” to 2", waiting.Title);

        running.CancelCommand!.Execute(null);
        await first;
        Assert.Equal("Cancelled", running.Status);
        await Until(() => _files.Started.Count == 2);
        Assert.True(waiting.IsActive);
        heldB.SetResult();
        await second;
        Assert.Equal("Completed", waiting.Status);
        Assert.False(File.Exists(Path.Combine(targets[0], "a")));
        Assert.True(File.Exists(Path.Combine(targets[1], "b")));
        heldA.SetResult();
    }

    [AvaloniaFact]
    public async Task UndoTakesBackWhatFinishedLastAndIsRefusedForItemsInUse()
    {
        using var temp = new TemporaryDirectory();
        var (a, b, target) = (temp.File("a"), temp.File("b"), temp.Folder("target"));
        using var browser = Browser();
        await browser.NavigateToAsync(temp.Path);
        var held = Hold("a");
        var copy = browser.TransferPathsAsync([a], target, copy: true);
        await browser.RenameItemAsync(b, "c");
        await browser.UndoCommand.ExecuteAsync(null);
        Assert.True(File.Exists(b));
        Assert.Equal("Operation undone", browser.StatusMessage);
        held.SetResult();
        await copy;

        held = Hold("target");
        var again = browser.TransferPathsAsync([target], temp.Folder("second"), copy: true);
        await browser.UndoCommand.ExecuteAsync(null);
        Assert.StartsWith("Undo failed", browser.StatusMessage);
        Assert.True(File.Exists(Path.Combine(target, "a")));
        held.SetResult();
        await again;
    }

    [AvaloniaFact]
    public async Task PastingTheSameCutItemsTwiceMovesThemOnce()
    {
        using var temp = new TemporaryDirectory();
        var (a, target) = (temp.File("a"), temp.Folder("target"));
        temp.File("blocker");
        using var browser = Browser();
        await browser.NavigateToAsync(target);
        var held = Hold("blocker");
        var blocking = browser.TransferPathsAsync([Path.Combine(temp.Path, "blocker")], temp.Folder("elsewhere"), copy: true);
        await _clipboard.CutAsync([a]);
        await browser.RefreshClipboardAvailabilityAsync();
        var first = browser.PasteCommand.ExecuteAsync(null);
        await browser.PasteCommand.ExecuteAsync(null);
        Assert.Equal("These items are already being moved", browser.StatusMessage);
        held.SetResult();
        await Task.WhenAll(blocking, first);
        Assert.True(File.Exists(Path.Combine(target, "a")));
        Assert.False(File.Exists(a));
    }

    [AvaloniaFact]
    public async Task APasteUsesWhatTheClipboardHeldWhenItWasChosen()
    {
        using var temp = new TemporaryDirectory();
        var (a, b, blocker, target) = (temp.File("a"), temp.File("b"), temp.File("blocker"), temp.Folder("target"));
        using var browser = Browser();
        await browser.NavigateToAsync(target);
        var held = Hold("blocker");
        var blocking = browser.TransferPathsAsync([blocker], temp.Folder("elsewhere"), copy: true);
        await _clipboard.CopyAsync([a]);
        await browser.RefreshClipboardAvailabilityAsync();
        var paste = browser.PasteCommand.ExecuteAsync(null);
        await Until(() => browser.OperationHistory.Count == 2);
        await _clipboard.CutAsync([b]);
        held.SetResult();
        await Task.WhenAll(blocking, paste);
        Assert.Equal(["a"], Directory.GetFiles(target).Select(Path.GetFileName));
        Assert.Equal([b], await _clipboard.GetClipboardPathsAsync());
        Assert.Equal(ClipboardOperation.Cut, _clipboard.GetClipboardOperation());
    }

    [AvaloniaFact]
    public async Task AQuestionOfAClosedPaneIsAskedInAnOpenWindow()
    {
        using var temp = new TemporaryDirectory();
        var (a, target) = (temp.File("a", "new"), temp.Folder("target"));
        File.WriteAllText(Path.Combine(target, "a"), "old");
        var closed = new Mock<IExplorerDialogService>();
        closed.Setup(x => x.IsClosed).Returns(true);
        var open = new Mock<IExplorerDialogService>();
        open.Setup(x => x.ResolveConflictAsync(It.IsAny<PasteConflict>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PasteConflictDecision(PasteConflictAction.KeepBoth, false));
        _queue.OpenDialogs = () => open.Object;
        var browser = Browser();
        browser.ConfigureDialogs(closed.Object);
        await browser.NavigateToAsync(temp.Path);
        var copy = browser.TransferPathsAsync([a], target, copy: true);
        browser.Dispose();
        await copy;
        Assert.Equal(2, Directory.GetFiles(target).Length);
        closed.Verify(x => x.ResolveConflictAsync(It.IsAny<PasteConflict>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [AvaloniaFact]
    public async Task OpeningAnotherFolderEndsABackgroundRefresh()
    {
        var f = new ExplorerFixture();
        var next = f.Folder("next");
        f.Listings[next] = [f.File("next/inside.txt")];
        using var browser = f.Browser();
        await browser.NavigateToAsync(f.Root);
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(f.Root, It.IsAny<CancellationToken>()))
            .Returns((string _, CancellationToken token) => new TaskCompletionSource<IEnumerable<object>>().Task.WaitAsync(token));
        var refresh = browser.RefreshIfAffectedAsync([f.Root]);
        Assert.True(browser.IsWorking);
        Assert.False(browser.IsBusy);
        await browser.NavigateToAsync(next);
        await refresh;
        Assert.Equal(next, browser.CurrentPath);
        Assert.Equal("inside.txt", Assert.Single(browser.Files).Name);
        Assert.False(browser.IsWorking);
    }
}
