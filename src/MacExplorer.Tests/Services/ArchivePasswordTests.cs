using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public sealed class ArchivePasswordTests : IDisposable
{
    private const string Listing = "Path = a.txt\nSize = 5\nEncrypted = +\n\nPath = plain.txt\nSize = 3\nEncrypted = -\n";
    private static readonly ArchiveProcessResult Prompted = new(255, "\nEnter password:\n\n", "\n\nBreak signaled\n");
    private static readonly ArchiveProcessResult Wrong = new(2, "\nEnter password:\n", "ERROR: Wrong password : a.txt\n");

    private sealed class Tool(string password, bool namesAreEncrypted = false) : IArchiveProcessRunner
    {
        public List<(string Command, string? Input)> Runs { get; } = [];
        public List<string> Arguments { get; } = [];

        public Task<ArchiveProcessResult> RunAsync(string executable, IReadOnlyList<string> arguments,
            IProgress<string>? output, CancellationToken cancellationToken, string? input = null)
        {
            Runs.Add((arguments[0], input));
            Arguments.AddRange(arguments);
            var isNeeded = arguments[0] is "t" or "x" ? arguments.Count < 3 || !arguments.Contains("plain.txt") : namesAreEncrypted;
            return Task.FromResult(!isNeeded || input == password ? new ArchiveProcessResult(0, arguments[0] == "l" ? Listing : "Everything is Ok", "")
                : input is null ? Prompted : Wrong);
        }
    }

    private readonly TemporaryDirectory _temp = new();
    private readonly List<bool> _asked = [];
    private readonly string _archive;
    private readonly string _output;

    public ArchivePasswordTests()
    {
        _archive = _temp.File("a.7z");
        _output = _temp.Folder("out");
    }

    public void Dispose() => _temp.Dispose();

    private ArchivePassword Answer(params string?[] answers)
    {
        var next = new Queue<string?>(answers);
        return new ArchivePassword((wasWrong, _) => { _asked.Add(wasWrong); return Task.FromResult(next.Dequeue()); });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWrongPasswordIsAskedForAgainBeforeAnythingIsExtracted(bool namesAreEncrypted)
    {
        var tool = new Tool("right", namesAreEncrypted);
        var service = new ArchiveService(tool, () => "7zz");
        var password = Answer("wrong", "right");
        var listed = await service.ListAsync(_archive, password: password);
        Assert.Equal([true, false], listed.Entries.Select(entry => entry.IsEncrypted));
        Assert.Equal(namesAreEncrypted ? 2 : 0, _asked.Count);

        await service.ExtractAsync(_archive, null, _output, null, password: password);
        await service.ExtractAsync(_archive, null, _output, null, password: password);
        Assert.Equal([false, true], _asked);
        Assert.Equal([("x", "right"), ("x", "right")], tool.Runs.Where(run => run.Command == "x"));
        Assert.DoesNotContain(tool.Arguments, argument => argument.Contains("right") || argument.Contains("wrong") || argument.StartsWith("-p"));
    }

    [Fact]
    public async Task CancellingExtractsNothing()
    {
        var tool = new Tool("right");
        var service = new ArchiveService(tool, () => "7zz");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ExtractAsync(_archive, null, _output, null, password: Answer("wrong", null)));
        Assert.DoesNotContain(tool.Runs, run => run.Command == "x");
    }

    [Fact]
    public async Task FilesWithoutAPasswordNeverAsk()
    {
        var service = new ArchiveService(new Tool("right"), () => "7zz");
        await service.ListAsync(_archive, password: Answer());
        await service.ExtractAsync(_archive, ["plain.txt"], _output, null, password: Answer());
        Assert.Empty(_asked);
    }

    [Theory]
    [InlineData("secret.7z", "-mhe=on")]
    [InlineData("secret.7z", "-mhe=off")]
    [InlineData("secret.zip", "-mem=AES256")]
    [InlineData("secret.zip", "-mem=ZipCrypto")]
    public async Task TheRealToolOpensArchivesWithPasswords(string name, string option)
    {
        var service = new ArchiveService();
        Assert.SkipUnless(service.IsAvailable, "Needs 7-Zip.");
        var archive = Path.Combine(_temp.Path, name);
        var secret = name.EndsWith(".zip") ? "right one" : "café 日本";
        var source = _temp.File("a.txt", "secret content");
        var runner = new ArchiveProcessRunner();
        var created = await runner.RunAsync(service.ExecutablePath!, ["a", "-y", option, "-p" + secret, "--", archive, source], null, CancellationToken.None);
        Assert.Equal(0, created.ExitCode);
        var existing = Path.Combine(_output, "a.txt");
        File.WriteAllText(existing, "mine");
        Task<PasteConflictAction> Replace(IReadOnlyList<string> _, CancellationToken __) => Task.FromResult(PasteConflictAction.Replace);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ExtractAsync(archive, null, _output, Replace, password: Answer("wrong", null)));
        Assert.Equal("mine", File.ReadAllText(existing));
        await service.ExtractAsync(archive, null, _output, Replace, password: Answer("wrong", secret));
        Assert.Equal("secret content", File.ReadAllText(existing));
        Assert.Equal([false, true, false, true], _asked);
    }
}
