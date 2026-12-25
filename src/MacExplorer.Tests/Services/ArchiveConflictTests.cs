using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class ArchiveConflictTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<(ArchiveService Service, string Archive, string Destination)> CreateAsync(TemporaryDirectory temp, string name)
    {
        var service = new ArchiveService();
        Assert.SkipUnless(service.IsAvailable, "Needs 7-Zip.");
        var source = temp.Folder("source/dir");
        foreach (var file in new[] { "a", "b", "c" }) temp.File($"source/dir/{file}.txt", "new " + file);
        var archive = Path.Combine(temp.Path, name);
        if (name.EndsWith(".zip", StringComparison.Ordinal)) await service.CreateAsync(archive, [source], ArchiveFormat.Zip, cancellationToken: Token);
        else
        {
            var start = new ProcessStartInfo("tar") { Environment = { ["COPYFILE_DISABLE"] = "1" } };
            foreach (var argument in new[] { "-czf", archive, "-C", Path.Combine(temp.Path, "source"), "dir" }) start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync(Token);
        }
        temp.Folder("out/dir");
        temp.File("out/dir/a.txt", "old a");
        return (service, archive, Path.Combine(temp.Path, "out"));
    }

    private static Dictionary<string, string> Contents(string folder) =>
        Directory.GetFiles(Path.Combine(folder, "dir")).ToDictionary(path => Path.GetFileName(path), File.ReadAllText);

    [Theory]
    [InlineData("x.zip", PasteConflictAction.Replace, 3, 0)]
    [InlineData("x.zip", PasteConflictAction.Skip, 2, 1)]
    [InlineData("x.zip", PasteConflictAction.KeepBoth, 3, 0)]
    [InlineData("x.tar.gz", PasteConflictAction.Replace, 3, 0)]
    [InlineData("x.tar.gz", PasteConflictAction.Skip, 2, 1)]
    [InlineData("x.tar.gz", PasteConflictAction.KeepBoth, 3, 0)]
    public async Task EachChoiceDoesWhatItSays(string name, PasteConflictAction action, int extracted, int skipped)
    {
        using var temp = new TemporaryDirectory();
        var (service, archive, destination) = await CreateAsync(temp, name);
        var asked = new List<string>();

        var result = await service.ExtractAsync(archive, null, destination, (existing, _) =>
        {
            asked.AddRange(existing);
            return Task.FromResult(action);
        }, cancellationToken: Token);

        Assert.Equal("dir/a.txt", Assert.Single(asked));
        Assert.Equal(new ArchiveExtraction(extracted, skipped), result);
        var files = Contents(destination);
        Assert.Equal(action == PasteConflictAction.Replace ? "new a" : "old a", files["a.txt"]);
        Assert.Equal("new b", files["b.txt"]);
        Assert.Equal(action == PasteConflictAction.KeepBoth ? 4 : 3, files.Count);
        if (action == PasteConflictAction.KeepBoth) Assert.Equal("new a", files["a_1.txt"]);
    }

    [Fact]
    public async Task CancellingTheQuestionExtractsNothing()
    {
        using var temp = new TemporaryDirectory();
        var (service, archive, destination) = await CreateAsync(temp, "x.zip");

        await Assert.ThrowsAsync<OperationCanceledException>(() => service.ExtractAsync(archive, null, destination,
            (_, _) => Task.FromResult(PasteConflictAction.Cancel), cancellationToken: Token));

        Assert.Equal("old a", Assert.Single(Contents(destination)).Value);
    }

    [Fact]
    public async Task OnlySelectedFilesThatExistAreAskedAbout()
    {
        using var temp = new TemporaryDirectory();
        var (service, archive, destination) = await CreateAsync(temp, "x.zip");
        Task<PasteConflictAction> Fail(IReadOnlyList<string> existing, CancellationToken token) => throw new InvalidOperationException("asked");

        Assert.Equal(new ArchiveExtraction(1, 0), await service.ExtractAsync(archive, ["dir/b.txt"], destination, Fail, cancellationToken: Token));
        Assert.Equal(new ArchiveExtraction(3, 0), await service.ExtractAsync(archive, null, Path.Combine(temp.Path, "fresh"), Fail, cancellationToken: Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExtractAsync(archive, ["dir"], destination, Fail, cancellationToken: Token));
    }

    [Fact]
    public async Task ReplacingALinkLeavesTheFileItPointsToAlone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses symbolic links.");
        using var temp = new TemporaryDirectory();
        var (service, archive, destination) = await CreateAsync(temp, "x.zip");
        var outside = temp.File("outside.txt", "precious");
        var link = Path.Combine(destination, "dir", "a.txt");
        File.Delete(link);
        File.CreateSymbolicLink(link, outside);

        await service.ExtractAsync(archive, null, destination, (_, _) => Task.FromResult(PasteConflictAction.Replace), cancellationToken: Token);

        Assert.Equal("precious", File.ReadAllText(outside));
        Assert.Null(new FileInfo(link).LinkTarget);
        Assert.Equal("new a", File.ReadAllText(link));
    }

    [Theory]
    [InlineData(1, 0, "Extracted 1 file")]
    [InlineData(38, 2, "Extracted 38 files, skipped 2 that already existed")]
    [InlineData(0, 3, "Extracted 0 files, skipped 3 that already existed")]
    public void TheMessageCountsFiles(int extracted, int skipped, string message) =>
        Assert.Equal(message, new ArchiveExtraction(extracted, skipped).Message);
}
