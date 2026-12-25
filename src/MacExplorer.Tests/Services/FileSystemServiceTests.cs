using System.IO;
using System;
using System.Linq;
using System.Runtime.Versioning;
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

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode ReadOnly = UnixFileMode.UserRead | UnixFileMode.UserExecute
        | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
    private static readonly DateTime OldDate = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private static async Task<string> RunAsync(string tool, params string[] arguments)
    {
        var start = new System.Diagnostics.ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = System.Diagnostics.Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        var output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.True(process.ExitCode == 0, await error);
        return output.Trim();
    }

    [UnsupportedOSPlatform("windows")]
    private static async Task MarkFolderAsync(string path, string attribute, UnixFileMode mode)
    {
        await RunAsync("/usr/bin/xattr", "-w", "user.test", attribute, path);
        Directory.SetLastWriteTimeUtc(path, OldDate);
        File.SetUnixFileMode(path, mode);
    }

    [UnsupportedOSPlatform("windows")]
    private static async Task AssertFolderAsync(string path, string attribute, UnixFileMode mode)
    {
        Assert.Equal(mode, File.GetUnixFileMode(path));
        Assert.Equal(OldDate, Directory.GetLastWriteTimeUtc(path));
        Assert.Equal(attribute, await RunAsync("/usr/bin/xattr", "-p", "user.test", path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [UnsupportedOSPlatform("windows")]
    public async Task FolderTransfersKeepPermissionsDatesAndExtendedAttributesAtEveryLevel(bool move)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder metadata.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("source");
        var nested = temp.Folder("source/nested");
        temp.File("source/nested/keep.txt", "payload");
        var group = OwnerOnly | UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
        await MarkFolderAsync(nested, "inner", group);
        await MarkFolderAsync(source, "outer", OwnerOnly);
        var destination = Path.Combine(temp.Path, "destination");
        var service = new FileSystemService((_, _) => throw new IOException("cross-device", CrossDeviceError));

        if (move) await service.MoveAsync(source, destination);
        else await service.CopyAsync(source, destination);

        Assert.Equal(!move, Directory.Exists(source));
        await AssertFolderAsync(destination, "outer", OwnerOnly);
        await AssertFolderAsync(Path.Combine(destination, "nested"), "inner", group);
        Assert.Equal("payload", await File.ReadAllTextAsync(Path.Combine(destination, "nested", "keep.txt"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CopyAsync_KeepsFinderTagsButNotAccessListsOfFolders()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder metadata.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("source");
        const string Tags = "com.apple.metadata:_kMDItemUserTags";
        await RunAsync("/usr/bin/xattr", "-w", Tags, "(\"Red\\n6\")", source);
        await RunAsync("/bin/chmod", "+a", "everyone deny delete", source);
        var destination = Path.Combine(temp.Path, "destination");

        await new FileSystemService().CopyAsync(source, destination);

        var tags = await RunAsync("/usr/bin/xattr", "-px", Tags, destination);
        var acl = await RunAsync("/bin/ls", "-lde", destination);
        Assert.Equal(await RunAsync("/usr/bin/xattr", "-px", Tags, source), tags);
        Assert.DoesNotContain("deny", acl);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task CopyAsync_CopiesReadOnlyFoldersWithTheirContents()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder metadata.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("source");
        var nested = temp.Folder("source/nested");
        temp.File("source/nested/keep.txt", "payload");
        await MarkFolderAsync(nested, "inner", ReadOnly);
        await MarkFolderAsync(source, "outer", ReadOnly);
        var destination = Path.Combine(temp.Path, "destination");

        await new FileSystemService().CopyAsync(source, destination);

        await AssertFolderAsync(destination, "outer", ReadOnly);
        await AssertFolderAsync(Path.Combine(destination, "nested"), "inner", ReadOnly);
        Assert.Equal("payload", await File.ReadAllTextAsync(Path.Combine(destination, "nested", "keep.txt"), TestContext.Current.CancellationToken));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task FailedFolderCopyStaysPrivateAndCanBeDeleted()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder metadata.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("source");
        for (var index = 0; index < 5; index++)
        {
            var locked = temp.Folder($"source/locked{index}");
            temp.File($"source/locked{index}/keep.txt");
            File.SetUnixFileMode(locked, ReadOnly);
        }
        File.SetUnixFileMode(temp.File("source/unreadable.txt"), UnixFileMode.None);
        File.SetUnixFileMode(source, ReadOnly);
        var destination = Path.Combine(temp.Path, "destination");
        var service = new FileSystemService();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.CopyAsync(source, destination));

        Assert.All(Directory.EnumerateDirectories(destination, "*", SearchOption.AllDirectories).Prepend(destination),
            folder => Assert.Equal(OwnerOnly, File.GetUnixFileMode(folder)));
        await service.DeleteAsync(destination, permanently: true);
        Assert.False(Directory.Exists(destination));
        Assert.True(File.Exists(Path.Combine(source, "unreadable.txt")));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task CopyAsync_MergingIntoAnExistingFolderKeepsThatFoldersPermissions()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder metadata.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("source");
        temp.File("source/keep.txt", "payload");
        File.SetUnixFileMode(source, ReadOnly);
        var destination = temp.Folder("destination");
        File.SetUnixFileMode(destination, OwnerOnly);

        await new FileSystemService().CopyAsync(source, destination, overwrite: true);

        Assert.Equal(OwnerOnly, File.GetUnixFileMode(destination));
        Assert.True(File.Exists(Path.Combine(destination, "keep.txt")));
    }
}
