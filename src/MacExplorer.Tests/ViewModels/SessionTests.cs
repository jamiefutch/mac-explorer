using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using MacExplorer.Dialogs;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.ViewModels;

public class SessionTests
{
    private static MainWindowViewModel Launch(TemporaryDirectory temp, IExplorerDialogService? dialogs = null)
    {
        var defaults = ExplorerLocations.CreateDefault();
        defaults.InitialLeftPath = defaults.InitialRightPath = temp.Path;
        var settings = new SettingsService(Path.Combine(temp.Path, "config"));
        var fileSystem = new FileSystemService();
        var undo = new UndoRedoService(fileSystem);
        FileBrowserViewModel Create() => new(fileSystem, new ClipboardService(fileSystem), new SearchService(fileSystem), undo);
        var left = Create();
        var locations = settings.Load(defaults).WithFallbacks(defaults);
        return new MainWindowViewModel(left, new SidebarViewModel(locations), new DualPaneService(locations), left, Create(),
            locations: locations, browserFactory: Create, settingsService: settings, dialogs: dialogs);
    }

    [AvaloniaFact]
    public async Task RestoresTabsActiveTabAndSortButSkipsMissingFolders()
    {
        using var temp = new TemporaryDirectory();
        var (a, b, gone) = (temp.Folder("a"), temp.Folder("b"), temp.Folder("gone"));
        var vm = Launch(temp);
        await vm.InitializeAsync();
        await vm.LeftBrowser.NavigateToAsync(a);
        await vm.NewTabCommand.ExecuteAsync(null);
        await vm.LeftBrowser.NavigateToAsync(gone);
        await vm.NewTabCommand.ExecuteAsync(null);
        await vm.LeftBrowser.NavigateToAsync(b);
        vm.LeftBrowser.SortColumn = ExplorerColumnCatalog.Size;
        vm.LeftBrowser.SortDescending = true;
        vm.UseViewAsDefault();
        vm.SaveSession();
        vm.Dispose();
        Directory.Delete(gone);

        var next = Launch(temp);
        await next.InitializeAsync();
        Assert.Equal(new[] { a, b }, next.Tabs.Select(tab => tab.LeftBrowser.CurrentPath));
        Assert.Equal(b, next.LeftBrowser.CurrentPath);
        Assert.All(next.Tabs, tab => Assert.Equal((ExplorerColumnCatalog.Size, true), (tab.LeftBrowser.SortColumn, tab.LeftBrowser.SortDescending)));

        // A second window starts from the current folder, not from the saved session.
        var window = next.CreateNewWindowViewModel();
        await window.InitializeAsync();
        Assert.Equal(b, Assert.Single(window.Tabs).LeftBrowser.CurrentPath);
    }

    [AvaloniaFact]
    public async Task FallsBackToTheInitialFolderWhenRestoreIsOffOrNothingSurvives()
    {
        using var temp = new TemporaryDirectory();
        var folder = temp.Folder("a");
        var vm = Launch(temp);
        await vm.LeftBrowser.NavigateToAsync(folder);
        vm.ToggleRestoreSession();
        vm.SaveSession();
        var off = Launch(temp);
        await off.InitializeAsync();
        Assert.Equal(temp.Path, off.LeftBrowser.CurrentPath);

        off.ToggleRestoreSession();
        Directory.Delete(folder);
        var missing = Launch(temp);
        await missing.InitializeAsync();
        Assert.Equal(temp.Path, missing.LeftBrowser.CurrentPath);
    }

    [AvaloniaFact]
    public async Task RecentFoldersAreRememberedOfferedAndClearable()
    {
        using var temp = new TemporaryDirectory();
        var (a, b) = (temp.Folder("a"), temp.Folder("b"));
        var first = Launch(temp);
        await first.LeftBrowser.NavigateToAsync(a);
        await first.LeftBrowser.NavigateToAsync(b);
        await first.LeftBrowser.NavigateToAsync(a);
        first.SaveSession();

        var dialogs = new Mock<IExplorerDialogService>();
        IReadOnlyList<string> offered = Array.Empty<string>();
        Action clear = () => { };
        dialogs.Setup(x => x.PickFolderAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<Action>()))
            .Returns((IReadOnlyList<string> folders, Action clearRecent) => { offered = folders; clear = clearRecent; return Task.FromResult<string?>(b); });
        var next = Launch(temp, dialogs.Object);
        await next.InitializeAsync();
        await next.QuickJumpCommand.ExecuteAsync(null);
        Assert.Equal(b, offered[0]);
        Assert.DoesNotContain(a, offered);
        Assert.Equal(b, next.LeftBrowser.CurrentPath);
        clear();
        next.Dispose();
        next = Launch(temp, dialogs.Object);
        await next.QuickJumpCommand.ExecuteAsync(null);
        Assert.DoesNotContain(b, offered);
    }

    [Fact]
    public void RecentFoldersStayUniqueAndBounded()
    {
        var locations = new ExplorerLocations();
        for (var i = 0; i < 40; i++) locations.AddRecentFolder($"/f{i}");
        locations.AddRecentFolder("/f20");
        Assert.Equal(ExplorerLocations.MaxRecentFolders, locations.RecentFolders.Count);
        Assert.Equal("/f20", locations.RecentFolders[0]);
        Assert.Single(locations.RecentFolders, "/f20");
        Assert.Equal(new[] { "/x/alpha", "/alpha/y" }, ExplorerDialogService.MatchFolders(new[] { "/alpha/y", "/b", "/x/alpha" }, "ALPH"));
    }
}
