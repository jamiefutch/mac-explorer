using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

/// <summary>Runs the native macOS code and checks it with Apple's own tools. Only a Mac can run these.</summary>
public class MacIntegrationTests
{
    private const string TagScript = """
        ObjC.import('Foundation');
        function run(argv) {
          const url = $.NSURL.fileURLWithPath(argv[0]);
          if (argv.length > 1) {
            const names = argv[1] === '' ? [] : argv[1].split(',');
            if (!url.setResourceValueForKeyError($(names), $.NSURLTagNamesKey, null)) throw new Error('could not set tags');
            return '';
          }
          const tags = Ref(), label = Ref();
          url.getResourceValueForKeyError(tags, $.NSURLTagNamesKey, null);
          url.getResourceValueForKeyError(label, $.NSURLLabelNumberKey, null);
          return (ObjC.deepUnwrap(tags[0]) || []).join(',') + '|' + ObjC.unwrap(label[0]);
        }
        """;

    private static void RequireMac() => Assert.SkipUnless(OperatingSystem.IsMacOS(), "Requires macOS.");

    private static string Run(string program, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{program} failed: {error.Result}");
        return output.Trim();
    }

    /// <summary>The tag names and label colour as macOS reports them to every app, "name,name|number".</summary>
    private static string AppleTags(string path) => Run("/usr/bin/osascript", "-l", "JavaScript", "-e", TagScript, path);
    private static void SetAppleTags(string path, string names) => Run("/usr/bin/osascript", "-l", "JavaScript", "-e", TagScript, path, names);

    private static async Task<bool> EventuallyAsync(Func<bool> condition)
    {
        for (var i = 0; i < 150; i++)
        {
            if (condition()) return true;
            await Task.Delay(200, TestContext.Current.CancellationToken);
        }
        return false;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MacOsSeesTheTagsWeWrite(bool folder)
    {
        RequireMac();
        using var temp = new TemporaryDirectory();
        var path = folder ? temp.Folder("Größe [1]") : Path.Combine(temp.Path, "Größe [1].txt");
        if (!folder) File.WriteAllText(path, "");
        var tags = new FinderTagService();
        tags.Write(path, new[] { FinderTag.Standard.Single(tag => tag.Name == "Red"), new FinderTag("Größe 🎉", 0) });
        Assert.Equal("Red,Größe 🎉|6", AppleTags(path));
        tags.Write(path, Array.Empty<FinderTag>());
        Assert.Equal("|0", AppleTags(path));
        tags.Write(path, Array.Empty<FinderTag>());
    }

    [Fact]
    public void WeSeeAndCanRemoveTagsSetByMacOs()
    {
        RequireMac();
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "a.txt");
        File.WriteAllText(path, "");
        var tags = new FinderTagService();
        Assert.Empty(tags.Read(path));
        SetAppleTags(path, "Blue,Project");
        Assert.Equal(new[] { new FinderTag("Blue", 4), new FinderTag("Project", 0) }, tags.Read(path));
        tags.Write(path, new[] { new FinderTag("Project", 0) });
        Assert.Equal("Project|0", AppleTags(path));
    }

    [Theory]
    [InlineData("Red,Blue")]
    [InlineData("Blue,Red")]
    [InlineData("Green,Project,Orange")]
    [InlineData("Purple,Yellow,Project")]
    public void SeveralTagsGiveTheSameColorAsMacOs(string names)
    {
        RequireMac();
        using var temp = new TemporaryDirectory();
        var (ours, apples) = (Path.Combine(temp.Path, "ours"), Path.Combine(temp.Path, "apples"));
        File.WriteAllText(ours, "");
        File.WriteAllText(apples, "");
        SetAppleTags(apples, names);
        new FinderTagService().Write(ours, names.Split(',').Select(name =>
            FinderTag.Standard.FirstOrDefault(tag => tag.Name == name) ?? new FinderTag(name, 0)).ToArray());
        Assert.Equal(AppleTags(apples), AppleTags(ours));
    }

    [Fact]
    public void TaggingAHiddenFileKeepsItHidden()
    {
        RequireMac();
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "a.txt");
        File.WriteAllText(path, "");
        // Byte 8, bit 0x40 is Finder's own "invisible" flag.
        Run("/usr/bin/xattr", "-wx", "com.apple.FinderInfo", new string('0', 16) + "40" + new string('0', 46), path);
        var tags = new FinderTagService();
        tags.Write(path, new[] { new FinderTag("Red", 6) });
        Assert.Equal("Red|6", AppleTags(path));
        tags.Write(path, Array.Empty<FinderTag>());
        Assert.Equal("|0", AppleTags(path));
        Assert.StartsWith("0000000000000000" + "4000", string.Concat(Run("/usr/bin/xattr", "-px", "com.apple.FinderInfo", path).Where(char.IsAsciiHexDigit)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TrashCanBeUndoneAndRedone(bool folder)
    {
        RequireMac();
        // Not the temporary directory: this must use the Trash of the user's own disk.
        var root = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "MacExplorer-tests-" + Guid.NewGuid().ToString("N"))).FullName;
        string? trashed = null;
        try
        {
            var path = Path.Combine(root, "Größe " + Guid.NewGuid().ToString("N"));
            if (folder) Directory.CreateDirectory(path);
            var content = folder ? Path.Combine(path, "inside.txt") : path;
            File.WriteAllText(content, "keep me");
            var fileSystem = new FileSystemService();
            var undo = new UndoRedoService(fileSystem);
            trashed = await fileSystem.MoveToTrashAsync(path);
            Assert.NotNull(trashed);
            Assert.Contains(".Trash", trashed);
            Assert.False(Path.Exists(path));
            Assert.True(Path.Exists(trashed));
            var operation = new UndoableOperation { OperationType = "trash", SourcePath = path, DestinationPath = trashed };
            await undo.RecordOperationAsync(operation);
            await undo.UndoAsync();
            Assert.Equal("keep me", File.ReadAllText(content));
            await undo.RedoAsync();
            trashed = operation.DestinationPath;
            Assert.False(Path.Exists(path));
            await undo.UndoAsync();
            Assert.Equal("keep me", File.ReadAllText(content));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            if (trashed is not null && File.Exists(trashed)) File.Delete(trashed);
            else if (trashed is not null && Directory.Exists(trashed)) Directory.Delete(trashed, recursive: true);
        }
    }

    [Fact]
    public async Task OpenWithHandsTheFileToTheChosenApplication()
    {
        RequireMac();
        using var temp = new TemporaryDirectory();
        var received = Path.Combine(temp.Path, "received");
        var application = Path.Combine(temp.Path, "Open Probe.app");
        // A real application that records the documents macOS asks it to open.
        Run("/usr/bin/osacompile", "-o", application, "-e", $"""
            on open theFiles
                do shell script "printf %s " & quoted form of POSIX path of (item 1 of theFiles) & " > " & quoted form of "{received}"
            end open
            """);
        var file = Path.Combine(temp.Path, "-odd 'name' $x.txt");
        File.WriteAllText(file, "");
        new ExternalAppService().OpenWith(file, application);
        Assert.True(await EventuallyAsync(() => File.Exists(received) && new FileInfo(received).Length > 0), "The application never received the file.");
        Assert.Equal(Path.GetFileName(file), Path.GetFileName(File.ReadAllText(received)));
    }

    [Fact]
    public async Task OpenInTerminalStartsTerminal()
    {
        RequireMac();
        using var temp = new TemporaryDirectory();
        new ExternalAppService().OpenTerminal(temp.Path);
        Assert.True(await EventuallyAsync(() => Run("/bin/ps", "-axo", "comm").Contains("Terminal.app/Contents/MacOS/Terminal")), "Terminal did not start.");
    }

    [Fact]
    public async Task RevealSelectsTheItemInFinder()
    {
        RequireMac();
        using var temp = new TemporaryDirectory();
        var file = Path.Combine(temp.Path, "reveal me.txt");
        File.WriteAllText(file, "");
        new ExternalAppService().Reveal(file);
        var selection = string.Empty;
        await EventuallyAsync(() => (selection = Run("/usr/bin/osascript", "-e",
            "tell application \"Finder\" to if (count of (selection as list)) > 0 then get name of item 1 of (selection as list)")).Length > 0);
        Assert.Equal("reveal me.txt", selection);
    }
}
