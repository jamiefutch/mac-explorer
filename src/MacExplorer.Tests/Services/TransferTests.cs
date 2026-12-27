using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public sealed class TransferTests
{
    internal sealed class Reports(Action<TransferProgress> report) : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value) => report(value);
    }

    private sealed class PasteReports(Action<PasteProgressEventArgs> report) : IProgress<PasteProgressEventArgs>
    {
        public void Report(PasteProgressEventArgs value) => report(value);
    }

    private static FileSystemService WithoutCloning() => new(Directory.Move, cloneFile: (_, _) => false);

    private static byte[] LargeFile(string path)
    {
        var content = new byte[9 * 1024 * 1024 + 3];
        new Random(2).NextBytes(content);
        File.WriteAllBytes(path, content);
        return content;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellingInsideAFileLeavesNothingIncomplete(bool overwrite)
    {
        using var temp = new TemporaryDirectory();
        var source = Path.Combine(temp.Path, "large.bin");
        LargeFile(source);
        var target = Path.Combine(temp.Folder("target"), "large.bin");
        if (overwrite) File.WriteAllText(target, "existing");
        using var cancellation = new CancellationTokenSource();
        var blocks = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WithoutCloning().CopyAsync(source, target, overwrite,
            new Reports(_ => { if (++blocks == 2) cancellation.Cancel(); }), cancellation.Token));

        Assert.Equal(2, blocks);
        Assert.Equal(overwrite ? [target] : [], Directory.GetFileSystemEntries(Path.GetDirectoryName(target)!));
        if (overwrite) Assert.Equal("existing", File.ReadAllText(target));
    }

    [Fact]
    public async Task ALargeFileKeepsItsContentAndAttributes()
    {
        if (OperatingSystem.IsWindows()) return;
        using var temp = new TemporaryDirectory();
        var source = Path.Combine(temp.Path, "large.bin");
        var content = LargeFile(source);
        File.SetLastWriteTimeUtc(source, new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        File.SetUnixFileMode(source, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var target = Path.Combine(temp.Path, "copy.bin");
        if (OperatingSystem.IsMacOS())
        {
            File.SetUnixFileMode(source, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            ExFatCopyTests.Run("/usr/bin/xattr", "-w", "com.example.test", "tag", source);
            File.SetUnixFileMode(source, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            ExFatCopyTests.Run("/usr/bin/chflags", "uchg", source);
        }
        try
        {
            await WithoutCloning().CopyAsync(source, target);
            Assert.Equal(content, File.ReadAllBytes(target));
            Assert.Equal(File.GetLastWriteTimeUtc(source), File.GetLastWriteTimeUtc(target));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserExecute, File.GetUnixFileMode(target));
            if (OperatingSystem.IsMacOS()) Assert.Equal("tag", ExFatCopyTests.Run("/usr/bin/xattr", "-p", "com.example.test", target));
        }
        finally
        {
            if (OperatingSystem.IsMacOS())
                foreach (var path in new[] { source, target }.Where(File.Exists)) ExFatCopyTests.Run("/usr/bin/chflags", "nouchg", path);
        }
        Assert.Equal(2, Directory.GetFiles(temp.Path).Length);
    }

    [Fact]
    public async Task CancellingInsideAFolderKeepsWhatWasCopiedAndUndoRemovesExactlyThat()
    {
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("photos");
        for (var index = 0; index < 20; index++) temp.File($"photos/{index}.txt", "photo");
        var destination = temp.Folder("destination");
        temp.File("destination/other.txt", "other");
        using var cancellation = new CancellationTokenSource();
        var files = 0;
        var fileSystem = new TrashingFileSystem(temp.Folder("trash"), (_, _) =>
        {
            if (++files == 6) cancellation.Cancel();
            return false;
        });
        var clipboard = new ClipboardService(fileSystem);
        await clipboard.CopyAsync([source, temp.File("later.txt")]);

        var result = await clipboard.PasteAsync(destination, cancellation.Token);

        Assert.True(result.IsCancelled);
        Assert.Equal([true, false], result.Items.Select(item => item.IsPartial));
        Assert.All(result.Items, item => Assert.Equal(PasteItemStatus.Cancelled, item.Status));
        var copied = Directory.GetFiles(Path.Combine(destination, "photos"));
        Assert.Equal(6, copied.Length);
        Assert.All(copied, path => Assert.Equal("photo", File.ReadAllText(path)));

        var undo = new UndoRedoService(fileSystem);
        await undo.RecordOperationsAsync(FileTransfer.UndoSteps(source, result.Items[0].Transfer!, copy: true));
        await undo.UndoAsync();
        Assert.Equal(["other.txt"], Directory.GetFileSystemEntries(destination).Select(Path.GetFileName));
        Assert.Equal(20, Directory.GetFiles(source).Length);
    }

    [Fact]
    public async Task CancellingBetweenItemsKeepsTheFinishedOnes()
    {
        using var temp = new TemporaryDirectory();
        var destination = temp.Folder("destination");
        using var cancellation = new CancellationTokenSource();
        var clipboard = new ClipboardService(new FileSystemService(Directory.Move, cloneFile: (_, _) =>
        {
            cancellation.Cancel();
            return false;
        }));
        await clipboard.CopyAsync([temp.File("a.txt", "a"), temp.File("b.txt", "b"), temp.File("c.txt", "c")]);

        var result = await clipboard.PasteAsync(destination, cancellation.Token);

        Assert.Equal([PasteItemStatus.Succeeded, PasteItemStatus.Cancelled, PasteItemStatus.Cancelled], result.Items.Select(item => item.Status));
        Assert.Equal(["a.txt"], Directory.GetFiles(destination).Select(Path.GetFileName));
    }

    [Fact]
    public async Task BytesAreReportedDuringASingleItem()
    {
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("films");
        for (var index = 0; index < 8; index++) temp.File($"films/{index}.txt", "film!");
        var clipboard = new ClipboardService(new FileSystemService(Directory.Move, cloneFile: (_, _) =>
        {
            Thread.Sleep(120);
            return false;
        }));
        await clipboard.CopyAsync([source]);
        var reports = new System.Collections.Concurrent.ConcurrentQueue<PasteProgressEventArgs>();

        await clipboard.PasteAsync(temp.Folder("destination"), default, new PasteReports(reports.Enqueue));

        var during = reports.Where(report => report.CompletedCount == 0).Select(report => report.Bytes!).ToArray();
        Assert.True(during.Length > 2);
        Assert.Null(during[0].Fraction);
        Assert.Equal(40, during[^1].TotalBytes);
        Assert.Equal(8, during[^1].TotalFiles);
        Assert.True(during.Zip(during.Skip(1)).All(pair => pair.First.Bytes <= pair.Second.Bytes));
        Assert.Equal((1, 1d), (reports.Last().CompletedCount, reports.Last().Bytes!.Fraction));
    }

    [Fact]
    public void ProgressIsReadable()
    {
        Assert.Equal(("40%", "18.2 GB of 44.6 GB, 1,204 of 3,310 files"), Text(new ByteProgress((long)(18.2 * (1L << 30)), (long)(44.6 * (1L << 30)), 1204, 3310)));
        Assert.Equal((string.Empty, "2.0 KB, 3 files. Counting the rest…"), Text(new ByteProgress(2048, null, 3, null)));
        static (string, string) Text(ByteProgress progress) => (progress.Percent, progress.Text);
    }
}
