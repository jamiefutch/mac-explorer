using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class BatchRenameTests
{
    private static string[] Files(TemporaryDirectory temp, params string[] names) => names.Select(name =>
    {
        var path = Path.Combine(temp.Path, name);
        File.WriteAllText(path, name);
        return path;
    }).ToArray();

    [Fact]
    public void PlanCombinesReplacePrefixSuffixAndPaddedNumbersButKeepsExtensions()
    {
        using var temp = new TemporaryDirectory();
        var paths = Files(temp, "img.img", "img2.png", ".gitignore");
        var plan = BatchRename.Plan(paths, new BatchRenameOptions("img", "photo", "x-", "-y", true, 9));
        Assert.Equal(new[] { "x-photo-y 09.img", "x-photo2-y 10.png", "x-.gitignore-y 11" }, plan.Select(item => item.NewName));
        Assert.All(plan, item => Assert.Null(item.Error));
    }

    [Fact]
    public void PlanFlagsInvalidDuplicateAndExistingNames()
    {
        using var temp = new TemporaryDirectory();
        var paths = Files(temp, "a1", "A2", "other");
        string?[] Errors(BatchRenameOptions options, params string[] of) => BatchRename.Plan(of, options).Select(item => item.Error).ToArray();
        Assert.All(Errors(new(Prefix: "x/"), paths[0]), Assert.NotNull);
        Assert.All(Errors(new("a1", "other"), paths[0]), Assert.NotNull);
        Assert.All(Errors(new("a1", "a2"), paths[0], paths[1]), Assert.NotNull);
    }

    [Fact]
    public async Task SwapsAndChainsSucceedAndUndoInOneStep()
    {
        using var temp = new TemporaryDirectory();
        var paths = Files(temp, "a", "b", "c");
        var fileSystem = new FileSystemService();
        var steps = new List<UndoableOperation>();
        await BatchRename.ApplyAsync(fileSystem, new[]
        {
            new BatchRenameItem(paths[0], "b", null), new BatchRenameItem(paths[1], "a", null), new BatchRenameItem(paths[2], "d", null)
        }, steps);
        string Read(string name) => File.ReadAllText(Path.Combine(temp.Path, name));
        Assert.Equal(("b", "a", "c"), (Read("a"), Read("b"), Read("d")));
        Assert.Equal(3, Directory.GetFiles(temp.Path).Length);

        var undo = new UndoRedoService(fileSystem);
        await undo.RecordOperationsAsync(steps);
        await undo.UndoAsync();
        Assert.Equal(("a", "b", "c"), (Read("a"), Read("b"), Read("c")));
        await undo.RedoAsync();
        Assert.Equal(("b", "a", "c"), (Read("a"), Read("b"), Read("d")));
    }

    [Fact]
    public async Task AFailureReversesRenamesAlreadyMade()
    {
        using var temp = new TemporaryDirectory();
        var paths = Files(temp, "a", "b");
        var plan = BatchRename.Plan(paths, new BatchRenameOptions(Prefix: "x"));
        File.WriteAllText(Path.Combine(temp.Path, "xb"), "appeared later");
        var steps = new List<UndoableOperation>();
        await Assert.ThrowsAnyAsync<Exception>(() => BatchRename.ApplyAsync(new FileSystemService(), plan, steps));
        Assert.Empty(steps);
        Assert.True(File.Exists(paths[0]) && File.Exists(paths[1]));
        Assert.Equal("appeared later", File.ReadAllText(Path.Combine(temp.Path, "xb")));
    }
}
