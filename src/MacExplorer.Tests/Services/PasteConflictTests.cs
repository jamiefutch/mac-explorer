using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class PasteConflictTests
{
    private sealed class Setup : IDisposable
    {
        public TemporaryDirectory Temp { get; } = new();
        public TrashingFileSystem FileSystem { get; }
        public ClipboardService Clipboard { get; }
        public string Source { get; }
        public string Target { get; }
        public string Trash { get; }
        public List<PasteConflict> Asked { get; } = new();
        public Setup(params string[] conflicting)
        {
            Source = Temp.Folder("source"); Target = Temp.Folder("target"); Trash = Temp.Folder("trash");
            FileSystem = new TrashingFileSystem(Trash);
            Clipboard = new ClipboardService(FileSystem);
            foreach (var name in conflicting)
            {
                File.WriteAllText(Path.Combine(Source, name), "new");
                File.WriteAllText(Path.Combine(Target, name), "old");
            }
        }
        public string[] Sources => Directory.GetFiles(Source).Order().ToArray();
        public string Text(string name) => File.ReadAllText(Path.Combine(Target, name));
        public Task<PasteResult> Paste(PasteConflictAction action, bool all = false) => Clipboard.PasteAsync(Target,
            resolveConflict: (conflict, _) =>
            {
                Asked.Add(conflict);
                return Task.FromResult<PasteConflictDecision?>(new(action, all));
            });
        public void Dispose() => Temp.Dispose();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReplaceSendsTheOldItemToTrashAndUndoesAsOneStep(bool copy)
    {
        using var s = new Setup("a.txt");
        if (copy) await s.Clipboard.CopyAsync(s.Sources); else await s.Clipboard.CutAsync(s.Sources);
        var item = Assert.Single((await s.Paste(PasteConflictAction.Replace)).Items);
        Assert.Equal(PasteItemStatus.Succeeded, item.Status);
        Assert.Equal("new", s.Text("a.txt"));
        Assert.Equal(copy, File.Exists(Path.Combine(s.Source, "a.txt")));
        Assert.Equal("old", File.ReadAllText(item.ReplacedTrashPath!));

        var undo = new UndoRedoService(s.FileSystem);
        await undo.RecordOperationsAsync(FileTransfer.UndoSteps(item.SourcePath,
            new FileTransferResult(item.DestinationPath, true, item.ReplacedTrashPath), copy));
        await undo.UndoAsync();
        Assert.Equal("old", s.Text("a.txt"));
        Assert.Equal("new", File.ReadAllText(Path.Combine(s.Source, "a.txt")));
        await undo.RedoAsync();
        Assert.Equal("new", s.Text("a.txt"));
    }

    [Fact]
    public async Task SkipLeavesBothAndKeepsACutItemOnTheClipboard()
    {
        using var s = new Setup("a.txt");
        await s.Clipboard.CutAsync(s.Sources);
        Assert.Equal(PasteItemStatus.Skipped, Assert.Single((await s.Paste(PasteConflictAction.Skip)).Items).Status);
        Assert.Equal("old", s.Text("a.txt"));
        Assert.Single(await s.Clipboard.GetClipboardPathsAsync());
    }

    [Fact]
    public async Task KeepBothAddsASuffix()
    {
        using var s = new Setup("a.txt");
        await s.Clipboard.CopyAsync(s.Sources);
        await s.Paste(PasteConflictAction.KeepBoth);
        Assert.Equal("old", s.Text("a.txt"));
        Assert.Equal("new", s.Text("a 1.txt"));
    }

    [Fact]
    public async Task ApplyToAllAsksOnceAndCancelStopsTheRest()
    {
        using var all = new Setup("a.txt", "b.txt", "c.txt");
        await all.Clipboard.CopyAsync(all.Sources);
        await all.Paste(PasteConflictAction.Replace, all: true);
        Assert.Single(all.Asked);
        Assert.Equal(3, all.Asked[0].RemainingCount);
        Assert.Equal("new", all.Text("c.txt"));

        using var cancel = new Setup("a.txt", "b.txt");
        await cancel.Clipboard.CopyAsync(cancel.Sources);
        var result = await cancel.Paste(PasteConflictAction.Cancel);
        Assert.True(result.IsCancelled);
        Assert.Single(cancel.Asked);
        Assert.All(result.Items, item => Assert.Equal(PasteItemStatus.Cancelled, item.Status));
    }

    [Fact]
    public async Task AFailedReplaceKeepsTheExistingItemAndLeavesNoPartialFile()
    {
        using var s = new Setup("a.txt");
        await s.Clipboard.CopyAsync(s.Sources);
        s.FileSystem.FailCopyOf = s.Sources[0];
        Assert.Equal(PasteItemStatus.Failed, Assert.Single((await s.Paste(PasteConflictAction.Replace)).Items).Status);
        Assert.Equal("old", s.Text("a.txt"));
        Assert.Single(Directory.GetFileSystemEntries(s.Target));

        s.FileSystem.FailCopyOf = null;
        s.FileSystem.TrashError = new IOException("no trash");
        await s.Clipboard.CutAsync(s.Sources);
        Assert.Equal(PasteItemStatus.Failed, Assert.Single((await s.Paste(PasteConflictAction.Replace)).Items).Status);
        Assert.Equal("old", s.Text("a.txt"));
        Assert.Equal("new", File.ReadAllText(s.Sources[0]));
        Assert.Single(Directory.GetFileSystemEntries(s.Target));
    }

    [Fact]
    public async Task ReplaceRefusesAFolderThatContainsTheSource()
    {
        using var s = new Setup();
        var outer = Directory.CreateDirectory(Path.Combine(s.Target, "x")).FullName;
        var inner = Directory.CreateDirectory(Path.Combine(outer, "x")).FullName;
        await s.Clipboard.CutAsync(new[] { inner });
        Assert.Equal(PasteItemStatus.Failed, Assert.Single((await s.Paste(PasteConflictAction.Replace)).Items).Status);
        Assert.True(Directory.Exists(inner));
    }

    [Fact]
    public async Task CopyingIntoTheSameFolderDuplicatesWithoutAsking()
    {
        using var s = new Setup("a.txt");
        await s.Clipboard.CopyAsync(new[] { Path.Combine(s.Target, "a.txt") });
        await s.Paste(PasteConflictAction.Replace);
        Assert.Empty(s.Asked);
        Assert.Equal("old", s.Text("a 1.txt"));
    }
}
