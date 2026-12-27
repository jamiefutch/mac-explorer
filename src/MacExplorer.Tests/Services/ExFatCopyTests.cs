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

public sealed class ExFatVolumes : IDisposable
{
    private readonly TemporaryDirectory? _temp;
    private readonly List<string> _mounted = [];
    public string First { get; } = string.Empty;
    public string Second { get; } = string.Empty;

    public ExFatVolumes()
    {
        if (!OperatingSystem.IsMacOS()) return;
        _temp = new TemporaryDirectory();
        First = Mount("first");
        Second = Mount("second");
    }

    private string Mount(string name)
    {
        var image = Path.Combine(_temp!.Path, name + ".dmg");
        var mount = _temp.Folder(name);
        ExFatCopyTests.Run("/usr/bin/hdiutil", "create", "-quiet", "-size", "40m", "-fs", "ExFAT", "-volname", "MEXPTEST", image);
        ExFatCopyTests.Run("/usr/bin/hdiutil", "attach", "-quiet", "-nobrowse", "-mountpoint", mount, image);
        _mounted.Add(mount);
        return mount;
    }

    public void Dispose()
    {
        foreach (var mount in _mounted) Detach(mount);
        _temp?.Dispose();
    }

    private static void Detach(string mount)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                ExFatCopyTests.Run("/usr/bin/hdiutil", "detach", "-quiet", "-force", mount);
                return;
            }
            catch (Xunit.Sdk.XunitException) when (attempt < 10) { System.Threading.Thread.Sleep(1000); }
        }
    }
}

public class ExFatCopyTests(ExFatVolumes volumes) : IClassFixture<ExFatVolumes>
{
    private const string Attribute = "com.example.test";

    internal static string Run(string executable, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{Path.GetFileName(executable)} failed: {error}");
        return output.Trim();
    }

    private static string Create(string parent)
    {
        var folder = Path.Combine(parent, "folder");
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        foreach (var name in new[] { "a.txt", "b.txt", "c.txt", "sub/d.txt" })
        {
            var path = Path.Combine(folder, name);
            File.WriteAllText(path, name);
            Run("/usr/bin/xattr", "-w", Attribute, "tag " + name, path);
        }
        Run("/usr/bin/xattr", "-w", Attribute, "tag sub", Path.Combine(folder, "sub"));
        File.WriteAllText(Path.Combine(folder, "._orphan.txt"), "orphan");
        return folder;
    }

    private static void AssertComplete(string folder)
    {
        foreach (var name in new[] { "a.txt", "b.txt", "c.txt", "sub/d.txt" })
        {
            Assert.Equal(name, File.ReadAllText(Path.Combine(folder, name)));
            Assert.Equal("tag " + name, Run("/usr/bin/xattr", "-p", Attribute, Path.Combine(folder, name)));
        }
        Assert.Equal("tag sub", Run("/usr/bin/xattr", "-p", Attribute, Path.Combine(folder, "sub")));
        Assert.Equal("orphan", File.ReadAllText(Path.Combine(folder, "._orphan.txt")));
    }

    private string Work(bool second = false)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Needs macOS disk images.");
        var path = Path.Combine(second ? volumes.Second : volumes.First, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALargeFileMovesToAnotherDriveCompletelyOrNotAtAll(bool inFolder)
    {
        var work = Work();
        var source = inFolder ? Directory.CreateDirectory(Path.Combine(work, "box")).FullName : Path.Combine(work, "large.bin");
        var file = inFolder ? Path.Combine(source, "large.bin") : source;
        var content = new byte[6 * 1024 * 1024 + 7];
        new Random(1).NextBytes(content);
        File.WriteAllBytes(file, content);
        Run("/usr/bin/xattr", "-w", Attribute, "tag", file);
        if (inFolder) File.WriteAllText(Path.Combine(source, "small.txt"), "small");
        var folder = Work(true);
        var target = Path.Combine(folder, Path.GetFileName(source));
        using var cancellation = new CancellationTokenSource();
        var service = new FileSystemService();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.MoveAsync(source, target, new TransferTests.Reports(value => { if (value.Bytes >= 1024 * 1024) cancellation.Cancel(); }), cancellation.Token));

        Assert.Equal(content, File.ReadAllBytes(file));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));

        long bytes = 0;
        await service.MoveAsync(source, target, new TransferTests.Reports(value => bytes += value.Bytes));

        var moved = inFolder ? Path.Combine(target, "large.bin") : target;
        Assert.Equal(content, File.ReadAllBytes(moved));
        Assert.Equal("tag", Run("/usr/bin/xattr", "-p", Attribute, moved));
        Assert.Equal(content.Length + (inFolder ? 5 : 0), bytes);
        Assert.False(Path.Exists(source));
        Assert.DoesNotContain(Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories), path => path.Contains(".macexplorer-"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TaggedFilesAreCopiedBetweenExFatFolders(bool otherDrive)
    {
        var source = Create(Work());
        Assert.True(File.Exists(Path.Combine(source, "._a.txt")));
        var copy = Path.Combine(Work(otherDrive), "copy");

        await new FileSystemService().CopyAsync(source, copy);

        AssertComplete(copy);
        AssertComplete(source);
        Assert.Equal(Directory.GetFileSystemEntries(source, "*", SearchOption.AllDirectories).Length,
            Directory.GetFileSystemEntries(copy, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task TaggedFilesSurviveExFatToInternalDiskAndBack()
    {
        var source = Create(Work());
        using var temp = new TemporaryDirectory();
        var inside = Path.Combine(temp.Path, "copy");
        var service = new FileSystemService();

        await service.CopyAsync(source, inside);
        AssertComplete(inside);
        Assert.Equal("._orphan.txt", Assert.Single(Directory.GetFiles(inside, "._*", SearchOption.AllDirectories).Select(Path.GetFileName)));

        var back = Path.Combine(Work(true), "back");
        await service.CopyAsync(inside, back);
        AssertComplete(back);
    }

    [Fact]
    public async Task MovingToAnotherDriveKeepsTheTags()
    {
        var source = Create(Work());
        var moved = Path.Combine(Work(true), "moved");

        await new FileSystemService().MoveAsync(source, moved);

        AssertComplete(moved);
        Assert.False(Directory.Exists(source));
    }

    [Fact]
    public async Task AFileWithSuchANameOnTheInternalDiskIsStillCopied()
    {
        using var temp = new TemporaryDirectory();
        var folder = temp.Folder("folder");
        byte[] companion = [0x00, 0x05, 0x16, 0x07, 1, 2, 3];
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "notes");
        File.WriteAllBytes(Path.Combine(folder, "._notes.txt"), companion);
        var copy = Path.Combine(temp.Path, "copy");

        await new FileSystemService().CopyAsync(folder, copy);

        Assert.Equal("notes", File.ReadAllText(Path.Combine(copy, "notes.txt")));
        Assert.Equal(companion, File.ReadAllBytes(Path.Combine(copy, "._notes.txt")));
    }

    [Fact]
    public async Task AnUnusableCompanionStopsAMoveAndKeepsTheOriginal()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Work(), "folder")).FullName;
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "notes");
        File.WriteAllText(Path.Combine(folder, "._notes.txt"), "written by hand");

        await Assert.ThrowsAnyAsync<IOException>(() => new FileSystemService().MoveAsync(folder, Path.Combine(Work(true), "moved")));

        Assert.Equal("notes", File.ReadAllText(Path.Combine(folder, "notes.txt")));
        Assert.Equal("written by hand", File.ReadAllText(Path.Combine(folder, "._notes.txt")));
    }

    [Fact]
    public async Task AnUnexpectedErrorNumberStillMovesToAnotherDrive()
    {
        var source = Create(Work());
        var moved = Path.Combine(Work(true), "moved");

        await new FileSystemService((_, _) => throw new IOException("Unknown error: 203", 203)).MoveAsync(source, moved);

        AssertComplete(moved);
        Assert.False(Directory.Exists(source));
    }

    [Fact]
    public async Task AnUnexpectedErrorNumberOnTheSameDriveIsReported()
    {
        var source = Create(Work());
        var moved = Path.Combine(Work(), "moved");

        await Assert.ThrowsAsync<IOException>(() => new FileSystemService((_, _) => throw new IOException("Unknown error: 203", 203)).MoveAsync(source, moved));

        AssertComplete(source);
        Assert.False(Directory.Exists(moved));
    }

    [Fact]
    public async Task AnExistingFolderOnAnotherDriveIsNotMergedInto()
    {
        var source = Create(Work());
        var target = Directory.CreateDirectory(Path.Combine(Work(true), "moved")).FullName;
        File.WriteAllText(Path.Combine(target, "a.txt"), "existing");

        await Assert.ThrowsAnyAsync<IOException>(() => new FileSystemService().MoveAsync(source, target));

        AssertComplete(source);
        Assert.Equal("existing", File.ReadAllText(Path.Combine(target, "a.txt")));
        Assert.Single(Directory.GetFiles(target), path => !Path.GetFileName(path).StartsWith("._", StringComparison.Ordinal));
    }
}
