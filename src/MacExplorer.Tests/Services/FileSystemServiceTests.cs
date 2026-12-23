using System.IO;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using MacExplorer.Services;

namespace MacExplorer.Tests.Services;

public class FileSystemServiceTests
{
    [Fact]
    public async Task GetFileSystemObjectsAsync_RejectsEmptyPathThroughPublicApi()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => new FileSystemService().GetFileSystemObjectsAsync("", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetFileSystemObjectsAsync_HonorsCancellationBeforeEnumeration()
    {
        using var temp = new TemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new FileSystemService().GetFileSystemObjectsAsync(temp.Path, cancellation.Token));
    }

    [Fact]
    public void EnumerateEntries_ReportsNamesKindsAndSymlinks()
    {
        using var temp = new TemporaryDirectory();
        temp.File("file.txt");
        temp.File(".hidden");
        var folder = temp.Folder("folder");
        Directory.CreateSymbolicLink(Path.Combine(temp.Path, "link"), folder);
        var entries = new FileSystemService().EnumerateEntries(temp.Path, TestContext.Current.CancellationToken).ToArray();
        Assert.Contains(entries, e => e.Name == "file.txt" && !e.IsDirectory && !e.IsReparsePoint && e.Path == Path.Combine(temp.Path, "file.txt"));
        Assert.Contains(entries, e => e.Name == ".hidden" && !e.IsDirectory);
        Assert.Contains(entries, e => e.Name == "folder" && e.IsDirectory && !e.IsReparsePoint);
        Assert.Contains(entries, e => e.Name == "link" && e.IsDirectory && e.IsReparsePoint);
    }

    [Fact]
    public void EnumerateEntries_HonorsCancellation()
    {
        using var temp = new TemporaryDirectory();
        temp.File("file.txt");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            new FileSystemService().EnumerateEntries(temp.Path, cancellation.Token).ToArray());
    }

    [Fact]
    public void EnumerateEntries_ThrowsForMissingDirectory()
    {
        using var temp = new TemporaryDirectory();
        Assert.Throws<DirectoryNotFoundException>(() =>
            new FileSystemService().EnumerateEntries(Path.Combine(temp.Path, "missing"), TestContext.Current.CancellationToken).ToArray());
    }

    [Fact]
    public async Task FileOperationsRoundTripAgainstTemporaryFilesystem()
    {
        using var temp = new TemporaryDirectory();
        var service = new FileSystemService();
        var source = temp.File("source.txt", "payload");
        var workspace = temp.Folder("workspace");
        var copied = Path.Combine(workspace, "copied.txt");
        var moved = Path.Combine(workspace, "moved.txt");
        var renamed = Path.Combine(workspace, "renamed.txt");

        await service.CopyAsync(source, copied);
        Assert.Equal("payload", await File.ReadAllTextAsync(copied, TestContext.Current.CancellationToken));
        Assert.True(File.Exists(source));

        await service.MoveAsync(copied, moved);
        Assert.False(File.Exists(copied));
        Assert.Equal("payload", await File.ReadAllTextAsync(moved, TestContext.Current.CancellationToken));

        await service.RenameAsync(moved, Path.GetFileName(renamed));
        Assert.False(File.Exists(moved));
        Assert.Equal("payload", await File.ReadAllTextAsync(renamed, TestContext.Current.CancellationToken));

        await service.DeleteAsync(renamed, permanently: true);
        Assert.False(File.Exists(renamed));
    }

    [Fact]
    public async Task CopyAsync_WithOverwrite_ReplacesExistingTarget()
    {
        using var temp = new TemporaryDirectory();
        var service = new FileSystemService();
        var source1 = temp.File("source1.txt", "payload 1");
        var source2 = temp.File("source2.txt", "payload 2");
        var target = Path.Combine(temp.Folder("dest"), "target.txt");

        await service.CopyAsync(source1, target);
        Assert.Equal("payload 1", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));

        await service.CopyAsync(source2, target, overwrite: true);
        Assert.Equal("payload 2", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CreateFolderAsync_RejectsExistingName()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(root, "Folder"));
        try
        {
            var service = new FileSystemService();
            await Assert.ThrowsAsync<IOException>(() => service.CreateFolderAsync(root, "Folder"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RenameAsync_RejectsPathTraversal()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "old.txt");
        await File.WriteAllTextAsync(file, "test", TestContext.Current.CancellationToken);
        try
        {
            var service = new FileSystemService();
            await Assert.ThrowsAsync<ArgumentException>(() => service.RenameAsync(file, "../escape.txt"));
            Assert.True(File.Exists(file));
        }
        finally { Directory.Delete(root, true); }
    }

    private static int CrossDeviceError => OperatingSystem.IsWindows() ? unchecked((int)0x80070011) : 18;

    [Fact]
    public async Task CrossDeviceDirectoryMoveCopiesCompleteTreeBeforeRemovingSource()
    {
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("source");
        temp.Folder("source/nested");
        temp.File("source/nested/keep.txt", "payload");
        var destination = Path.Combine(temp.Path, "destination");
        var moves = 0;
        var service = new FileSystemService((from, to) =>
        {
            Assert.Equal(source, from);
            Assert.Equal(destination, to);
            moves++;
            throw new IOException("cross-device", CrossDeviceError);
        });
        await service.MoveAsync(source, destination);
        Assert.Equal(1, moves);
        Assert.False(Directory.Exists(source));
        Assert.Equal("payload", await File.ReadAllTextAsync(Path.Combine(destination, "nested", "keep.txt"), TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(5)] // access denied
    [InlineData(17)] // EEXIST on Unix, not EXDEV
    [InlineData(39)] // directory not empty
    [InlineData(unchecked((int)0x80070050))] // Windows collision
    public async Task OtherDirectoryMoveIoErrorsNeverFallBackToCopy(int errorCode)
    {
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("source");
        var original = temp.File("source/keep.txt", "payload");
        var destination = Path.Combine(temp.Path, "destination");
        var error = new IOException("not cross-device", errorCode);
        var service = new FileSystemService((_, _) => throw error);
        Assert.Same(error, await Assert.ThrowsAsync<IOException>(() => service.MoveAsync(source, destination)));
        Assert.Equal("payload", await File.ReadAllTextAsync(original, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(destination));
    }

    [Fact]
    public async Task CrossDeviceDirectoryMoveWithExistingTargetNeverDeletesSourceOrOverwrites()
    {
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("source");
        var original = temp.File("source/keep.txt", "source");
        var destination = temp.Folder("destination");
        var existing = temp.File("destination/keep.txt", "destination");
        var service = new FileSystemService((_, _) => throw new IOException("cross-device", CrossDeviceError));
        await Assert.ThrowsAsync<IOException>(() => service.MoveAsync(source, destination));
        Assert.Equal("source", await File.ReadAllTextAsync(original, TestContext.Current.CancellationToken));
        Assert.Equal("destination", await File.ReadAllTextAsync(existing, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CrossDeviceDirectoryMoveWithIncompleteCopyPreservesEntireSource()
    {
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("source");
        var original = temp.File("source/keep.txt", "payload");
        var destination = Path.Combine(temp.Path, "destination");
        var service = new FileSystemService(
            (_, _) => throw new IOException("cross-device", CrossDeviceError),
            (src, dst, overwrite) =>
            {
                Directory.CreateDirectory(dst);
                throw new IOException("simulated incomplete copy failure");
            });
        var error = await Assert.ThrowsAsync<IOException>(() => service.MoveAsync(source, destination));
        Assert.Contains("simulated incomplete copy failure", error.Message);
        Assert.True(Directory.Exists(destination), "The fallback reached the recursive copy stage.");
        Assert.True(Directory.Exists(source));
        Assert.Equal("payload", await File.ReadAllTextAsync(original, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CopyAsyncRecreatesFileAndDirectorySymbolicLinksWithoutFollowingOrRecursing()
    {
        using var temp = new TemporaryDirectory();
        var sourceDir = temp.Folder("source");
        var targetFile = temp.File("target.txt", "target content");
        var targetDir = temp.Folder("targetDir");
        temp.File("targetDir/inside.txt", "inside target dir");

        var fileLink = Path.Combine(sourceDir, "file-link");
        var dirLink = Path.Combine(sourceDir, "dir-link");
        var brokenLink = Path.Combine(sourceDir, "broken-link");
        var brokenDirLink = Path.Combine(sourceDir, "broken-dir-link");
        File.CreateSymbolicLink(fileLink, targetFile);
        Directory.CreateSymbolicLink(dirLink, targetDir);
        File.CreateSymbolicLink(brokenLink, "/nonexistent/broken/path");
        Directory.CreateSymbolicLink(brokenDirLink, "/nonexistent/broken/dir");

        var destinationDir = Path.Combine(temp.Path, "destination");
        var service = new FileSystemService();

        await service.CopyAsync(sourceDir, destinationDir);

        var destFileLink = Path.Combine(destinationDir, "file-link");
        var destDirLink = Path.Combine(destinationDir, "dir-link");
        var destBrokenLink = Path.Combine(destinationDir, "broken-link");
        var destBrokenDirLink = Path.Combine(destinationDir, "broken-dir-link");

        Assert.True(File.Exists(destFileLink));
        var fileLinkInfo = new FileInfo(destFileLink);
        Assert.True((fileLinkInfo.Attributes & FileAttributes.ReparsePoint) != 0);
        Assert.Equal(targetFile, fileLinkInfo.LinkTarget);
        Assert.Equal("target content", await File.ReadAllTextAsync(destFileLink, TestContext.Current.CancellationToken));

        Assert.True(Directory.Exists(destDirLink));
        var dirLinkInfo = new DirectoryInfo(destDirLink);
        Assert.True((dirLinkInfo.Attributes & FileAttributes.ReparsePoint) != 0);
        Assert.Equal(targetDir, dirLinkInfo.LinkTarget);
        Assert.Equal("inside target dir", await File.ReadAllTextAsync(Path.Combine(destDirLink, "inside.txt"), TestContext.Current.CancellationToken));

        var brokenLinkInfo = new FileInfo(destBrokenLink);
        Assert.True((brokenLinkInfo.Attributes & FileAttributes.ReparsePoint) != 0);
        Assert.Equal("/nonexistent/broken/path", brokenLinkInfo.LinkTarget);

        var brokenDirLinkInfo = new FileInfo(destBrokenDirLink);
        Assert.True((brokenDirLinkInfo.Attributes & FileAttributes.ReparsePoint) != 0);
        Assert.Equal("/nonexistent/broken/dir", brokenDirLinkInfo.LinkTarget);
    }
}
