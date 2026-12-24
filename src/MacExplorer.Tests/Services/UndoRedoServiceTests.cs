using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class UndoRedoServiceTests
{
    private static UndoableOperation Op(string type, string source, string destination) =>
        new() { OperationType = type, SourcePath = source, DestinationPath = destination };

    [Fact]
    public async Task UndoingANewFolderMovesLaterContentToTrashAndRedoBringsItBack()
    {
        using var temp = new TemporaryDirectory();
        var trash = temp.Folder("trash");
        var undo = new UndoRedoService(new TrashingFileSystem(trash));
        var folder = temp.Folder("New folder");
        File.WriteAllText(Path.Combine(folder, "later.txt"), "work");
        await undo.RecordOperationAsync(Op("createfolder", "", folder));

        await undo.UndoAsync();
        Assert.False(Directory.Exists(folder));
        Assert.Equal("work", File.ReadAllText(Assert.Single(Directory.GetFiles(trash, "later.txt", SearchOption.AllDirectories))));

        await undo.RedoAsync();
        Assert.Equal("work", File.ReadAllText(Path.Combine(folder, "later.txt")));
    }

    [Fact]
    public async Task UndoingACopyKeepsEditsInTrash()
    {
        using var temp = new TemporaryDirectory();
        var trash = temp.Folder("trash");
        var undo = new UndoRedoService(new TrashingFileSystem(trash));
        var source = Path.Combine(temp.Path, "a.txt");
        var copy = Path.Combine(temp.Path, "b.txt");
        File.WriteAllText(source, "original");
        File.WriteAllText(copy, "edited");
        await undo.RecordOperationAsync(Op("copy", source, copy));

        await undo.UndoAsync();
        Assert.False(File.Exists(copy));
        Assert.Equal("edited", File.ReadAllText(Assert.Single(Directory.GetFiles(trash))));
        await undo.RedoAsync();
        Assert.Equal("edited", File.ReadAllText(copy));
    }

    [Fact]
    public async Task UndoFailsWithoutDeletingWhenTrashIsUnavailable()
    {
        using var temp = new TemporaryDirectory();
        var undo = new UndoRedoService(new TrashingFileSystem(temp.Path) { TrashError = new IOException("no trash") });
        var folder = temp.Folder("keep");
        await undo.RecordOperationAsync(Op("createfolder", "", folder));

        await Assert.ThrowsAsync<IOException>(undo.UndoAsync);
        Assert.True(Directory.Exists(folder));
        Assert.True(undo.CanUndo);
        Assert.False(undo.CanRedo);
    }

    [Fact]
    public async Task HistoryLimitDropsTheOldestOperation()
    {
        using var temp = new TemporaryDirectory();
        var undo = new UndoRedoService(new TrashingFileSystem(temp.Folder("trash")));
        for (var i = 0; i <= 100; i++) await undo.RecordOperationAsync(Op("createfolder", "", temp.Folder($"f{i}")));

        await undo.UndoAsync();
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "f100")));
        while (undo.CanUndo) await undo.UndoAsync();
        Assert.True(Directory.Exists(Path.Combine(temp.Path, "f0")));
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "f1")));
    }

    [Fact]
    public async Task AGroupUndoesInReverseAndSplitsWhenAStepFails()
    {
        using var temp = new TemporaryDirectory();
        var undo = new UndoRedoService(new TrashingFileSystem(temp.Folder("trash")));
        string P(string name) => Path.Combine(temp.Path, name);
        File.WriteAllText(P("a2"), "a");
        File.WriteAllText(P("b2"), "b");
        await undo.RecordOperationsAsync(new[] { Op("move", P("a"), P("a2")), Op("move", P("b"), P("b2")) });
        File.WriteAllText(P("a"), "in the way");

        await Assert.ThrowsAnyAsync<IOException>(undo.UndoAsync);
        Assert.True(File.Exists(P("b")));
        Assert.True(undo.CanUndo);
        Assert.True(undo.CanRedo);

        File.Delete(P("a"));
        await undo.UndoAsync();
        Assert.Equal("a", File.ReadAllText(P("a")));
        Assert.False(undo.CanUndo);
        await undo.RedoAsync();
        await undo.RedoAsync();
        Assert.True(File.Exists(P("a2")) && File.Exists(P("b2")));
    }
}
