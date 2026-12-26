using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Dialogs;
using MacExplorer.Models;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Views;

public class PropertiesDialogTests
{
    private static async Task<Dictionary<string, string>> ReadAsync(params string[] paths)
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var open = new ExplorerDialogService(owner).ShowPropertiesAsync(paths);
            Dispatcher.UIThread.RunJobs();
            var dialog = owner.OwnedWindows.Single();
            dialog.UpdateLayout();
            var rows = new Dictionary<string, string>();
            for (var i = 0; i < 500; i++)
            {
                Dispatcher.UIThread.RunJobs();
                var texts = dialog.GetVisualDescendants().OfType<SelectableTextBlock>().Skip(1).Select(text => text.Text ?? string.Empty).ToArray();
                rows = texts.Chunk(2).ToDictionary(row => row[0], row => row[1]);
                if (!rows.Values.Any(value => value.EndsWith('…'))) break;
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
            dialog.Close();
            await open;
            return rows;
        }
        finally { owner.Close(); }
    }

    [AvaloniaFact]
    public async Task AFolderShowsItsSizeAndNumberOfItems()
    {
        using var temp = new TemporaryDirectory();
        var folder = temp.Folder("folder");
        Directory.CreateDirectory(Path.Combine(folder, "inner"));
        File.WriteAllBytes(Path.Combine(folder, "inner", "a"), new byte[2048]);
        File.WriteAllBytes(Path.Combine(folder, "b"), new byte[10]);
        var rows = await ReadAsync(folder);
        Assert.Equal($"{FileSystemObject.FormatBytes(2058)} ({2058:N0} bytes), 3 items", rows["Size"]);
        Assert.Equal("No", rows["Hidden"]);
    }

    [AvaloniaFact]
    public async Task UnreadableFoldersAreMentioned()
    {
        if (OperatingSystem.IsWindows()) return;
        using var temp = new TemporaryDirectory();
        var folder = temp.Folder("folder");
        var locked = new[] { "one", "two" }.Select(name => Directory.CreateDirectory(Path.Combine(folder, name))).ToArray();
        foreach (var item in locked) item.UnixFileMode = UnixFileMode.None;
        try { Assert.EndsWith("2 folders could not be read", (await ReadAsync(folder))["Size"]); }
        finally { foreach (var item in locked) item.UnixFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute; }
    }

    [AvaloniaFact]
    public async Task SeveralItemsShowTheirNumberTotalAndLocation()
    {
        using var temp = new TemporaryDirectory();
        var folder = temp.Folder("folder");
        var inside = Path.Combine(folder, "inside");
        File.WriteAllBytes(inside, new byte[500]);
        var file = temp.File("file", new string('x', 100));
        var rows = await ReadAsync(folder, file);
        Assert.Equal("2 (1 file, 1 folder)", rows["Items"]);
        Assert.Equal("600 bytes", rows["Size"]);
        Assert.Equal(temp.Path, rows["Location"]);
        rows = await ReadAsync(folder, inside, file);
        Assert.Equal("600 bytes", rows["Size"]);
        Assert.Equal("Several folders", rows["Location"]);
    }

    [AvaloniaFact]
    public async Task PermissionsOwnerAndLinkTargetMatchLs()
    {
        if (!OperatingSystem.IsMacOS()) return;
        using var temp = new TemporaryDirectory();
        var file = temp.File("file");
        var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
        File.SetUnixFileMode(file, mode);
        var link = Path.Combine(temp.Path, "link");
        File.CreateSymbolicLink(link, file);
        foreach (var path in new[] { file, link })
        {
            var start = new ProcessStartInfo("/bin/ls", ["-ld", path]) { RedirectStandardOutput = true };
            using var ls = Process.Start(start)!;
            var parts = (await ls.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken)).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var rows = await ReadAsync(path);
            Assert.Equal(parts[0][1..10], rows["Permissions"][..9]);
            Assert.Equal(parts[2], rows["Owner"]);
            Assert.Equal(parts[3], rows["Group"]);
            Assert.Equal(path == link ? file : null, rows.GetValueOrDefault("Link target"));
        }
        Assert.Equal("rwxr-x--- (750)", ItemProperties.FormatMode(mode));
        Assert.Equal("rwsr-xr-T (5754)", ItemProperties.FormatMode((UnixFileMode)Convert.ToInt32("5754", 8)));
    }

    [Fact]
    public void MeasuringStopsWhenItIsCancelled()
    {
        using var temp = new TemporaryDirectory();
        Assert.ThrowsAny<OperationCanceledException>(() => ItemProperties.Measure([temp.Path], null, new CancellationToken(true)));
    }
}
