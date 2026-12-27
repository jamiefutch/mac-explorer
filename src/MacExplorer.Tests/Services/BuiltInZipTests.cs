using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Services;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Services;

public sealed class BuiltInZipTests : IDisposable
{
    private readonly TemporaryDirectory _temp = new();
    private readonly Mock<IArchiveProcessRunner> _runner = new(MockBehavior.Strict);
    private readonly ArchiveService _service;
    private readonly string _archive;
    private readonly string _output;

    public BuiltInZipTests()
    {
        _service = new ArchiveService(_runner.Object, () => null);
        _archive = Path.Combine(_temp.Path, "test.zip");
        _output = _temp.Folder("out");
    }

    public void Dispose() => _temp.Dispose();

    private Task<ArchiveExtraction> ExtractAsync(PasteConflictAction action = PasteConflictAction.Skip, params string[] selected) =>
        _service.ExtractAsync(_archive, selected.Length == 0 ? null : selected, _output, (_, _) => Task.FromResult(action));

    private void Write(params (string Name, string Content, int Mode)[] entries)
    {
        using var zip = ZipFile.Open(_archive, ZipArchiveMode.Create);
        foreach (var (name, content, mode) in entries)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
            entry.ExternalAttributes = mode << 16;
            using var stream = entry.Open();
            stream.Write(Encoding.UTF8.GetBytes(content));
        }
    }

    private static void Run(string tool, params string[] arguments)
    {
        using var process = Process.Start(tool, arguments);
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private string Tool()
    {
        var tool = _temp.Folder("Café 日本");
        Directory.CreateDirectory(Path.Combine(tool, "empty"));
        var script = Path.Combine(tool, "rün.sh");
        File.WriteAllText(script, "#!/bin/sh\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead);
        File.SetLastWriteTime(script, new DateTime(2020, 5, 6, 7, 8, 10));
        File.CreateSymbolicLink(Path.Combine(tool, "link"), "rün.sh");
        return tool;
    }

    private static void AssertTool(string folder, bool checkDate = true)
    {
        var script = Path.Combine(folder, "rün.sh");
        Assert.Equal("#!/bin/sh\n", File.ReadAllText(script));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead, File.GetUnixFileMode(script));
        if (checkDate) Assert.Equal(new DateTime(2020, 5, 6, 7, 8, 10), File.GetLastWriteTime(script));
        Assert.Equal("rün.sh", new FileInfo(Path.Combine(folder, "link")).LinkTarget);
        Assert.True(Directory.Exists(Path.Combine(folder, "empty")));
    }

    [Fact]
    public async Task NamesPermissionsDatesAndLinksSurvive()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Needs Unix permissions.");
        await _service.CreateAsync(_archive, [Tool()], ArchiveFormat.Zip);
        var listed = (await _service.ListAsync(_archive)).Entries;
        Assert.Contains(listed, entry => entry is { Path: "Café 日本/rün.sh", IsDirectory: false, IsEncrypted: false, Size: 10 });
        Assert.Contains(listed, entry => entry is { Path: "Café 日本/empty", IsDirectory: true });
        Assert.Equal(2, (await ExtractAsync()).Extracted);
        AssertTool(Path.Combine(_output, "Café 日本"));
    }

    [Fact]
    public async Task ArchivesCanBeExchangedWithMacOS()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Needs ditto.");
        var tool = Tool();
        await _service.CreateAsync(_archive, [tool], ArchiveFormat.Zip);
        Run("/usr/bin/ditto", "-x", "-k", _archive, _output);
        AssertTool(Path.Combine(_output, "Café 日本"), checkDate: false);

        File.Delete(_archive);
        Directory.Delete(_output, true);
        Run("/usr/bin/ditto", "-c", "-k", "--norsrc", "--keepParent", tool, _archive);
        await ExtractAsync();
        AssertTool(Path.Combine(_output, "Café 日本"));
    }

    [Fact]
    public async Task FilesCanBeAddedReplacedAndDeleted()
    {
        var (a, b) = (_temp.File("a.txt", "old"), _temp.File("b.txt", "b"));
        var folder = _temp.Folder("folder");
        File.WriteAllText(Path.Combine(folder, "inside.txt"), "inside");
        await _service.CreateAsync(_archive, [a, folder], ArchiveFormat.Zip);
        File.WriteAllText(a, "new");
        await _service.AddAsync(_archive, [a, b]);
        await _service.DeleteAsync(_archive, ["folder"]);
        Assert.Equal(["a.txt", "b.txt"], (await _service.ListAsync(_archive)).Entries.Select(entry => entry.Path).Order());
        await ExtractAsync();
        Assert.Equal("new", File.ReadAllText(Path.Combine(_output, "a.txt")));
    }

    [Theory]
    [InlineData(PasteConflictAction.Replace, 2, 0, "new")]
    [InlineData(PasteConflictAction.Skip, 1, 1, "old")]
    [InlineData(PasteConflictAction.KeepBoth, 2, 0, "old")]
    public async Task ExistingFilesFollowTheAnswer(PasteConflictAction action, int extracted, int skipped, string content)
    {
        Write(("a.txt", "new", 0), ("dir/b.txt", "b", 0));
        File.WriteAllText(Path.Combine(_output, "a.txt"), "old");
        Assert.Equal(new ArchiveExtraction(extracted, skipped), await ExtractAsync(action));
        Assert.Equal(content, File.ReadAllText(Path.Combine(_output, "a.txt")));
        Assert.Equal(action == PasteConflictAction.KeepBoth, File.Exists(Path.Combine(_output, "a 1.txt")));
        await Assert.ThrowsAsync<OperationCanceledException>(() => ExtractAsync(PasteConflictAction.Cancel));
    }

    [Fact]
    public async Task OnlyTheSelectedEntriesAreExtracted()
    {
        Write(("dir/a.txt", "a", 0), ("dir2/b.txt", "b", 0), ("c.txt", "c", 0));
        Assert.Equal(1, (await ExtractAsync(selected: "dir")).Extracted);
        Assert.Equal(["dir"], Directory.GetFileSystemEntries(_output).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("../../escape.txt", "x", 0)]
    [InlineData("dir/../../escape.txt", "x", 0)]
    [InlineData("link", "/tmp", 0xA1FF)]
    [InlineData("dir/link", "../../escape", 0xA1FF)]
    public async Task NothingIsWrittenOutsideTheDestination(string name, string content, int mode)
    {
        Write(("good.txt", "good", 0), (name, content, mode));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ExtractAsync());
        Assert.Contains("outside the destination folder", error.Message);
        Assert.Contains(name, error.Message);
        Assert.Empty(Directory.GetFileSystemEntries(_output));
        Assert.False(File.Exists(Path.Combine(_temp.Path, "escape.txt")));
    }

    [Fact]
    public async Task AnAbsolutePathIsExtractedBelowTheDestination()
    {
        Write(("/etc/a.txt", "a", 0));
        await ExtractAsync();
        Assert.True(File.Exists(Path.Combine(_output, "etc", "a.txt")));
    }

    [Fact]
    public async Task FilesAreNotWrittenThroughALink()
    {
        var outside = _temp.Folder("outside");
        Directory.CreateSymbolicLink(Path.Combine(_output, "dir"), outside);
        Write(("dir/a.txt", "a", 0));
        await Assert.ThrowsAsync<IOException>(() => ExtractAsync());
        Assert.Empty(Directory.GetFileSystemEntries(outside));
    }

    [Fact]
    public async Task ReplacingALinkLeavesItsTargetAlone()
    {
        var outside = _temp.File("outside.txt", "outside");
        File.CreateSymbolicLink(Path.Combine(_output, "a.txt"), outside);
        Write(("a.txt", "new", 0));
        await ExtractAsync(PasteConflictAction.Replace);
        Assert.Equal("outside", File.ReadAllText(outside));
        Assert.Equal("new", File.ReadAllText(Path.Combine(_output, "a.txt")));
    }

    [Fact]
    public async Task CancellingLeavesTheArchiveAndNoUnfinishedFile()
    {
        var big = Path.Combine(_temp.Path, "big.bin");
        File.WriteAllBytes(big, new byte[8 * 1024 * 1024]);
        await _service.CreateAsync(_archive, [_temp.File("a.txt")], ArchiveFormat.Zip);
        var before = File.ReadAllBytes(_archive);
        using var cancellation = new CancellationTokenSource();
        var progress = new Mock<IProgress<ArchiveProgress>>();
        progress.Setup(x => x.Report(It.Is<ArchiveProgress>(value => value.Completed > 20 && value.Total == 100))).Callback(cancellation.Cancel);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _service.AddAsync(_archive, [big], progress.Object, cancellation.Token));
        Assert.Equal(before, File.ReadAllBytes(_archive));
        Assert.Empty(Directory.GetFiles(_temp.Path, ".macexplorer-*"));

        await _service.AddAsync(_archive, [big]);
        using var again = new CancellationTokenSource();
        progress.Setup(x => x.Report(It.Is<ArchiveProgress>(value => value.Completed > 20 && value.Total == 100))).Callback(again.Cancel);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _service.ExtractAsync(_archive, ["big.bin"], _output, null, progress.Object, again.Token));
        Assert.Empty(Directory.GetFileSystemEntries(_output));
    }

    [Fact]
    public async Task ADamagedFileIsReportedAndNotKept()
    {
        Write(("a.txt", "good content", 0));
        var bytes = File.ReadAllBytes(_archive);
        bytes[bytes.AsSpan().IndexOf("good"u8)] = (byte)'f';
        File.WriteAllBytes(_archive, bytes);
        Assert.Contains("damaged", (await Assert.ThrowsAsync<InvalidOperationException>(() => ExtractAsync())).Message);
        Assert.Empty(Directory.GetFileSystemEntries(_output));
        File.WriteAllText(_archive, "not a zip");
        Assert.Contains("damaged or is not a ZIP file", (await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ListAsync(_archive))).Message);
    }

    [Fact]
    public async Task SevenZipIsAskedForOnlyWhenItIsNeeded()
    {
        await Assert.ThrowsAsync<ArchiveToolRequiredException>(() => _service.ListAsync(_temp.File("a.7z")));
        await Assert.ThrowsAsync<ArchiveToolRequiredException>(() => _service.CreateAsync(Path.Combine(_temp.Path, "b"), [_archive], ArchiveFormat.SevenZip));
        Write(("secret.txt", "secret", 0));
        var bytes = File.ReadAllBytes(_archive);
        bytes[6] |= 1;
        bytes[bytes.AsSpan().IndexOf("PK\u0001\u0002"u8) + 8] |= 1;
        File.WriteAllBytes(_archive, bytes);
        Assert.True((await _service.ListAsync(_archive)).Entries.Single().IsEncrypted);
        await Assert.ThrowsAsync<ArchiveToolRequiredException>(() => ExtractAsync());
        Assert.Empty(Directory.GetFileSystemEntries(_output));
    }
}
