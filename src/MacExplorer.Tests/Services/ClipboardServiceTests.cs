using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class ClipboardServiceTests
{
    [Fact]
    public async Task CopyStoresNormalizedDistinctPathsAndNotifiesClear()
    {
        using var temp = new TemporaryDirectory();
        var source = temp.File("source.txt");
        var service = new ClipboardService(new FileSystemService());
        var notifications = 0;
        service.ClipboardChanged += (_, _) => notifications++;
        await service.CopyAsync(new[] { source, Path.Combine(temp.Path, ".", "source.txt") });
        Assert.Equal(source, Assert.Single(await service.GetClipboardPathsAsync()));
        Assert.Equal(ClipboardOperation.Copy, service.GetClipboardOperation());
        Assert.True(await service.HasClipboardDataAsync());
        await service.ClearAsync();
        Assert.False(await service.HasClipboardDataAsync());
        Assert.Null(service.GetClipboardOperation());
        Assert.Equal(2, notifications);
    }

    [Fact]
    public async Task CollisionResultReportsActualDestinationAndCopyPersistsAcrossPastes()
    {
        using var temp = new TemporaryDirectory();
        var source = temp.File("report.txt", "new content");
        var destination = temp.Folder("destination");
        var existing = Path.Combine(destination, "report.txt");
        await File.WriteAllTextAsync(existing, "do not overwrite", TestContext.Current.CancellationToken);
        var service = new ClipboardService(new FileSystemService());
        await service.CopyAsync(new[] { source });
        var first = Assert.Single((await service.PasteAsync(destination, TestContext.Current.CancellationToken)).Items);
        Assert.Equal(PasteItemStatus.Succeeded, first.Status);
        Assert.Equal(ClipboardOperation.Copy, first.Operation);
        Assert.Equal(source, first.SourcePath);
        Assert.Equal(Path.Combine(destination, "report 1.txt"), first.DestinationPath);
        Assert.Equal("new content", await File.ReadAllTextAsync(first.DestinationPath, TestContext.Current.CancellationToken));
        Assert.Equal("do not overwrite", await File.ReadAllTextAsync(existing, TestContext.Current.CancellationToken));
        var second = Assert.Single((await service.PasteAsync(destination, TestContext.Current.CancellationToken)).Items);
        Assert.Equal(Path.Combine(destination, "report 2.txt"), second.DestinationPath);
        Assert.Equal(PasteItemStatus.Succeeded, second.Status);
        Assert.Equal(source, Assert.Single(await service.GetClipboardPathsAsync()));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task PartialCutConsumesOnlySuccessfulEntriesAndFailedEntryCanBeRetried()
    {
        using var temp = new TemporaryDirectory();
        var source = temp.File("good.txt", "good");
        var missing = Path.Combine(temp.Path, "missing.txt");
        var destination = temp.Folder("destination");
        var service = new ClipboardService(new FileSystemService());
        await service.CutAsync(new[] { source, missing });
        var notifications = 0;
        service.ClipboardChanged += (_, _) => notifications++;
        var result = await service.PasteAsync(destination, TestContext.Current.CancellationToken);
        Assert.Collection(result.Items,
            item => { Assert.Equal(PasteItemStatus.Succeeded, item.Status); Assert.Equal(source, item.SourcePath); },
            item => { Assert.Equal(PasteItemStatus.Failed, item.Status); Assert.Equal(missing, item.SourcePath); Assert.False(string.IsNullOrWhiteSpace(item.Error)); });
        Assert.False(File.Exists(source));
        Assert.Equal("good", await File.ReadAllTextAsync(Path.Combine(destination, "good.txt"), TestContext.Current.CancellationToken));
        Assert.Equal(missing, Assert.Single(await service.GetClipboardPathsAsync()));
        Assert.Equal(ClipboardOperation.Cut, service.GetClipboardOperation());
        Assert.Equal(1, notifications);
        await File.WriteAllTextAsync(missing, "retry", TestContext.Current.CancellationToken);
        var retried = Assert.Single((await service.PasteAsync(destination, TestContext.Current.CancellationToken)).Items);
        Assert.Equal(PasteItemStatus.Succeeded, retried.Status);
        Assert.False(await service.HasClipboardDataAsync());
        Assert.Null(service.GetClipboardOperation());
        Assert.Equal(2, notifications);
    }

    [Fact]
    public async Task CutToSameParentIsSkippedAndRetainedWithoutCreatingDuplicate()
    {
        using var temp = new TemporaryDirectory();
        var source = temp.File("same.txt");
        var service = new ClipboardService(new FileSystemService());
        await service.CutAsync(new[] { source });
        var item = Assert.Single((await service.PasteAsync(temp.Path, TestContext.Current.CancellationToken)).Items);
        Assert.Equal(PasteItemStatus.Skipped, item.Status);
        Assert.True(File.Exists(source));
        Assert.Equal(source, Assert.Single(await service.GetClipboardPathsAsync()));
        Assert.Single(Directory.GetFiles(temp.Path));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task FolderCannotBePastedIntoItselfOrDescendant(bool cut, bool descendant)
    {
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("source");
        await File.WriteAllTextAsync(Path.Combine(source, "keep.txt"), "safe", TestContext.Current.CancellationToken);
        var destination = descendant ? temp.Folder("source/child") : source;
        var service = new ClipboardService(new FileSystemService());
        if (cut) await service.CutAsync(new[] { source });
        else await service.CopyAsync(new[] { source });
        var item = Assert.Single((await service.PasteAsync(destination, TestContext.Current.CancellationToken)).Items);
        Assert.Equal(PasteItemStatus.Failed, item.Status);
        Assert.False(string.IsNullOrWhiteSpace(item.Error));
        Assert.False(Directory.Exists(Path.Combine(destination, "source")));
        Assert.Equal("safe", await File.ReadAllTextAsync(Path.Combine(source, "keep.txt"), TestContext.Current.CancellationToken));
        Assert.Equal(source, Assert.Single(await service.GetClipboardPathsAsync()));
    }

    [Fact]
    public async Task CutFolderOntoItselfIsANoopNotADescendantMove()
    {
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("source");
        var service = new ClipboardService(new FileSystemService());
        await service.CutAsync(new[] { source });
        Assert.Equal(PasteItemStatus.Skipped, Assert.Single((await service.PasteAsync(source, TestContext.Current.CancellationToken)).Items).Status);
        Assert.Empty(Directory.GetFileSystemEntries(source));
        Assert.Equal(source, Assert.Single(await service.GetClipboardPathsAsync()));
    }

    [Fact]
    public async Task PrecancelledPasteDoesNotConsumeCutOrTouchFiles()
    {
        using var temp = new TemporaryDirectory();
        var source = temp.File("source.txt");
        var destination = temp.Folder("destination");
        var service = new ClipboardService(new FileSystemService());
        await service.CutAsync(new[] { source });
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var result = await service.PasteAsync(destination, cts.Token);
        Assert.True(result.IsCancelled);
        Assert.Empty(result.Items);
        Assert.True(File.Exists(source));
        Assert.Empty(Directory.GetFileSystemEntries(destination));
        Assert.Equal(source, Assert.Single(await service.GetClipboardPathsAsync()));
    }

    [Fact]
    public async Task CanPasteRequiresExistingDestinationAndClipboardData()
    {
        using var temp = new TemporaryDirectory();
        var service = new ClipboardService(new FileSystemService());
        Assert.False(await service.CanPasteAsync(temp.Path));
        await service.CopyAsync(new[] { temp.File("source.txt") });
        Assert.True(await service.CanPasteAsync(temp.Path));
        Assert.False(await service.CanPasteAsync(Path.Combine(temp.Path, "missing")));
    }

    [Fact]
    public async Task SystemClipboardChangesReplaceStaleInternalFileClipboard()
    {
        using var temp = new TemporaryDirectory();
        var original = temp.File("original.txt", "original");
        var external = temp.File("external.txt", "external");
        var destination = temp.Folder("destination");
        var provider = new MemoryFileClipboardProvider();
        var service = new ClipboardService(new FileSystemService(), provider);

        await service.CutAsync(new[] { original });
        provider.Paths = new[] { external };
        Assert.Equal(external, Assert.Single(await service.GetClipboardPathsAsync()));
        Assert.Equal(ClipboardOperation.Copy, service.GetClipboardOperation());

        var pasted = Assert.Single((await service.PasteAsync(destination, TestContext.Current.CancellationToken)).Items);
        Assert.Equal(PasteItemStatus.Succeeded, pasted.Status);
        Assert.Equal("external", await File.ReadAllTextAsync(pasted.DestinationPath, TestContext.Current.CancellationToken));
        Assert.True(File.Exists(original));

        provider.Paths = Array.Empty<string>();
        Assert.False(await service.HasClipboardDataAsync());
        Assert.Null(service.GetClipboardOperation());
    }

    [Fact]
    public async Task PasteReportsPerItemProgress()
    {
        using var temp = new TemporaryDirectory();
        var first = temp.File("first.txt");
        var second = temp.File("second.txt");
        var destination = temp.Folder("destination");
        var service = new ClipboardService(new FileSystemService());
        await service.CopyAsync(new[] { first, second });
        var progress = new RecordingProgress<PasteProgressEventArgs>();

        var result = await service.PasteAsync(destination, cancellationToken: TestContext.Current.CancellationToken, progress: progress);

        Assert.Equal(2, result.Items.Count);
        Assert.Collection(progress.Values,
            item => { Assert.Equal(1, item.CompletedCount); Assert.Equal(2, item.TotalCount); },
            item => { Assert.Equal(2, item.CompletedCount); Assert.Equal(2, item.TotalCount); });
    }

    [Fact]
    public async Task SuccessfulCutUpdatesTheOperatingSystemClipboard()
    {
        using var temp = new TemporaryDirectory();
        var source = temp.File("source.txt", "move");
        var destination = temp.Folder("destination");
        var provider = new MemoryFileClipboardProvider();
        var service = new ClipboardService(new FileSystemService(), provider);
        await service.CutAsync(new[] { source });

        var result = await service.PasteAsync(destination, TestContext.Current.CancellationToken);

        Assert.Equal(PasteItemStatus.Succeeded, Assert.Single(result.Items).Status);
        Assert.Empty(provider.Paths);
        Assert.Empty(await service.GetClipboardPathsAsync());
        Assert.Null(service.GetClipboardOperation());
    }

    [Fact]
    public async Task FailedSystemClipboardSyncDoesNotRestoreConsumedCutEntries()
    {
        using var temp = new TemporaryDirectory();
        var source = temp.File("source.txt", "move");
        var destination = temp.Folder("destination");
        var provider = new MemoryFileClipboardProvider();
        var service = new ClipboardService(new FileSystemService(), provider);
        await service.CutAsync(new[] { source });
        provider.FailSet = true;

        var result = await service.PasteAsync(destination, TestContext.Current.CancellationToken);

        Assert.Equal(PasteItemStatus.Succeeded, Assert.Single(result.Items).Status);
        Assert.Equal("clipboard failed", result.ClipboardSyncError);
        Assert.Empty(await service.GetClipboardPathsAsync());
        Assert.Null(service.GetClipboardOperation());
    }

    [Fact]
    public async Task CutOperationIsPreservedWhenSystemClipboardReturnsSymlinkResolvedOrTrailingSeparatorPaths()
    {
        using var temp = new TemporaryDirectory();
        var realDir = temp.Folder("real");
        var sourceFolder = temp.Folder("real/folder-to-move");
        await File.WriteAllTextAsync(Path.Combine(sourceFolder, "inside.txt"), "moved", TestContext.Current.CancellationToken);
        var aliasDir = Path.Combine(temp.Path, "alias");
        Directory.CreateSymbolicLink(aliasDir, realDir);
        var aliasSourceFolder = Path.Combine(aliasDir, "folder-to-move");
        var destination = temp.Folder("destination");

        var provider = new CanonicalizingFileClipboardProvider();
        var service = new ClipboardService(new FileSystemService(), provider);

        await service.CutAsync(new[] { aliasSourceFolder });
        Assert.Equal(aliasSourceFolder, Assert.Single(await service.GetClipboardPathsAsync()));
        Assert.Equal(ClipboardOperation.Cut, service.GetClipboardOperation());

        var result = await service.PasteAsync(destination, TestContext.Current.CancellationToken);
        var item = Assert.Single(result.Items);
        Assert.Equal(PasteItemStatus.Succeeded, item.Status);
        Assert.Equal(ClipboardOperation.Cut, item.Operation);
        Assert.False(Directory.Exists(sourceFolder));
        Assert.Equal("moved", await File.ReadAllTextAsync(Path.Combine(destination, "folder-to-move", "inside.txt"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PasteAsyncCopiesDirectoryAndFileSymbolicLinksSuccessfully()
    {
        using var temp = new TemporaryDirectory();
        var targetDir = temp.Folder("targetDir");
        await File.WriteAllTextAsync(Path.Combine(targetDir, "file.txt"), "hello", TestContext.Current.CancellationToken);
        var symlinkPath = Path.Combine(temp.Path, "ApplicationsLink");
        Directory.CreateSymbolicLink(symlinkPath, targetDir);

        var destination = temp.Folder("pasteDestination");
        var service = new ClipboardService(new FileSystemService());
        await service.CopyAsync(new[] { symlinkPath });

        var result = await service.PasteAsync(destination, TestContext.Current.CancellationToken);
        var item = Assert.Single(result.Items);
        Assert.Equal(PasteItemStatus.Succeeded, item.Status);
        Assert.Null(item.Error);

        var pastedLink = Path.Combine(destination, "ApplicationsLink");
        Assert.True(Directory.Exists(pastedLink));
        var dirInfo = new DirectoryInfo(pastedLink);
        Assert.True((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0);
        Assert.Equal(targetDir, dirInfo.LinkTarget);
        Assert.Equal("hello", await File.ReadAllTextAsync(Path.Combine(pastedLink, "file.txt"), TestContext.Current.CancellationToken));
    }

    private sealed class CanonicalizingFileClipboardProvider : IFileClipboardProvider
    {
        public IReadOnlyList<string> Paths { get; set; } = Array.Empty<string>();
        public Task SetFilesAsync(IReadOnlyCollection<string> paths)
        {
            Paths = paths.Select(path =>
            {
                var canonical = PathSafety.Canonical(path);
                return Directory.Exists(canonical) ? canonical + Path.DirectorySeparatorChar : canonical;
            }).ToArray();
            return Task.CompletedTask;
        }
        public Task<IReadOnlyList<string>> GetFilesAsync() => Task.FromResult(Paths);
    }

    private sealed class MemoryFileClipboardProvider : IFileClipboardProvider
    {
        public IReadOnlyList<string> Paths { get; set; } = Array.Empty<string>();
        public bool FailSet { get; set; }
        public Task SetFilesAsync(IReadOnlyCollection<string> paths)
        {
            if (FailSet) throw new IOException("clipboard failed");
            Paths = paths.ToArray();
            return Task.CompletedTask;
        }
        public Task<IReadOnlyList<string>> GetFilesAsync() => Task.FromResult(Paths);
    }

    private sealed class RecordingProgress<T> : IProgress<T>
    {
        public List<T> Values { get; } = new();
        public void Report(T value) => Values.Add(value);
    }
}
