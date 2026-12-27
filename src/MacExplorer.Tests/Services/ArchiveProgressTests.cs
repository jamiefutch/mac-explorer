using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class ArchiveProgressTests
{
    private const string Recorded = "\n7-Zip (z) 26.06 (arm64)\n\nScanning the drive:\n  0M Scan \b\b\b\b\b\b\b\b\b\b          \b\b\b\b\b\b\b\b\b\b"
        + "1 folder, 4 files, 570000000 bytes (544 MiB)\n\nCreating archive: a.zip\n\n  0%\b\b\b\b    \b\b\b\b  8% 4 + in/f 3.bin"
        + "\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b                   \b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b 17% 4 + in/f 3.bin"
        + "\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b                   \b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\b\nFiles read from disk: 4\nEverything is Ok\n"
        + "100%  : 0% : 0 MiB / 458 MiB : temporary archive moving ... in/f 3.bin\b\b\b     \b\b\b";

    private sealed class Reports(Action<ArchiveProgress>? seen = null) : IProgress<ArchiveProgress>
    {
        public List<ArchiveProgress> Values { get; } = [];
        public void Report(ArchiveProgress value) { Values.Add(value); seen?.Invoke(value); }
    }

    private sealed class Parts(Action<string> seen) : IProgress<string>
    {
        public void Report(string value) => seen(value);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(4096)]
    public void RecordedOutputGivesPercentagesAndCleanLines(int size)
    {
        var reports = new Reports();
        var text = new ConsoleText(new SevenZipProgress(reports, "Adding"));
        foreach (var block in Recorded.Chunk(size)) text.Append(block);
        text.Complete();
        Assert.Equal([new(0, ""), new(8, "Adding f 3.bin"), new(17, "Adding f 3.bin"), new(100, "Adding f 3.bin")], reports.Values);
        var lines = text.ToString().Split(Environment.NewLine);
        Assert.Contains("1 folder, 4 files, 570000000 bytes (544 MiB)", lines);
        Assert.Contains("Everything is Ok", lines);
        Assert.DoesNotContain(lines, line => line.Contains('%') || line.Contains('\b'));
    }

    [Fact]
    public void PercentagesNeverGoBackAndFitTheirPart()
    {
        var reports = new Reports();
        var second = new SevenZipProgress(reports, "Extracting", 50);
        foreach (var part in new[] { " 10% 1 - a", "  5% 1 - b", "Path = 90% off.txt", "100%" }) second.Report(part);
        Assert.Equal([55, 55, 100], reports.Values.Select(value => value.Percent));
    }

    [Fact]
    public void WindowsLineEndsAndReturnsAreKept()
    {
        var parts = new List<string>();
        var text = new ConsoleText(new Parts(parts.Add));
        text.Append("one\r\ntwo 1\rtwo 2\nlast");
        text.Complete();
        Assert.Equal(["one", "two 2", "last", ""], text.ToString().Split(Environment.NewLine));
        Assert.Equal(["one", "two 1", "two 2", "last"], parts);
    }

    [Fact]
    public async Task AToolThatWaitsForInputDoesNotHang()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Needs cat.");
        var result = await new ArchiveProcessRunner().RunAsync("/bin/cat", [], null, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public async Task CancellingAfterTheToolIsDoneReportsItsResult()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Needs sh.");
        using var cancellation = new CancellationTokenSource();
        var late = new Parts(_ => { Thread.Sleep(500); cancellation.Cancel(); });
        var result = await new ArchiveProcessRunner().RunAsync("/bin/sh", ["-c", "echo done"], late, cancellation.Token);
        Assert.Equal((0, "done"), (result.ExitCode, result.StandardOutput.Trim()));
    }

    [Theory]
    [InlineData("new.zip", ArchiveFormat.Zip)]
    [InlineData("new.7z", ArchiveFormat.SevenZip)]
    public async Task CancellingSevenZipLeavesNothingUnfinished(string name, ArchiveFormat format)
    {
        var service = new ArchiveService();
        Assert.SkipUnless(service.IsAvailable, "Needs 7-Zip.");
        using var temp = new TemporaryDirectory();
        var folder = temp.Folder("folder");
        var archive = Path.Combine(temp.Path, name);
        var content = new byte[60_000_000];
        new Random(1).NextBytes(content);
        File.WriteAllBytes(Path.Combine(folder, "big.bin"), content);
        async Task<bool> CancelAsync(Func<IProgress<ArchiveProgress>, CancellationToken, Task> action)
        {
            using var cancellation = new CancellationTokenSource();
            var reports = new Reports(value => cancellation.Cancel());
            var wasCancelled = false;
            try { await action(reports, cancellation.Token); }
            catch (OperationCanceledException) { wasCancelled = true; }
            Assert.NotEmpty(reports.Values);
            return wasCancelled;
        }

        var wasStopped = await CancelAsync((progress, token) => service.CreateAsync(archive, [folder], format, progress, token));
        Assert.Equal(wasStopped ? [folder] : [folder, archive], Directory.GetFileSystemEntries(temp.Path).OrderBy(path => path.Length));
        File.Delete(archive);

        await service.CreateAsync(archive, [temp.File("small.txt")], format);
        var before = File.ReadAllBytes(archive);
        wasStopped = await CancelAsync((progress, token) => service.AddAsync(archive, [folder], progress, token));
        Assert.Equal(wasStopped, before.AsSpan().SequenceEqual(File.ReadAllBytes(archive)));
        Assert.Equal(3, Directory.GetFileSystemEntries(temp.Path).Length);

        await service.AddAsync(archive, [folder]);
        var output = temp.Folder("out");
        await CancelAsync((progress, token) => service.ExtractAsync(archive, null, output, null, progress, token));
        var extracted = new FileInfo(Path.Combine(output, "folder", "big.bin"));
        Assert.True(!extracted.Exists || extracted.Length == content.Length);
    }
}
