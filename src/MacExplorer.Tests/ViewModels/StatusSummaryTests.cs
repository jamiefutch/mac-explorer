using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Xunit;

namespace MacExplorer.Tests.ViewModels;

public class StatusSummaryTests
{
    private static FileItem Sized(ExplorerFixture f, string name, long size) => new(Path.Combine(f.Root, name)) { Size = size };

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(condition());
    }

    [Fact]
    public async Task TheSummaryCountsItemsAndAddsUpKnownSizes()
    {
        var f = new ExplorerFixture();
        var (a, b) = (Sized(f, "a", 1024), Sized(f, "b", 2048));
        var (known, unknown) = (new DirectoryItem(f.Folder("known")), new DirectoryItem(f.Folder("unknown")));
        f.Listings[f.Root] = [a, b, known, unknown];
        var browser = f.Browser();
        Assert.Empty(browser.SelectionSummary);
        await browser.NavigateToAsync(f.Root);
        Assert.Equal("4 items", browser.SelectionSummary);
        browser.SetSelectedItems([a, b]);
        Assert.Equal($"2 of 4 selected, {FileSystemObject.FormatBytes(3072)}", browser.SelectionSummary);
        browser.SetSelectedItems([a, unknown]);
        Assert.Equal($"2 of 4 selected, {FileSystemObject.FormatBytes(1024)} + 1 folder", browser.SelectionSummary);
        browser.SetSelectedItems([known, unknown]);
        Assert.Equal("2 of 4 selected", browser.SelectionSummary);
        known.MeasuredSize = new FolderSize(1024, 1);
        browser.SetSelectedItems([a, known]);
        Assert.Equal($"2 of 4 selected, ≥ {FileSystemObject.FormatBytes(2048)}", browser.SelectionSummary);
    }

    [Fact]
    public async Task SelectAllInALargeFolderUpdatesTheWindowOnce()
    {
        var f = new ExplorerFixture();
        f.Listings[f.Root] = Enumerable.Range(0, 20_000).Select(i => (FileSystemObject)Sized(f, $"file {i}", 1024)).ToArray();
        var browser = f.Browser();
        var locations = new ExplorerLocations();
        var vm = new MainWindowViewModel(browser, new SidebarViewModel(locations), new DualPaneService(locations), browser, f.Browser(), locations: locations);
        await browser.NavigateToAsync(f.Root);
        var updates = 0;
        vm.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(vm.SelectionSummary)) updates++; };

        browser.SetSelectedItems(browser.Files.ToArray());

        Assert.Equal($"{20_000:N0} of {20_000:N0} selected, {FileSystemObject.FormatBytes(20_000 * 1024)}", vm.SelectionSummary);
        Assert.InRange(updates, 1, 50);
    }

    [Fact]
    public async Task FreeSpaceFollowsTheActivePaneAndStaysWithoutStatusMessages()
    {
        var f = new ExplorerFixture();
        var (left, right) = (f.Browser(), f.Browser());
        left.ReadFreeSpace = _ => 1024;
        right.ReadFreeSpace = _ => 2048;
        var locations = new ExplorerLocations { IsDualPaneVisible = true };
        var vm = new MainWindowViewModel(left, new SidebarViewModel(locations), new DualPaneService(locations), left, right, locations: locations);
        await left.NavigateToAsync(f.Root);
        await right.NavigateToAsync(f.Folder("other"));
        await WaitAsync(() => vm.FreeSpaceText == $"{FileSystemObject.FormatBytes(1024)} free");
        await WaitAsync(() => right.FreeSpaceText.Length > 0);
        vm.ActivateBrowser(right);
        Assert.Equal($"{FileSystemObject.FormatBytes(2048)} free", vm.FreeSpaceText);
        vm.ShowStatusMessages = false;
        Assert.NotEmpty(vm.FreeSpaceText);
        Assert.NotEmpty(vm.SelectionSummary);

        right.ReadFreeSpace = _ => 4096;
        await left.CreateFolderInAsync(f.Root, "new");
        await WaitAsync(() => vm.FreeSpaceText == $"{FileSystemObject.FormatBytes(4096)} free");
    }

    [Fact]
    public async Task ASlowDriveDelaysOnlyItsOwnFreeSpace()
    {
        var f = new ExplorerFixture();
        using var gate = new ManualResetEventSlim();
        var browser = f.Browser();
        browser.ReadFreeSpace = path =>
        {
            if (path != f.Root) return 2048;
            gate.Wait();
            return 1024;
        };
        try
        {
            await browser.NavigateToAsync(f.Root).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Empty(browser.FreeSpaceText);
            await browser.NavigateToAsync(f.Folder("fast"));
            await WaitAsync(() => browser.FreeSpaceText.Length > 0);
        }
        finally { gate.Set(); }
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal($"{FileSystemObject.FormatBytes(2048)} free", browser.FreeSpaceText);
    }
}
