using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless.XUnit;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.ViewModels;

public sealed class FolderViewTests
{
    private static MainWindowViewModel Window(ExplorerFixture fixture, ExplorerLocations locations, SettingsService? settings = null)
    {
        var left = fixture.Browser();
        return new MainWindowViewModel(left, new SidebarViewModel(locations), Mock.Of<IDualPaneService>(), left, fixture.Browser(),
            locations: locations, browserFactory: fixture.Browser, settingsService: settings);
    }

    [AvaloniaFact]
    public async Task AFolderKeepsItsOwnViewAndOthersKeepTheDefault()
    {
        using var temp = new TemporaryDirectory();
        var fixture = new ExplorerFixture();
        var settings = new SettingsService(temp.Path);
        var vm = Window(fixture, new ExplorerLocations(), settings);
        var (photos, other) = (fixture.Folder("photos"), fixture.Folder("other"));
        await vm.LeftBrowser.NavigateToAsync(photos);
        vm.ViewModeIndex = 2;
        vm.LeftBrowser.SortDescending = true;
        vm.LeftBrowser.SortColumn = ExplorerColumnCatalog.DateModified;
        vm.ToggleColumn(ExplorerColumnCatalog.Path);
        await vm.LeftBrowser.NavigateToAsync(other);
        Assert.Equal((0, ExplorerColumnCatalog.Name, false), (vm.ViewModeIndex, vm.LeftBrowser.SortColumn, vm.LeftBrowser.SortDescending));
        Assert.Equal(ExplorerColumnCatalog.Defaults, vm.VisibleColumns);
        Assert.False(vm.HasOwnView);

        var next = Window(fixture, settings.Load(new ExplorerLocations()).WithFallbacks(new ExplorerLocations()));
        await next.LeftBrowser.NavigateToAsync(photos);
        Assert.Equal((2, ExplorerColumnCatalog.DateModified, true), (next.ViewModeIndex, next.LeftBrowser.SortColumn, next.LeftBrowser.SortDescending));
        Assert.Contains(ExplorerColumnCatalog.Path, next.VisibleColumns);
        next.ResetFolderView();
        Assert.Equal(0, next.ViewModeIndex);
        Assert.False(next.HasOwnView);
    }

    [AvaloniaFact]
    public async Task UseAsDefaultChangesOpenFoldersWithoutTheirOwnView()
    {
        var fixture = new ExplorerFixture();
        var locations = new ExplorerLocations();
        var (first, second) = (Window(fixture, locations), Window(fixture, locations));
        await first.LeftBrowser.NavigateToAsync(fixture.Folder("a"));
        await second.LeftBrowser.NavigateToAsync(fixture.Folder("b"));
        first.ViewModeIndex = 1;
        Assert.Equal(0, second.ViewModeIndex);
        first.UseViewAsDefault();
        Assert.Equal((1, 1), (first.ViewModeIndex, second.ViewModeIndex));
        Assert.Empty(locations.FolderViews);
    }

    [AvaloniaFact]
    public async Task SortingSearchResultsByLocationIsNotRemembered()
    {
        var fixture = new ExplorerFixture();
        fixture.Search.Setup(x => x.SearchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<System.Threading.CancellationToken>(),
            It.IsAny<System.IProgress<System.Collections.Generic.IReadOnlyList<object>>?>())).ReturnsAsync(new object[] { fixture.File("a/found.txt") });
        var locations = new ExplorerLocations();
        var vm = Window(fixture, locations);
        await vm.LeftBrowser.NavigateToAsync(fixture.Folder("a"));
        vm.LeftBrowser.SearchQuery = "found";
        for (var i = 0; i < 500 && !vm.LeftBrowser.IsShowingSearchResults; i++) await Task.Delay(10);
        Assert.True(vm.LeftBrowser.IsShowingSearchResults);
        vm.LeftBrowser.SortColumn = ExplorerColumnCatalog.Location;
        await vm.LeftBrowser.NavigateToAsync(fixture.Folder("b"));
        Assert.Equal(ExplorerColumnCatalog.Name, vm.LeftBrowser.SortColumn);
        Assert.Empty(locations.FolderViews);
    }

    [Fact]
    public void OnlyTheLastFoldersAreKept()
    {
        var locations = new ExplorerLocations();
        for (var i = 0; i <= ExplorerLocations.MaxFolderViews; i++) locations.SetView(new FolderView { Path = $"/folder{i}", ViewModeIndex = 1 });
        Assert.Equal(ExplorerLocations.MaxFolderViews, locations.FolderViews.Count);
        Assert.False(locations.HasOwnView("/folder0"));
        Assert.True(locations.HasOwnView("/folder1"));
    }

    [Fact]
    public void ADamagedValueFallsBackWithoutLosingTheOthers()
    {
        using var temp = new TemporaryDirectory();
        File.WriteAllText(Path.Combine(temp.Path, "config.json"), """
            { "ThemeId": "dark", "Window": { "Width": "wide" }, "SidebarWidth": 9000, "PaneSplit": -1,
              "FolderViews": [ null, { "Path": "relative" }, { "Path": "/a", "ViewModeIndex": 7 }, { "Path": "/b", "ViewModeIndex": 1, "SortColumn": "Bad" }, { "Path": "/c", "ViewModeIndex": 1 } ],
              "ColumnLayout": [ null, { "Id": "Unknown", "Width": 50 }, { "Id": "Name", "Width": -4 }, { "Id": "Size", "Width": 120 } ] }
            """);
        var loaded = new SettingsService(temp.Path).Load(new ExplorerLocations()).WithFallbacks(new ExplorerLocations());
        Assert.Equal("dark", loaded.ThemeId);
        Assert.Null(loaded.Window);
        Assert.Null(loaded.SidebarWidth);
        Assert.Null(loaded.PaneSplit);
        Assert.Equal("/c", Assert.Single(loaded.FolderViews).Path);
        Assert.Equal("Size", Assert.Single(loaded.ColumnLayout).Id);
    }

    private static readonly (PixelRect, double)[] TwoScreens = [(new PixelRect(0, 25, 1920, 1055), 1), (new PixelRect(1920, 0, 2560, 1440), 1)];

    [Theory]
    [InlineData(100, 100, true)]
    [InlineData(2500, 200, true)]
    [InlineData(-1150, 100, true)]
    [InlineData(-1250, 100, false)]
    [InlineData(100, 0, false)]
    [InlineData(100, 1070, false)]
    [InlineData(5000, 100, false)]
    public void AWindowReturnsOnlyWhereItsTitleBarCanBeReached(int x, int y, bool reachable)
    {
        var layout = new WindowLayout { X = x, Y = y, Width = 1280, Height = 820 };
        var (position, size) = layout.Fit(TwoScreens, new Size(960, 540));
        Assert.Equal(reachable ? new PixelPoint(x, y) : null, position);
        Assert.Equal(new Size(1280, 820), size);
    }

    [Fact]
    public void AWindowFromALargerScreenIsMadeToFit()
    {
        var (position, size) = new WindowLayout { X = 3000, Y = 100, Width = 2500, Height = double.NaN }.Fit([TwoScreens[0]], new Size(960, 540));
        Assert.Null(position);
        Assert.Equal(new Size(1920, 540), size);
    }
}
