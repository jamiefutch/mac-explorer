using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MacExplorer.Dialogs;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.ViewModels;

public sealed class OpenRequestTests : IDisposable
{
    private readonly TemporaryDirectory _temp = new();
    private readonly Mock<IExplorerDialogService> _dialogs = new();
    public void Dispose() => _temp.Dispose();

    private MainWindowViewModel Window(ExplorerLocations locations)
    {
        var files = new FileSystemService();
        var fixture = new ExplorerFixture();
        FileBrowserViewModel Browser() => new(files, fixture.Clipboard.Object, fixture.Search.Object, new UndoRedoService(files));
        var left = Browser();
        return new MainWindowViewModel(left, new SidebarViewModel(locations), new DualPaneService(), left, Browser(),
            dialogs: _dialogs.Object, locations: locations, browserFactory: Browser);
    }

    [Fact]
    public async Task RestoredTabsAreKeptAndTheRequestedFolderBecomesActive()
    {
        var saved = new[] { _temp.Folder("one"), _temp.Folder("two") };
        var requested = _temp.Folder("requested");
        var locations = new ExplorerLocations { RestoreSession = true };
        foreach (var path in saved) locations.SessionTabs.Add(new SessionTab { LeftPath = path, RightPath = path });
        var vm = Window(locations);

        var opening = vm.OpenPathsAsync([requested]);
        Assert.False(opening.IsCompleted);
        await vm.InitializeAsync();
        await opening;

        Assert.Equal([.. saved, requested], vm.Tabs.Select(tab => tab.LeftBrowser.CurrentPath));
        Assert.Equal(requested, vm.ActiveBrowser.CurrentPath);
    }

    [Fact]
    public async Task EachFolderGetsATabAndAFileIsSelected()
    {
        var folder = _temp.Folder("folder");
        var file = _temp.File("file.txt");
        var vm = Window(new ExplorerLocations { InitialLeftPath = _temp.Path });
        await vm.InitializeAsync();
        await vm.OpenPathsAsync([folder, file, Path.Combine(_temp.Path, "missing")]);

        Assert.Equal([_temp.Path, folder, _temp.Path], vm.Tabs.Select(tab => tab.LeftBrowser.CurrentPath));
        Assert.Equal(file, vm.ActiveBrowser.SelectedFile?.Path);
        _dialogs.Verify(x => x.ShowMessageAsync("Could not open", It.Is<string>(text => text.Contains("missing"))), Times.Once);
    }

    [Fact]
    public void OptionsAreNotPaths() =>
        Assert.Equal([Path.GetFullPath("folder")], OpenRequestService.PathsFrom(["--dual-pane", "folder", "", "-psn_0_1"]));

    [Fact]
    public async Task AnArgumentThatMacOsReportsAgainOpensOnce()
    {
        var opened = new List<string>();
        var service = new OpenRequestService(paths => { opened.AddRange(paths); return Task.CompletedTask; });
        await service.OpenStartPathsAsync(["/a"]);
        await service.OpenActivatedAsync(["/a/", "/b/"]);
        await service.OpenActivatedAsync(["/a"]);
        Assert.Equal(["/a", "/b", "/a"], opened);
    }

    [Fact]
    public async Task AFailedRequestDoesNotBlockTheNext()
    {
        var calls = 0;
        var service = new OpenRequestService(_ => ++calls == 1 ? throw new IOException("failed") : Task.CompletedTask);
        await service.OpenActivatedAsync(["/a"]);
        await service.OpenActivatedAsync(["/b"]);
        Assert.Equal(2, calls);
    }
}
