using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.ViewModels;

public sealed class SettingsTests
{
    private static MainWindowViewModel Window(ExplorerFixture fixture, ExplorerLocations locations, SettingsService? settings = null)
    {
        var left = fixture.Browser();
        return new MainWindowViewModel(left, new SidebarViewModel(locations), Mock.Of<IDualPaneService>(), left, fixture.Browser(),
            locations: locations, browserFactory: fixture.Browser, settingsService: settings);
    }

    [AvaloniaFact]
    public void AChangeReachesEveryWindowAndIsKept()
    {
        using var temp = new TemporaryDirectory();
        var fixture = new ExplorerFixture();
        var storage = new SettingsService(temp.Path);
        var locations = new ExplorerLocations { InitialRightPath = fixture.Folder("right") };
        var (first, second) = (Window(fixture, locations, storage), Window(fixture, locations, storage));
        var settings = new SettingsViewModel(locations, storage);
        (settings.ShowDotFiles, settings.LiveRefreshEnabled, settings.ShowGitStatus, settings.ShowFolderSizes) = (true, false, false, true);
        (settings.IsDualPaneVisible, settings.IsPreviewVisible, settings.ShowStatusMessages, settings.RestoreSession) = (true, true, false, false);
        settings.ViewModeIndex = 2;
        settings.Columns.Single(column => column.Header == "Path").IsShown = true;
        foreach (var window in new[] { first, second })
        {
            Assert.True(window.ShowDotFiles && window.LeftBrowser.ShowDotFiles && window.RightBrowser.ShowDotFiles);
            Assert.False(window.LiveRefreshEnabled || window.LeftBrowser.LiveRefreshEnabled || window.ShowGitStatus);
            Assert.True(window.ShowFolderSizes && window.IsDualPaneVisible && window.IsPreviewVisible);
            Assert.False(window.ShowStatusMessages || window.RestoreSession);
            Assert.Equal(2, window.ViewModeIndex);
            Assert.Contains(ExplorerColumnCatalog.Path, window.VisibleColumns);
        }
        var saved = storage.Load(new ExplorerLocations());
        Assert.True(saved.ShowDotFiles && saved.ShowFolderSizes && saved.IsDualPaneVisible && saved.IsPreviewVisible);
        Assert.False(saved.LiveRefreshEnabled || saved.ShowGitStatus || saved.ShowStatusMessages || saved.RestoreSession);
        Assert.Equal(2, saved.ViewModeIndex);
        Assert.Contains(ExplorerColumnCatalog.Path, saved.VisibleColumns!);

        settings.RestoreFilesCommand.Execute(null);
        settings.RestoreViewCommand.Execute(null);
        Assert.False(first.ShowDotFiles || second.ShowFolderSizes || second.IsDualPaneVisible || first.IsPreviewVisible);
        Assert.True(first.LiveRefreshEnabled && second.ShowGitStatus && second.ShowStatusMessages);
        Assert.Equal((0, 4), (second.ViewModeIndex, second.VisibleColumns.Count));
    }

    [AvaloniaFact]
    public void AMenuChangeShowsInTheSettingsAndOtherWindows()
    {
        var fixture = new ExplorerFixture();
        var locations = new ExplorerLocations();
        var (first, second) = (Window(fixture, locations), Window(fixture, locations));
        var settings = new SettingsViewModel(locations);
        var changed = 0;
        settings.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(settings.ShowDotFiles)) changed++; };
        first.ToggleShowDotFiles();
        Assert.True(settings.ShowDotFiles && second.ShowDotFiles && second.LeftBrowser.ShowDotFiles);
        Assert.Equal(1, changed);
        first.IsPreviewVisible = true;
        Assert.True(settings.IsPreviewVisible);
        Assert.False(second.IsPreviewVisible);
    }

    [AvaloniaFact]
    public async Task OnlyAnExistingFolderIsApplied()
    {
        using var temp = new TemporaryDirectory();
        var (music, moved) = (temp.Folder("music"), temp.Folder("moved"));
        var defaults = new ExplorerLocations { MusicPath = music };
        var locations = new ExplorerLocations { MusicPath = Path.Combine(temp.Path, "gone") };
        var window = Window(new ExplorerFixture(), locations);
        var settings = new SettingsViewModel(locations, defaults: defaults);
        var folder = settings.SidebarFolders.Single(item => item.Label == "Music");
        string Shown() => window.SidebarViewModel.Items.Single(item => item.Name == "Music").Path;
        await settings.CheckFoldersAsync();
        Assert.True(folder.HasError);

        await folder.SetAsync(moved + "/");
        Assert.False(folder.HasError);
        Assert.Equal((moved, moved), (Path.TrimEndingDirectorySeparator(locations.MusicPath), Path.TrimEndingDirectorySeparator(Shown())));
        foreach (var wrong in new[] { "relative/folder", Path.Combine(temp.Path, "missing") })
        {
            await folder.SetAsync(wrong);
            Assert.True(folder.HasError);
            Assert.Equal((moved, wrong), (Path.TrimEndingDirectorySeparator(locations.MusicPath), folder.Text));
        }
        await folder.SetAsync(string.Empty);
        Assert.False(folder.HasError);
        Assert.Equal((music, music), (locations.MusicPath, Shown()));
    }

    [AvaloniaFact]
    public async Task QuickChangesAreSavedOnceInTheBackgroundAndAFailureIsShown()
    {
        using var temp = new TemporaryDirectory();
        var storage = new SettingsService(temp.Path);
        var locations = new ExplorerLocations();
        var window = Window(new ExplorerFixture(), locations, storage);
        var config = Path.Combine(temp.Path, "config.json");
        storage.Flush();
        File.Delete(config);
        for (var count = 0; count < 5; count++) window.ToggleShowDotFiles();
        Assert.False(File.Exists(config));
        for (var wait = 0; wait < 100 && !File.Exists(config); wait++) await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.True(new SettingsService(temp.Path).Load(new ExplorerLocations()).ShowDotFiles);

        File.Delete(config);
        Directory.CreateDirectory(config);
        window.ToggleShowDotFiles();
        storage.Flush();
        Dispatcher.UIThread.RunJobs();
        Assert.StartsWith("Could not save explorer settings", window.LeftBrowser.StatusMessage);
    }
}
