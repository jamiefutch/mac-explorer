using System;
using System.IO;
using System.Linq;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Xunit;

namespace MacExplorer.Tests.Services;

public class QuickAccessTests
{
    [Fact]
    public void ShortcutsPersistAndSynchronizeAcrossSidebars()
    {
        using var dir = new TemporaryDirectory();
        var folder = dir.Folder("shortcut");
        var settings = new SettingsService(dir.Path);
        var locations = ExplorerLocations.CreateDefault();
        var first = new SidebarViewModel(locations);
        var second = new SidebarViewModel(locations);

        Assert.True(locations.AddQuickAccessPath(folder + Path.DirectorySeparatorChar));
        Assert.False(locations.AddQuickAccessPath(folder));
        Assert.Contains(first.Items, item => item.IsUserAdded && item.Path == folder);
        Assert.Contains(second.Items, item => item.IsUserAdded && item.Path == folder);
        settings.Save(locations);
        var loaded = settings.Load(new ExplorerLocations()).WithFallbacks(ExplorerLocations.CreateDefault());
        var restored = new SidebarViewModel(loaded);
        Assert.Contains(restored.Items, item => item.IsUserAdded && item.Path == folder);

        Assert.True(locations.RemoveQuickAccessPath(folder));
        Assert.DoesNotContain(first.Items, item => item.IsUserAdded);
        Assert.DoesNotContain(second.Items, item => item.IsUserAdded);
        Assert.True(Directory.Exists(folder));
        first.Dispose();
        second.Dispose();
        restored.Dispose();
    }

    [Fact]
    public void RejectsFilesAndRelativePathsAndKeepsUnavailableSavedFolders()
    {
        using var dir = new TemporaryDirectory();
        var file = dir.File("file.txt", "data");
        var missing = Path.Combine(dir.Path, "missing");
        var locations = new ExplorerLocations { QuickAccessPaths = new() { missing, "relative" } }
            .WithFallbacks(ExplorerLocations.CreateDefault());

        Assert.False(locations.AddQuickAccessPath(file));
        Assert.False(locations.AddQuickAccessPath("relative"));
        Assert.Equal(new[] { missing }, locations.QuickAccessPaths);
        var sidebar = new SidebarViewModel(locations);
        Assert.Equal(missing, sidebar.Items.Single(item => item.IsUserAdded).Path);
        sidebar.Dispose();
    }
}
