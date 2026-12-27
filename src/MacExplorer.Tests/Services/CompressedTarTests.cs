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

public class CompressedTarTests
{
    private sealed class WatchingRunner(Func<IReadOnlyList<string>, Task>? before = null) : IArchiveProcessRunner
    {
        private readonly ArchiveProcessRunner _runner = new();
        public List<string> TemporaryFolders { get; } = [];
        public async Task<ArchiveProcessResult> RunAsync(string executable, IReadOnlyList<string> arguments,
            IProgress<string>? output, CancellationToken cancellationToken, string? input = null)
        {
            if (arguments.Contains("-tgzip")) TemporaryFolders.Add(arguments.Single(argument => argument.StartsWith("-o", StringComparison.Ordinal))[2..]);
            if (before is not null) await before(arguments);
            cancellationToken.ThrowIfCancellationRequested();
            return await _runner.RunAsync(executable, arguments, output, cancellationToken);
        }
    }

    private static string Create(TemporaryDirectory temp, string name)
    {
        temp.Folder("source/dir/sub");
        temp.File("source/dir/a.txt", "one");
        temp.File("source/dir/sub/b [1].txt", "two");
        temp.File("source/dir/s*.txt", "star");
        temp.File("source/dir/sx.txt", "other");
        var archive = Path.Combine(temp.Path, name);
        var start = new ProcessStartInfo("tar") { Environment = { ["COPYFILE_DISABLE"] = "1" } };
        foreach (var argument in new[] { "-czf", archive, "-C", Path.Combine(temp.Path, "source"), "dir" }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return archive;
    }

    private static ArchiveService Service(WatchingRunner runner)
    {
        var service = new ArchiveService(runner);
        Assert.SkipUnless(service.IsAvailable, "Needs 7-Zip.");
        return service;
    }

    [Theory]
    [InlineData("my.app.v1.tar.gz")]
    [InlineData("my.app.v1.tgz")]
    public async Task RealContentsAreListedAndExtracted(string name)
    {
        using var temp = new TemporaryDirectory();
        var runner = new WatchingRunner();
        var service = Service(runner);
        var archive = Create(temp, name);

        var info = await service.ListAsync(archive, TestContext.Current.CancellationToken);
        Assert.Equal(archive, info.ArchivePath);
        Assert.Equal(new[] { "dir", "dir/a.txt", "dir/s*.txt", "dir/sub", "dir/sub/b [1].txt", "dir/sx.txt" },
            info.Entries.Select(entry => entry.Path).Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "dir", "dir/sub" }, info.Entries.Where(entry => entry.IsDirectory).Select(entry => entry.Path).Order(StringComparer.Ordinal));

        var destination = Path.Combine(temp.Path, "out");
        await service.ExtractAsync(archive, null, destination, null, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("two", File.ReadAllText(Path.Combine(destination, "dir", "sub", "b [1].txt")));
        Assert.Equal("dir", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(destination))));
        Assert.Equal(2, runner.TemporaryFolders.Count);
        Assert.All(runner.TemporaryFolders, folder => Assert.False(Directory.Exists(folder)));
    }

    [Fact]
    public async Task OnlySelectedEntriesAreExtracted()
    {
        using var temp = new TemporaryDirectory();
        var service = Service(new WatchingRunner());
        var archive = Create(temp, "sample.tar.gz");
        var destination = Path.Combine(temp.Path, "out");

        await service.ExtractAsync(archive, ["dir/s*.txt", "dir/sub"], destination, null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "b [1].txt", "s*.txt" },
            Directory.GetFiles(destination, "*", SearchOption.AllDirectories).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellingLeavesNoTemporaryFile(bool afterUnpacking)
    {
        using var temp = new TemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        var runner = new WatchingRunner(arguments =>
        {
            if (arguments.Contains("-tgzip") != afterUnpacking) cancellation.Cancel();
            return Task.CompletedTask;
        });
        var service = Service(runner);
        var archive = Create(temp, "sample.tar.gz");
        var destination = Path.Combine(temp.Path, "out");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ExtractAsync(archive, null, destination, null, cancellationToken: cancellation.Token));

        Assert.False(Directory.Exists(Assert.Single(runner.TemporaryFolders)));
        Assert.Empty(Directory.GetFileSystemEntries(destination));
    }

    [Fact]
    public async Task ADamagedArchiveReportsAnErrorAndLeavesNoTemporaryFile()
    {
        using var temp = new TemporaryDirectory();
        var runner = new WatchingRunner();
        var service = Service(runner);
        var archive = temp.File("sample.tar.gz", "not an archive");

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ListAsync(archive, TestContext.Current.CancellationToken));

        Assert.False(Directory.Exists(Assert.Single(runner.TemporaryFolders)));
    }

    [Theory]
    [InlineData("/x/sample.tar.gz", "/x/sample")]
    [InlineData("/x/my.app.v1.TGZ", "/x/my.app.v1")]
    [InlineData("/x/my.app.v1.tar.gz", "/x/my.app.v1")]
    [InlineData("/x/a.b.zip", "/x/a.b")]
    [InlineData("/x/a.tar", "/x/a")]
    public void TheSuggestedFolderDropsTheWholeExtension(string archive, string folder) =>
        Assert.Equal(folder, ArchiveFormats.WithoutExtension(archive));
}
