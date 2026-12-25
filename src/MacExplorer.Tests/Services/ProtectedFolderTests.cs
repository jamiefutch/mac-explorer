using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

[UnsupportedOSPlatform("windows")]
public class ProtectedFolderTests
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const string DenyDelete = "group:everyone deny delete";
    private static readonly DateTime OldDate = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private static string Run(string tool, params string[] arguments)
    {
        var start = new ProcessStartInfo(tool) { RedirectStandardOutput = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return output.Trim();
    }

    private static void Protect(string path, string kind)
    {
        Directory.SetLastWriteTimeUtc(path, OldDate);
        switch (kind)
        {
            case "read-only": Run("/bin/chmod", "555", path); break;
            case "owner-read-only": Run("/bin/chmod", "500", path); break;
            case "deny-delete": Run("/bin/chmod", "+a", DenyDelete, path); break;
            case "locked": Run("/usr/bin/chflags", "uchg", path); break;
        }
    }

    private static string ProtectedFolder(TemporaryDirectory temp, string name, string kind)
    {
        var folder = temp.Folder(name);
        var nested = temp.Folder(name + "/nested");
        temp.File(name + "/nested/keep.txt", "payload");
        Protect(nested, kind);
        Protect(folder, kind);
        return folder;
    }

    private static void AssertProtected(string path, string kind) => AssertFolders(path, kind, kind == "deny-delete");

    private static void AssertCopy(string path, string kind) => AssertFolders(path, kind, false);

    private static void AssertFolders(string path, string kind, bool denyDelete)
    {
        Assert.Equal("payload", File.ReadAllText(Path.Combine(path, "nested", "keep.txt")));
        foreach (var folder in new[] { path, Path.Combine(path, "nested") })
        {
            Assert.Equal(OldDate, Directory.GetLastWriteTimeUtc(folder));
            Assert.Equal(kind == "read-only" ? "555" : "755", Run("/usr/bin/stat", "-f", "%Lp", folder));
            Assert.Equal("-", Run("/usr/bin/stat", "-f", "%Sf", folder));
            Assert.Equal(denyDelete ? new[] { DenyDelete } : Array.Empty<string>(), Acl(folder));
        }
    }

    private static string[] Acl(string path) => Run("/bin/ls", "-lde", path).Split('\n').Skip(1)
        .Select(line => line[(line.IndexOf(':') + 2)..]).ToArray();

    private static async Task<(UndoRedoService Undo, string Copy)> CopyWithUndoAsync(IFileSystemService fileSystem, string source, string folder)
    {
        var result = await ReplaceAsync(fileSystem, source, folder);
        var undo = new UndoRedoService(fileSystem);
        await undo.RecordOperationsAsync(FileTransfer.UndoSteps(source, result, copy: true));
        return (undo, result.DestinationPath!);
    }

    private static Task<FileTransferResult> ReplaceAsync(IFileSystemService fileSystem, string source, string folder) =>
        FileTransfer.ExecuteAsync(fileSystem, source, folder, copy: true,
            new PasteConflictSession((_, _) => Task.FromResult<PasteConflictDecision?>(new(PasteConflictAction.Replace, false))),
            1, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("read-only")]
    [InlineData("deny-delete")]
    [InlineData("locked")]
    public async Task ReplacingWithAProtectedFolderWorksAndLeavesNoStage(string kind)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = ProtectedFolder(temp, "box", kind);
        var target = temp.Folder("target");
        temp.Folder("target/box");
        temp.File("target/box/old.txt", "old");

        var result = await ReplaceAsync(new TrashingFileSystem(temp.Folder("trash")), source, target);

        Assert.Equal("box", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(target))));
        AssertCopy(result.DestinationPath!, kind);
        Assert.Equal("old", File.ReadAllText(Path.Combine(result.ReplacedTrashPath!, "old.txt")));
    }

    [Theory]
    [InlineData("read-only")]
    [InlineData("deny-delete")]
    [InlineData("locked")]
    public async Task FailedReplaceWithAProtectedFolderLeavesNoStage(string kind)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = ProtectedFolder(temp, "box", kind);
        if (kind == "locked") Run("/usr/bin/chflags", "uchg", Path.Combine(source, "nested", "keep.txt"));
        var target = temp.Folder("target");
        temp.Folder("target/box");
        temp.File("target/box/old.txt", "old");
        var fileSystem = new TrashingFileSystem(temp.Path) { TrashError = new IOException("no trash") };

        await Assert.ThrowsAsync<IOException>(() => ReplaceAsync(fileSystem, source, target));

        Assert.Equal("box", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(target))));
        Assert.Equal("old", File.ReadAllText(Path.Combine(target, "box", "old.txt")));
        Assert.Equal("payload", File.ReadAllText(Path.Combine(source, "nested", "keep.txt")));
    }

    [Theory]
    [InlineData("read-only")]
    [InlineData("deny-delete")]
    [InlineData("locked")]
    public async Task UndoAndRedoOfAProtectedFolderCopyWorkAndKeepItsProtection(string kind)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = ProtectedFolder(temp, "box", kind);
        var trash = temp.Folder("trash");
        var fileSystem = new TrashingFileSystem(trash);
        var (undo, copy) = await CopyWithUndoAsync(fileSystem, source, temp.Folder("target"));

        for (var round = 0; round < 2; round++)
        {
            await undo.UndoAsync();
            Assert.False(Directory.Exists(copy));
            AssertCopy(Assert.Single(Directory.GetDirectories(trash)), kind);
            await undo.RedoAsync();
            Assert.Empty(Directory.GetDirectories(trash));
            AssertCopy(copy, kind);
        }
    }

    [Fact]
    public async Task UndoOfACopiedLinkLeavesTheProtectionOfItsTargetAlone()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var original = ProtectedFolder(temp, "box", "deny-delete");
        var link = Path.Combine(temp.Path, "link");
        Directory.CreateSymbolicLink(link, original);
        var (undo, copy) = await CopyWithUndoAsync(new TrashingFileSystem(temp.Folder("trash")), link, temp.Folder("target"));
        Assert.Equal(original, new DirectoryInfo(copy).LinkTarget);

        await undo.UndoAsync();

        Assert.Null(new DirectoryInfo(copy).LinkTarget);
        AssertProtected(original, "deny-delete");
    }

    [Fact]
    public async Task OrdinaryOperationsStillRespectADenyDeleteFolder()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var service = new FileSystemService();
        var folder = temp.Folder("box");
        Protect(folder, "deny-delete");
        var elsewhere = Path.Combine(temp.Folder("other"), "box");

        await Assert.ThrowsAnyAsync<Exception>(() => service.MoveAsync(folder, elsewhere));
        await Assert.ThrowsAnyAsync<Exception>(() => service.RenameAsync(folder, "renamed"));
        await Assert.ThrowsAnyAsync<Exception>(() => service.DeleteAsync(folder, permanently: true));

        Assert.Contains(DenyDelete, Run("/bin/ls", "-lde", folder));
    }

    [Theory]
    [InlineData("read-only")]
    [InlineData("deny-delete")]
    public async Task FatalMetadataErrorLeavesACopyThatCanBeDeleted(string kind)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = ProtectedFolder(temp, "box", kind);
        var copy = Path.Combine(temp.Path, "copy");
        var done = new List<string>();
        var service = new FileSystemService(Directory.Move, copyFolderAttributes: (from, to) =>
        {
            if (to == copy) return 5;
            done.Add(to);
            return FolderMetadata.CopyAttributes(from, to);
        });

        await Assert.ThrowsAsync<IOException>(() => service.CopyAsync(source, copy));

        Assert.Equal(Path.Combine(copy, "nested"), Assert.Single(done));
        Assert.All(new[] { copy, Path.Combine(copy, "nested") }, folder => Assert.Equal(OwnerOnly, File.GetUnixFileMode(folder)));
        await service.DeleteAsync(copy, permanently: true);
        Assert.False(Directory.Exists(copy));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASourceSubfolderRemovedDuringTheCopyDoesNotFailIt(bool move)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("box");
        var gone = temp.Folder("box/gone");
        temp.File("box/gone/keep.txt", "payload");
        File.SetUnixFileMode(source, OwnerOnly | UnixFileMode.GroupRead);
        var copy = Path.Combine(temp.Path, "copy");
        var service = new FileSystemService((_, _) => throw new IOException("cross-device", 18), copyFolderAttributes: (from, to) =>
        {
            if (Directory.Exists(gone)) Directory.Delete(gone, true);
            return FolderMetadata.CopyAttributes(from, to);
        });

        if (move) await service.MoveAsync(source, copy);
        else await service.CopyAsync(source, copy);

        Assert.Equal("payload", File.ReadAllText(Path.Combine(copy, "gone", "keep.txt")));
        Assert.Equal(OwnerOnly | UnixFileMode.GroupRead, File.GetUnixFileMode(copy));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(Path.Combine(copy, "gone")));
        Assert.Equal(!move, Directory.Exists(source));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task AFinishedSubfolderMovedOutOfTheCopyDoesNotFailIt(bool move, bool merge)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("box");
        foreach (var name in new[] { "a", "b" })
        {
            temp.Folder($"box/{name}/in");
            temp.File($"box/{name}/in/keep.txt", "payload");
            Directory.SetLastWriteTimeUtc(Path.Combine(source, name, "in"), OldDate);
            Directory.SetLastWriteTimeUtc(Path.Combine(source, name), OldDate);
        }
        var copy = Path.Combine(temp.Path, "copy");
        if (merge) temp.Folder("copy");
        var away = Path.Combine(temp.Path, "away");
        string? movedFrom = null;
        var service = new FileSystemService((_, _) => throw new IOException("cross-device", 18), copyFolderAttributes: (from, to) =>
        {
            var other = Path.Combine(copy, Path.GetFileName(Path.GetDirectoryName(to)) == "a" ? "b" : "a");
            if (movedFrom is null && Path.GetFileName(to) == "in" && Directory.Exists(other)) Directory.Move(movedFrom = other, away);
            return FolderMetadata.CopyAttributes(from, to);
        });

        if (move) await service.MoveAsync(source, copy);
        else await service.CopyAsync(source, copy, overwrite: merge);

        Assert.NotNull(movedFrom);
        Assert.False(Directory.Exists(movedFrom));
        foreach (var folder in new[] { away, Assert.Single(Directory.GetDirectories(copy)) })
        {
            Assert.Equal("payload", File.ReadAllText(Path.Combine(folder, "in", "keep.txt")));
            Assert.Equal(OldDate, Directory.GetLastWriteTimeUtc(folder));
            Assert.Equal(OldDate, Directory.GetLastWriteTimeUtc(Path.Combine(folder, "in")));
        }
        Assert.Equal(!move, Directory.Exists(source));
    }

    [Fact]
    public async Task ASubfolderOfTheCopyMovedAwayAsItFinishesDoesNotFailIt()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("box");
        temp.Folder("box/inner");
        temp.File("box/inner/keep.txt", "payload");
        var copy = Path.Combine(temp.Path, "copy");
        var away = Path.Combine(temp.Path, "away");
        var service = new FileSystemService(Directory.Move, copyFolderAttributes: (from, to) =>
        {
            if (to != copy) Directory.Move(to, away);
            return to == copy ? FolderMetadata.CopyAttributes(from, to) : 0;
        });

        await service.CopyAsync(source, copy);

        Assert.Empty(Directory.GetFileSystemEntries(copy));
        Assert.Equal("payload", File.ReadAllText(Path.Combine(away, "keep.txt")));
    }

    [Fact]
    public async Task ASubfolderMovedAwayBeforeItFinishesLeavesNoEmptyFolder()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("box");
        temp.Folder("box/inner/last");
        var copy = Path.Combine(temp.Path, "copy");
        var away = Path.Combine(temp.Path, "away");
        var service = new FileSystemService(Directory.Move, copyFolderAttributes: (from, to) =>
        {
            if (Path.GetFileName(to) != "last") return FolderMetadata.CopyAttributes(from, to);
            Directory.Move(Path.Combine(copy, "inner"), away);
            return 0;
        });

        await service.CopyAsync(source, copy);

        Assert.Empty(Directory.GetFileSystemEntries(copy));
        Assert.True(Directory.Exists(Path.Combine(away, "last")));
    }

    [Fact]
    public async Task ACrossDriveMoveKeepsTheSourceWhenTheWholeCopyDisappears()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("box");
        temp.File("box/keep.txt", "payload");
        var copy = Path.Combine(temp.Path, "copy");
        var service = new FileSystemService((_, _) => throw new IOException("cross-device", 18), copyFolderAttributes: (_, to) =>
        {
            Directory.Delete(to, true);
            return 0;
        });

        await Assert.ThrowsAnyAsync<IOException>(() => service.MoveAsync(source, copy));

        Assert.Equal("payload", File.ReadAllText(Path.Combine(source, "keep.txt")));
    }

    [Fact]
    public async Task FilesAreCopiedBeforeSubfoldersGetTheirAttributes()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("box");
        var names = Enumerable.Range(0, 20).Select(index => $"sub{index}").ToArray();
        foreach (var name in names)
        {
            temp.Folder($"box/{name}");
            temp.File($"box/._{name}", "payload");
        }
        var copy = Path.Combine(temp.Path, "copy");
        var checkedFolders = 0;
        var service = new FileSystemService(Directory.Move, copyFolderAttributes: (from, to) =>
        {
            if (to != copy)
            {
                Assert.All(names, name => Assert.True(File.Exists(Path.Combine(copy, "._" + name))));
                checkedFolders++;
            }
            return FolderMetadata.CopyAttributes(from, to);
        });

        await service.CopyAsync(source, copy);

        Assert.Equal(names.Length, checkedFolders);
    }

    [Fact]
    public async Task AFailureAfterAReadOnlySubfolderFinishedLeavesACopyThatCanBeDeleted()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("box");
        foreach (var name in new[] { "a", "b" })
        {
            temp.Folder($"box/{name}");
            temp.File($"box/{name}/keep.txt", "payload");
            Protect(Path.Combine(source, name), "read-only");
        }
        var copy = Path.Combine(temp.Path, "copy");
        var service = new FileSystemService(Directory.Move, copyFolderAttributes: (from, to) =>
        {
            var other = Path.Combine(copy, Path.GetFileName(to) == "a" ? "b" : "a");
            Assert.False(Directory.Exists(other));
            File.WriteAllText(other, "in the way");
            return FolderMetadata.CopyAttributes(from, to);
        });

        await Assert.ThrowsAsync<IOException>(() => service.CopyAsync(source, copy));

        Assert.Equal(OwnerOnly, File.GetUnixFileMode(copy));
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(Assert.Single(Directory.GetDirectories(copy))));
        await service.DeleteAsync(copy, permanently: true);
        Assert.False(Directory.Exists(copy));
    }

    [Theory]
    [InlineData(false, 2019)]
    [InlineData(false, 2021)]
    [InlineData(true, 2019)]
    [InlineData(true, 2021)]
    public async Task CopiedFoldersKeepTheirCreationDate(bool move, int year)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("box");
        var created = new DateTime(year, 6, 7, 8, 9, 10, DateTimeKind.Utc);
        foreach (var folder in new[] { temp.Folder("box/nested"), source })
        {
            Directory.SetLastWriteTimeUtc(folder, OldDate);
            Directory.SetCreationTimeUtc(folder, created);
        }
        var copy = Path.Combine(temp.Path, "copy");
        var service = new FileSystemService((_, _) => throw new IOException("cross-device", 18));

        if (move) await service.MoveAsync(source, copy);
        else await service.CopyAsync(source, copy);

        foreach (var folder in new[] { copy, Path.Combine(copy, "nested") })
        {
            Assert.Equal(created, Directory.GetCreationTimeUtc(folder));
            Assert.Equal(OldDate, Directory.GetLastWriteTimeUtc(folder));
        }
    }

    [Theory]
    [InlineData("4755", "755")]
    [InlineData("2755", "755")]
    [InlineData("1755", "1755")]
    public async Task CopiedFoldersDropTheSetIdBitsOnly(string mode, string expected)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("box");
        Run("/bin/chmod", mode, source);
        Assert.Equal(mode, Run("/usr/bin/stat", "-f", "%Mp%Lp", source));
        var copy = Path.Combine(temp.Path, "copy");

        await new FileSystemService().CopyAsync(source, copy);

        Assert.Equal(expected, Run("/usr/bin/stat", "-f", "%Mp%Lp", copy).TrimStart('0'));
    }

    [Fact]
    public async Task ReplacingAnOrdinaryFolderWithAReadOnlyOneCanBeUndoneAndRedone()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = ProtectedFolder(temp, "box", "read-only");
        var target = temp.Folder("target");
        temp.Folder("target/box");
        temp.File("target/box/old.txt", "old");
        var (undo, copy) = await CopyWithUndoAsync(new TrashingFileSystem(temp.Folder("trash")), source, target);

        for (var round = 0; round < 2; round++)
        {
            AssertCopy(copy, "read-only");
            await undo.UndoAsync();
            Assert.Equal("old", File.ReadAllText(Path.Combine(copy, "old.txt")));
            await undo.RedoAsync();
        }
        AssertCopy(copy, "read-only");
    }

    [Fact]
    public async Task ARedoThatCopiesAReadOnlyFolderAgainCanBeUndone()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = ProtectedFolder(temp, "box", "read-only");
        var trash = temp.Folder("trash");
        var (undo, copy) = await CopyWithUndoAsync(new TrashingFileSystem(trash), source, temp.Folder("target"));
        await undo.UndoAsync();
        var trashed = Assert.Single(Directory.GetDirectories(trash));
        FolderProtection.MakeTreeRemovable(trashed);
        Directory.Delete(trashed, true);

        await undo.RedoAsync();
        AssertCopy(copy, "read-only");
        await undo.UndoAsync();

        Assert.False(Directory.Exists(copy));
        AssertCopy(Assert.Single(Directory.GetDirectories(trash)), "read-only");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(28)]
    [InlineData(30)]
    [InlineData(70)]
    public async Task FatalMetadataErrorDuringACrossDriveMoveKeepsTheSource(int error)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("box");
        temp.File("box/keep.txt", "payload");
        var service = new FileSystemService((_, _) => throw new IOException("cross-device", 18),
            copyFolderAttributes: (_, _) => error);

        var thrown = await Assert.ThrowsAsync<IOException>(() => service.MoveAsync(source, Path.Combine(temp.Path, "moved")));

        Assert.Equal(error, thrown.HResult);
        Assert.Equal("payload", File.ReadAllText(Path.Combine(source, "keep.txt")));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(22)]
    [InlineData(45)]
    [InlineData(102)]
    public async Task CrossDriveMoveSucceedsWhenTheTargetDoesNotSupportMetadata(int error)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("box");
        temp.File("box/keep.txt", "payload");
        var moved = Path.Combine(temp.Path, "moved");
        var service = new FileSystemService((_, _) => throw new IOException("cross-device", 18),
            copyFolderAttributes: (_, _) => error);

        await service.MoveAsync(source, moved);

        Assert.False(Directory.Exists(source));
        Assert.Equal("payload", File.ReadAllText(Path.Combine(moved, "keep.txt")));
    }

    [Theory]
    [InlineData("deny-delete")]
    [InlineData("locked")]
    public async Task ReplacingAnEarlierCopyOfAProtectedFolderWorksAndCanBeUndone(string kind)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = ProtectedFolder(temp, "box", kind);
        var target = temp.Folder("target");
        var trash = temp.Folder("trash");
        var fileSystem = new TrashingFileSystem(trash);
        var first = await ReplaceAsync(fileSystem, source, target);
        var marker = Path.Combine("nested", "keep.txt");
        File.SetLastWriteTimeUtc(Path.Combine(first.DestinationPath!, marker), OldDate);

        var (undo, copy) = await CopyWithUndoAsync(fileSystem, source, target);

        for (var round = 0; round < 2; round++)
        {
            Assert.Equal(copy, Assert.Single(Directory.GetFileSystemEntries(target)));
            AssertCopy(copy, kind);
            Assert.NotEqual(OldDate, File.GetLastWriteTimeUtc(Path.Combine(copy, marker)));
            AssertCopy(Assert.Single(Directory.GetDirectories(trash)), kind);

            await undo.UndoAsync();
            Assert.Equal(copy, Assert.Single(Directory.GetFileSystemEntries(target)));
            AssertCopy(copy, kind);
            Assert.Equal(OldDate, File.GetLastWriteTimeUtc(Path.Combine(copy, marker)));
            await undo.RedoAsync();
        }
    }

    [Fact]
    public async Task ReplacingAnEarlierCopyOfAReadOnlyFolderIsRefusedUntilItIsUnlocked()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = ProtectedFolder(temp, "box", "read-only");
        var target = temp.Folder("target");
        var trash = temp.Folder("trash");
        var fileSystem = new TrashingFileSystem(trash);
        var copy = (await ReplaceAsync(fileSystem, source, target)).DestinationPath!;

        await Assert.ThrowsAnyAsync<Exception>(() => ReplaceAsync(fileSystem, source, target));

        Assert.Equal(copy, Assert.Single(Directory.GetFileSystemEntries(target)));
        Assert.Empty(Directory.GetFileSystemEntries(trash));
        AssertCopy(copy, "read-only");

        Run("/bin/chmod", "755", copy);
        await ReplaceAsync(fileSystem, source, target);
        Assert.Equal(copy, Assert.Single(Directory.GetFileSystemEntries(target)));
        AssertCopy(copy, "read-only");
    }

    [Fact]
    public async Task ACopyOfADenyDeleteFolderIsAnOrdinaryFolder()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var trash = temp.Folder("trash");
        IFileSystemService fileSystem = new TrashingFileSystem(trash);
        var source = ProtectedFolder(temp, "box", "deny-delete");
        var target = temp.Folder("target");
        var (copy, renamed) = (Path.Combine(target, "copy"), Path.Combine(target, "renamed"));

        await fileSystem.CopyAsync(source, copy);
        AssertCopy(copy, "deny-delete");
        await fileSystem.RenameAsync(copy, "renamed");
        AssertCopy(renamed, "deny-delete");
        await fileSystem.MoveToTrashAsync(renamed);
        AssertCopy(Assert.Single(Directory.GetDirectories(trash)), "deny-delete");
        await fileSystem.CopyAsync(source, copy);
        await fileSystem.DeleteAsync(copy, permanently: true);

        Assert.Empty(Directory.GetFileSystemEntries(target));
        AssertProtected(source, "deny-delete");
    }

    [Theory]
    [InlineData("read-only", "deny-delete")]
    [InlineData("deny-delete", "read-only")]
    [InlineData("none", "deny-delete")]
    [InlineData("none", "read-only")]
    [InlineData("read-only", "read-only")]
    [InlineData("deny-delete", "deny-delete")]
    public async Task ReplacingAProtectedFolderTheAppDidNotMakeIsRefused(string sourceKind, string targetKind)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = ProtectedFolder(temp, "box", sourceKind);
        var target = temp.Folder("target");
        var existing = ProtectedFolder(temp, "target/box", targetKind);
        var trash = temp.Folder("trash");

        await Assert.ThrowsAnyAsync<Exception>(() => ReplaceAsync(new TrashingFileSystem(trash), source, target));

        Assert.Equal(existing, Assert.Single(Directory.GetFileSystemEntries(target)));
        Assert.Empty(Directory.GetFileSystemEntries(trash));
        AssertProtected(existing, targetKind);
    }

    [Theory]
    [InlineData("locked")]
    [InlineData("deny-delete")]
    public async Task FailedReplaceBringsAnEarlierCopyBack(string kind)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = ProtectedFolder(temp, "box", kind);
        var target = temp.Folder("target");
        var trash = temp.Folder("trash");
        var fileSystem = new TrashingFileSystem(trash);
        var first = await ReplaceAsync(fileSystem, source, target);
        fileSystem.FailStagedMove = true;

        await Assert.ThrowsAsync<IOException>(() => ReplaceAsync(fileSystem, source, target));

        Assert.Equal(first.DestinationPath, Assert.Single(Directory.GetFileSystemEntries(target)));
        Assert.Empty(Directory.GetFileSystemEntries(trash));
        AssertCopy(first.DestinationPath!, kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CopiedFoldersHaveOnlyTheEntriesTheirTargetPassesDown(bool move)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        const string Inherit = ",file_inherit,directory_inherit";
        Run("/bin/chmod", "+a", "group:staff allow list,search,add_file" + Inherit, temp.Folder("from"));
        Run("/bin/chmod", "+a", "group:admin allow list" + Inherit, temp.Folder("to"));
        var source = temp.Folder("from/box");
        temp.Folder("from/box/deep");
        Run("/bin/chmod", "+a", "group:everyone deny chown", source);
        Assert.Equal(2, Acl(source).Length);
        var copy = Path.Combine(temp.Path, "to", "box");
        var service = new FileSystemService((_, _) => throw new IOException("cross-device", 18));

        if (move) await service.MoveAsync(source, copy);
        else await service.CopyAsync(source, copy);

        Assert.Equal(!move, Directory.Exists(source));
        var expected = new[] { "group:admin inherited allow list" + Inherit };
        Assert.Equal(expected, Acl(copy));
        Assert.Equal(expected, Acl(Path.Combine(copy, "deep")));
    }

    [Theory]
    [InlineData("everyone deny writeattr", "", true)]
    [InlineData("everyone deny add_file,delete,add_subdirectory,delete_child,writeattr,writeextattr,chown", "", true)]
    [InlineData("", "group:staff deny writeattr,writeextattr,directory_inherit", false)]
    public async Task EntriesThatDenyAttributeChangesDoNotFailTheCopy(string sourceEntry, string targetEntry, bool keepsDate)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("box");
        Run("/usr/bin/xattr", "-w", "user.test", "1", source);
        Run("/bin/chmod", "750", source);
        Directory.SetLastWriteTimeUtc(source, OldDate);
        var target = temp.Folder("target");
        if (sourceEntry.Length > 0) Run("/bin/chmod", "+a", sourceEntry, source);
        if (targetEntry.Length > 0) Run("/bin/chmod", "+a", targetEntry, target);
        var copy = Path.Combine(target, "copy");

        await new FileSystemService().CopyAsync(source, copy);

        Assert.Equal(keepsDate, OldDate == Directory.GetLastWriteTimeUtc(copy));
        Assert.Equal("750", Run("/usr/bin/stat", "-f", "%Lp", copy));
        Assert.Equal("1", Run("/usr/bin/xattr", "-p", "user.test", copy));
    }

    [Fact]
    public async Task CopiesOfLockedFoldersGainNoEntries()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("box");
        for (var index = 0; index < 60; index++) Protect(temp.Folder($"box/{index}"), "locked");
        var target = temp.Folder("target");
        Run("/bin/chmod", "+a", "group:staff allow list,file_inherit,directory_inherit", target);
        var copy = Path.Combine(target, "copy");

        await new FileSystemService().CopyAsync(source, copy);

        var listing = Run("/bin/ls", "-le", copy);
        Assert.Equal(60, listing.Split('\n').Count(line => line.Contains("group:staff inherited allow list")));
        Assert.DoesNotContain("user:", listing);
    }

    [Theory]
    [InlineData("none", "deny-delete")]
    [InlineData("none", "read-only")]
    [InlineData("read-only", "deny-delete")]
    [InlineData("deny-delete", "read-only")]
    [InlineData("read-only", "owner-read-only")]
    public async Task UndoRespectsProtectionTheUserAddedToTheCopy(string kind, string added)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var trash = temp.Folder("trash");
        var (undo, copy) = await CopyWithUndoAsync(new TrashingFileSystem(trash), ProtectedFolder(temp, "box", kind), temp.Folder("target"));
        Protect(copy, added);
        var before = Run("/bin/ls", "-lde", copy);

        await Assert.ThrowsAnyAsync<Exception>(undo.UndoAsync);

        Assert.Empty(Directory.GetFileSystemEntries(trash));
        Assert.Equal(before, Run("/bin/ls", "-lde", copy));
        Assert.True(undo.CanUndo);
    }

    [Theory]
    [InlineData("read-only")]
    [InlineData("deny-delete")]
    public async Task UndoLeavesAnotherFolderAtTheOldPathAlone(string kind)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var trash = temp.Folder("trash");
        var target = temp.Folder("target");
        var (undo, copy) = await CopyWithUndoAsync(new TrashingFileSystem(trash), ProtectedFolder(temp, "box", kind), target);
        Run("/bin/chmod", "755", copy);
        Directory.Move(copy, Path.Combine(target, "renamed"));
        ProtectedFolder(temp, "target/box", kind);

        await Assert.ThrowsAnyAsync<Exception>(undo.UndoAsync);

        Assert.Empty(Directory.GetFileSystemEntries(trash));
        AssertProtected(copy, kind);
    }

    [Theory]
    [InlineData("read-only", "555")]
    [InlineData("deny-delete", "755")]
    public async Task UndoStillWorksAfterOrdinaryEditsInsideAProtectedCopy(string kind, string mode)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var trash = temp.Folder("trash");
        var (undo, copy) = await CopyWithUndoAsync(new TrashingFileSystem(trash), ProtectedFolder(temp, "box", kind), temp.Folder("target"));
        Run("/bin/chmod", "755", Path.Combine(copy, "nested"));
        File.WriteAllText(Path.Combine(copy, "nested", "new.txt"), "new");
        File.WriteAllText(Path.Combine(copy, "nested", "keep.txt"), "edited");

        await undo.UndoAsync();

        Assert.False(Directory.Exists(copy));
        var trashed = Assert.Single(Directory.GetDirectories(trash));
        Assert.Equal("edited", File.ReadAllText(Path.Combine(trashed, "nested", "keep.txt")));
        await undo.RedoAsync();
        Assert.Equal("new", File.ReadAllText(Path.Combine(copy, "nested", "new.txt")));
        Assert.Equal(mode, Run("/usr/bin/stat", "-f", "%Lp", copy));
    }
}
