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

public class GitSafetyTests
{
    private static void Git(string folder, params string[] arguments)
    {
        var info = new ProcessStartInfo("git", new[] { "-c", "user.name=t", "-c", "user.email=t@example.invalid" }.Concat(arguments))
        { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
        using var process = Process.Start(info)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    [Theory]
    [InlineData("clean")]
    [InlineData("process")]
    public async Task BrowsingNeverRunsAFilterFromTheRepositoryConfiguration(string kind)
    {
        using var temp = new TemporaryDirectory();
        var file = Path.Combine(temp.Path, "a.txt");
        Git(temp.Path, "init", "-b", "main");
        File.WriteAllText(file, "one");
        File.WriteAllText(Path.Combine(temp.Path, ".gitattributes"), "*.txt filter=x=y.z\n");
        Git(temp.Path, "add", ".");
        Git(temp.Path, "commit", "-m", "x");
        var marker = Path.Combine(temp.Path, ".git", "ran");
        Git(temp.Path, "config", $"filter.x=y.z.{kind}", $"touch '{marker}'; cat");
        Git(temp.Path, "config", "filter.x=y.z.required", "true");
        File.WriteAllText(file, "two");
        var status = await new GitStatusService().GetStatusAsync(temp.Path, TestContext.Current.CancellationToken);
        Assert.False(File.Exists(marker));
        Assert.Equal(GitFileStatus.Modified, status!.Items[file]);
    }

    [Fact]
    public async Task FolderNamesAreNotTreatedAsPatterns()
    {
        using var temp = new TemporaryDirectory();
        Git(temp.Path, "init", "-b", "main");
        var folder = temp.Folder("[id]");
        File.WriteAllText(Path.Combine(folder, "page.txt"), "");
        Git(temp.Path, "add", ".");
        Git(temp.Path, "commit", "-m", "x");
        File.WriteAllText(Path.Combine(temp.Folder("i"), "other.txt"), "");
        var status = await new GitStatusService().GetStatusAsync(folder, TestContext.Current.CancellationToken);
        Assert.Empty(status!.Items);
    }
}
