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

public class FolderInsightTests
{
    [Fact]
    public async Task MeasuresNestedFilesWithoutFollowingLinksAndRanksLargestFirst()
    {
        using var temp = new TemporaryDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Folder("root");
        var deep = Directory.CreateDirectory(Path.Combine(root, "deep", "er")).FullName;
        var outside = temp.Folder("outside");
        File.WriteAllBytes(Path.Combine(outside, "huge"), new byte[9000]);
        File.WriteAllBytes(Path.Combine(deep, ".hidden"), new byte[300]);
        File.WriteAllBytes(Path.Combine(root, "small"), new byte[20]);
        Directory.CreateSymbolicLink(Path.Combine(root, "link"), outside);
        Directory.CreateSymbolicLink(Path.Combine(deep, "loop"), root);
        Assert.Equal(new FolderSize(320, 0, 4, 2), await FolderSizeService.MeasureAsync(root, token));
        var usage = await FolderSizeService.MeasureChildrenAsync(root, null, token);
        Assert.Equal(new[] { ("deep", 300L), ("small", 20L) }, usage.Entries.Select(entry => (entry.Name, entry.Bytes)));
        Assert.Equal(320, usage.TotalBytes);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FolderSizeService.MeasureAsync(root, new CancellationToken(true)));
    }

    [Fact]
    public void ParsesGitStatusForTheItemsInAFolder()
    {
        var output = string.Join('\0', "## main...origin/main [ahead 1]", " M src/a b.cs", "A  src/new.cs", "?? src/extra/", "!! src/bin/",
            "R  src/moved.cs", "src/original.cs", " M src/deep/x/y.cs", "!! src/deep/obj/", "UU src/clash.cs", "");
        var status = GitStatusService.Parse(output, "/repo", "/repo/src");
        Assert.Equal("main", status.Branch);
        Assert.Equal(new Dictionary<string, GitFileStatus>
        {
            ["/repo/src/a b.cs"] = GitFileStatus.Modified, ["/repo/src/new.cs"] = GitFileStatus.Added,
            ["/repo/src/extra"] = GitFileStatus.Untracked, ["/repo/src/bin"] = GitFileStatus.Ignored,
            ["/repo/src/moved.cs"] = GitFileStatus.Modified, ["/repo/src/deep"] = GitFileStatus.Modified,
            ["/repo/src/clash.cs"] = GitFileStatus.Conflicted
        }, status.Items);
        Assert.Equal("new", GitStatusService.Parse("## No commits yet on new\0", "/r", "/r").Branch);
        Assert.Equal("detached HEAD", GitStatusService.Parse("## HEAD (no branch)\0", "/r", "/r").Branch);
    }

    [Fact]
    public async Task ReadsARealRepositoryWithoutRunningItsMonitor()
    {
        using var temp = new TemporaryDirectory();
        var token = TestContext.Current.CancellationToken;
        Assert.Null(await new GitStatusService().GetStatusAsync(temp.Path, token));
        void Git(params string[] arguments)
        {
            var info = new ProcessStartInfo("git", arguments) { WorkingDirectory = temp.Path, RedirectStandardOutput = true, RedirectStandardError = true };
            using var process = Process.Start(info)!;
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }
        Git("init", "-b", "trunk");
        var marker = Path.Combine(temp.Path, ".git", "monitor-ran");
        Git("config", "core.fsmonitor", $"touch '{marker}'; false");
        temp.Folder("sub");
        File.WriteAllText(Path.Combine(temp.Path, "sub", "file name.txt"), "");
        var status = await new GitStatusService().GetStatusAsync(temp.Path, token);
        Assert.Equal("trunk", status!.Branch);
        Assert.Equal(GitFileStatus.Untracked, status.Items[Path.Combine(temp.Path, "sub")]);
        var inside = await new GitStatusService().GetStatusAsync(Path.Combine(temp.Path, "sub"), token);
        Assert.Equal(GitFileStatus.Untracked, inside!.Items.Values.Single());
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public void FinderTagsRoundTripAndMatchAppleEncoding()
    {
        var many = Enumerable.Range(0, 20).Select(i => new FinderTag($"Tag number {i} with a long name", i % 8)).Append(new FinderTag("Größe 🎉", 6)).ToArray();
        Assert.Equal(many, FinderTagService.Decode(FinderTagService.Encode(many)));
        Assert.Empty(FinderTagService.Decode(FinderTagService.Encode(Array.Empty<FinderTag>())));
        // Written by Python's plistlib, which follows Apple's format: ["Red\n6", "Größe"].
        var reference = Convert.FromHexString(ReferencePlist);
        Assert.Equal(new[] { new FinderTag("Red", 6), new FinderTag("Größe", 0) }, FinderTagService.Decode(reference));
        Assert.ThrowsAny<Exception>(() => FinderTagService.Decode(new byte[64]));
    }

    [Fact]
    public void ChangingTheTagColorKeepsOtherFinderFlags()
    {
        var info = Enumerable.Repeat((byte)0xFF, 32).ToArray();
        var red = FinderTagService.WithLabel(info, new[] { new FinderTag("Red", 6), new FinderTag("Work", 0) });
        Assert.Equal(0xFD, red[9]);
        red[9] = 0xFF;
        Assert.Equal(info, red);
        Assert.Equal(0xF1, FinderTagService.WithLabel(info, Array.Empty<FinderTag>())[9]);
    }

    private const string ReferencePlist = "62706C6973743030A20102555265640A36650047007200F600DF0065080B11000000000000010100000000000000030000000000000000000000000000001C";
}
