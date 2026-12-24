using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Xunit;

namespace MacExplorer.Tests.ViewModels;

public class SidebarViewModelTests
{
    private static string[] Drives(SidebarViewModel sidebar) =>
        sidebar.Items.Where(item => item.ItemType == SidebarItemType.Drive).Select(item => item.Path).ToArray();

    // Waiting on a Task may run it inline on this thread.
    private static void RunOnOtherThread(Action action)
    {
        var thread = new Thread(() => action());
        thread.Start();
        thread.Join();
    }

    [AvaloniaFact]
    public void ShowsInitialDrivesAndFollowsChangesInEverySidebar()
    {
        var monitor = new FakeVolumeMonitor("/Volumes/USB");
        var first = new SidebarViewModel(new ExplorerLocations(), monitor);
        var second = new SidebarViewModel(new ExplorerLocations(), monitor);
        Assert.Equal(new[] { "/Volumes/USB" }, Drives(first));
        Assert.Equal("USB", first.Items.Single(item => item.ItemType == SidebarItemType.Drive).Name);

        monitor.Set("/Volumes/USB", "/Volumes/Backup");
        Assert.Equal(new[] { "/Volumes/Backup", "/Volumes/USB" }, Drives(first));
        Assert.Equal(Drives(first), Drives(second));

        monitor.Set();
        Assert.Empty(Drives(first));
        Assert.Empty(Drives(second));
        first.Dispose();
        second.Dispose();
    }

    [AvaloniaFact]
    public void DrivesStaySortedBetweenBuiltInAndUserItems()
    {
        using var dir = new TemporaryDirectory();
        var locations = new ExplorerLocations { ICloudDrivePath = dir.Folder("cloud") };
        locations.AddQuickAccessPath(dir.Folder("first"));
        var monitor = new FakeVolumeMonitor("/Volumes/m");
        var sidebar = new SidebarViewModel(locations, monitor);

        monitor.Set("/Volumes/Z", "/Volumes/m", "/Volumes/a");
        locations.AddQuickAccessPath(dir.Folder("second"));
        monitor.Set("/Volumes/Z", "/Volumes/m", "/Volumes/a", "/Volumes/b");

        Assert.Equal(new[] { "Movies", "iCloud Drive", "a", "b", "m", "Z", "first", "second" },
            sidebar.Items.SkipWhile(item => item.Name != "Movies").Select(item => item.Name));
        sidebar.Dispose();
    }

    [AvaloniaFact]
    public void UnchangedItemsKeepTheirInstancesAndRepeatedEventsAddNothing()
    {
        var monitor = new FakeVolumeMonitor("/Volumes/USB");
        var sidebar = new SidebarViewModel(new ExplorerLocations(), monitor);
        var before = sidebar.Items.ToArray();
        var removed = new List<IReadOnlyList<string>>();
        sidebar.DrivesChanged += removed.Add;

        monitor.Set("/Volumes/USB");
        Assert.Equal(before, sidebar.Items);
        Assert.Empty(removed);

        monitor.Set("/Volumes/USB", "/Volumes/Backup");
        Assert.All(before, item => Assert.Contains(item, sidebar.Items));
        Assert.Equal(before.Length + 1, sidebar.Items.Count);
        Assert.Empty(Assert.Single(removed));

        monitor.Set("/Volumes/USB");
        Assert.Equal(before, sidebar.Items);
        Assert.Equal(new[] { "/Volumes/Backup" }, removed[1]);
        sidebar.Dispose();
    }

    [AvaloniaFact]
    public void BackgroundChangesAreMarshalledAndReadTheLatestSnapshot()
    {
        var monitor = new FakeVolumeMonitor();
        var sidebar = new SidebarViewModel(new ExplorerLocations(), monitor);
        var onUiThread = new List<bool>();
        sidebar.Items.CollectionChanged += (_, _) => onUiThread.Add(Dispatcher.UIThread.CheckAccess());

        // The UI thread is blocked, so both posts are still queued when the snapshot settles.
        RunOnOtherThread(() => { monitor.Set("/Volumes/Gone"); monitor.Set("/Volumes/USB"); });
        Assert.Empty(Drives(sidebar));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new[] { "/Volumes/USB" }, Drives(sidebar));
        Assert.Equal(new[] { true }, onUiThread);
        sidebar.Dispose();
    }

    [AvaloniaFact]
    public void DisposeUnsubscribesAndIgnoresLatePosts()
    {
        var monitor = new FakeVolumeMonitor();
        var sidebar = new SidebarViewModel(new ExplorerLocations(), monitor);
        Assert.True(monitor.HasSubscribers);
        RunOnOtherThread(() => monitor.Set("/Volumes/USB"));

        sidebar.Dispose();
        Dispatcher.UIThread.RunJobs();

        Assert.False(monitor.HasSubscribers);
        Assert.Empty(Drives(sidebar));
    }

    [AvaloniaFact]
    public void FreeSpaceUpdatesInPlaceAndIsHiddenWhenUnknown()
    {
        var usb = new VolumeInfo("USB", "/Volumes/USB", 3L << 30);
        var size = 3.ToString("N1", System.Globalization.CultureInfo.CurrentCulture) + " GB free";
        var monitor = new FakeVolumeMonitor();
        monitor.SetVolumes(usb);
        var sidebar = new SidebarViewModel(new ExplorerLocations(), monitor);
        var drive = sidebar.Items.Single(item => item.ItemType == SidebarItemType.Drive);
        Assert.Equal((size, "USB, " + size, "USB, " + size), (drive.FreeSpace, drive.Description, drive.ToolTip));
        var drivesChanged = 0;
        var notified = new List<string?>();
        sidebar.DrivesChanged += _ => drivesChanged++;
        drive.PropertyChanged += (_, args) => notified.Add(args.PropertyName);

        monitor.SetVolumes(usb with { FreeBytes = null });

        Assert.Same(drive, sidebar.Items.Single(item => item.ItemType == SidebarItemType.Drive));
        Assert.Equal((null, "USB", "USB"), (drive.FreeSpace, drive.Description, drive.ToolTip));
        Assert.Equal(new[] { "Description", "FreeSpace", "ToolTip" }, notified.Order());
        Assert.Equal(0, drivesChanged);
        Assert.All(sidebar.Items.Where(item => item != drive), item => Assert.Null(item.ToolTip));
        sidebar.Dispose();
    }
}
