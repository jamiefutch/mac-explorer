using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class ArchiveServiceTests
{
    private sealed class RecordingRunner : IArchiveProcessRunner
    {
        public string? Executable { get; private set; }
        public IReadOnlyList<string>? Arguments { get; private set; }
        public ArchiveProcessResult Result { get; set; } = new(0, string.Empty, string.Empty);

        public Task<ArchiveProcessResult> RunAsync(string executable, IReadOnlyList<string> arguments,
            IProgress<string>? output, CancellationToken cancellationToken, string? input = null)
        {
            Executable = executable;
            Arguments = arguments.ToArray();
            return Task.FromResult(Result);
        }
    }

    [Fact]
    public async Task ListParsesFoldersFilesAndEncryption()
    {
        using var directory = new TemporaryDirectory();
        var archive = directory.File("fixture.7z");
        File.WriteAllBytes(archive, new byte[] { 1 });
        var runner = new RecordingRunner
        {
            Result = new ArchiveProcessResult(0,
                "Path = folder\nFolder = +\nSize = 0\n\nPath = folder/report.txt\nSize = 42\nEncrypted = 1\n",
                string.Empty)
        };
        var service = CreateService(directory, runner);

        var info = await service.ListAsync(archive, TestContext.Current.CancellationToken);

        Assert.Equal(2, info.Entries.Count);
        Assert.True(info.Entries[0].IsDirectory);
        Assert.True(info.Entries[1].IsEncrypted);
        Assert.Equal("folder/report.txt", info.Entries[1].Path);
    }

    [Fact]
    public async Task ExtractUsesSafeDestinationAndSkipExistingPolicy()
    {
        using var directory = new TemporaryDirectory();
        var archive = directory.File("fixture.zip");
        File.WriteAllBytes(archive, new byte[] { 1 });
        var destination = directory.Folder("output");
        var runner = new RecordingRunner();
        var service = CreateService(directory, runner);

        await service.ExtractAsync(archive, new[] { "folder/report.txt" }, destination, null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("-aos", runner.Arguments!);
        Assert.Contains($"-o{destination}", runner.Arguments!);
        Assert.Contains("folder/report.txt", runner.Arguments!);
    }

    [Fact]
    public async Task ExtractRejectsTraversalEntry()
    {
        using var directory = new TemporaryDirectory();
        var archive = directory.File("fixture.zip");
        File.WriteAllBytes(archive, new byte[] { 1 });
        var runner = new RecordingRunner();
        var service = CreateService(directory, runner);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ExtractAsync(archive, new[] { "../escape.txt" }, directory.Folder("output"), null, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(runner.Arguments);
    }

    [Fact]
    public async Task CreateAddAndDeleteBuildMutationArguments()
    {
        using var directory = new TemporaryDirectory();
        var archive = directory.File("fixture.7z");
        var source = directory.File("source.txt");
        File.WriteAllText(source, "source");
        var runner = new RecordingRunner();
        var service = CreateService(directory, runner);

        await service.CreateAsync(archive, new[] { source }, ArchiveFormat.SevenZip, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("a", runner.Arguments![0]);

        await service.AddAsync(archive, new[] { source }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("a", runner.Arguments![0]);

        File.WriteAllBytes(archive, new byte[] { 1 });
        await service.DeleteAsync(archive, new[] { "folder/report.txt" }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("d", runner.Arguments![0]);
        Assert.Contains("folder/report.txt", runner.Arguments!);
    }

    [Theory]
    [InlineData("a.7z", true, true)]
    [InlineData("a.ZIP", true, true)]
    [InlineData("a.rar", true, false)]
    [InlineData("a.tar", true, false)]
    [InlineData("a.tar.gz", true, false)]
    [InlineData("a.tgz", true, false)]
    [InlineData("a.txt", false, false)]
    public async Task OnlyFormatsThatCanBeWrittenAreEdited(string name, bool supported, bool editable)
    {
        Assert.Equal(supported, ArchiveFormats.IsSupported(name));
        Assert.Equal(editable, ArchiveFormats.CanEdit(name));
        using var directory = new TemporaryDirectory();
        var archive = directory.File(name);
        File.WriteAllBytes(archive, new byte[] { 1 });
        var runner = new RecordingRunner();
        var service = CreateService(directory, runner);
        Task Add() => service.AddAsync(archive, new[] { archive }, cancellationToken: TestContext.Current.CancellationToken);
        Task Delete() => service.DeleteAsync(archive, new[] { "x" }, cancellationToken: TestContext.Current.CancellationToken);

        if (editable)
        {
            await Add();
            await Delete();
            return;
        }
        await Assert.ThrowsAsync<NotSupportedException>(Add);
        await Assert.ThrowsAsync<NotSupportedException>(Delete);
        Assert.Null(runner.Arguments);
    }

    [Fact]
    public async Task FailedArchiveCommandReturnsDomainError()
    {
        using var directory = new TemporaryDirectory();
        var archive = directory.File("fixture.7z");
        File.WriteAllBytes(archive, new byte[] { 1 });
        var runner = new RecordingRunner
        {
            Result = new ArchiveProcessResult(2, string.Empty, "Cannot open archive")
        };
        var service = CreateService(directory, runner);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ListAsync(archive, TestContext.Current.CancellationToken));

        Assert.Contains("Cannot open archive", error.Message);
    }

    private static ArchiveService CreateService(TemporaryDirectory directory, IArchiveProcessRunner runner)
    {
        var previous = Environment.GetEnvironmentVariable("PATH");
        var bin = directory.Folder("bin");
        var executable = Path.Combine(bin, "7zz");
        File.WriteAllText(executable, "fixture");
        Environment.SetEnvironmentVariable("PATH", bin + Path.PathSeparator + (previous ?? string.Empty));
        try
        {
            return new ArchiveService(runner);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", previous);
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "MacExplorer-Archive-" + Guid.NewGuid().ToString("N"));

        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public string Folder(string name)
        {
            var result = System.IO.Path.Combine(Path, name);
            Directory.CreateDirectory(result);
            return result;
        }
        public string File(string name) => System.IO.Path.Combine(Path, name);
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
