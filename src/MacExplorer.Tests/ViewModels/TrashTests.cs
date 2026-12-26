using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Dialogs;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.ViewModels;

public sealed class TrashTests : IDisposable
{
    private readonly TemporaryDirectory _temp = new();
    private readonly ExplorerFixture _fixture = new();
    private readonly Mock<IExplorerDialogService> _dialogs = new();
    private readonly string _trashPath;
    private readonly string _drivePath;
    private TrashService _trash;

    public TrashTests()
    {
        _trashPath = _temp.Folder(".Trash");
        _drivePath = _temp.Folder("drive/.Trashes/501");
        _trash = NewService();
    }

    public void Dispose() => _temp.Dispose();
    private TrashService NewService() => new(_trashPath, Path.Combine(_temp.Path, "data", "trash.json"), () => [_drivePath, "/nowhere"]);

    private async Task<FileBrowserViewModel> OpenAsync(string? path = null)
    {
        var files = new FileSystemService();
        var browser = new FileBrowserViewModel(files, _fixture.Clipboard.Object, _fixture.Search.Object, new UndoRedoService(files), trash: _trash);
        browser.ConfigureDialogs(_dialogs.Object);
        await browser.NavigateToAsync(path ?? _trashPath);
        return browser;
    }

    private string Trash(string original, string? name = null)
    {
        var target = Path.Combine(_trashPath, name ?? Path.GetFileName(original));
        if (Directory.Exists(original)) Directory.Move(original, target);
        else File.Move(original, target);
        _trash.Record(original, target);
        return target;
    }

    [Fact]
    public async Task ListsTheTrashOfEveryDriveWithKnownOriginalLocations()
    {
        Trash(_temp.File("known.txt"));
        File.WriteAllText(Path.Combine(_trashPath, "unknown.txt"), "x");
        File.WriteAllText(Path.Combine(_drivePath, "external.txt"), "x");
        var browser = await OpenAsync();

        Assert.True(browser.IsTrash);
        Assert.True(browser.ShowsLocation);
        Assert.Equal(["external.txt", "known.txt", "unknown.txt"], browser.Files.Select(file => file.Name).Order());
        Assert.Equal(_temp.Path, browser.Files.Single(file => file.Name == "known.txt").Location);
        Assert.Equal(string.Empty, browser.Files.Single(file => file.Name == "unknown.txt").Location);
    }

    [Fact]
    public async Task PutBackWorksAfterARestartAndRecreatesTheFolder()
    {
        var folder = _temp.Folder("gone");
        var original = Path.Combine(folder, "a.txt");
        File.WriteAllText(original, "content");
        var trashed = Trash(original, "a 10.30.txt");
        Directory.Delete(folder);
        _trash = NewService();
        var browser = await OpenAsync();
        browser.SetSelectedItems(browser.Files);
        Assert.True(browser.CanPutBack);

        await browser.PutBackAsync([trashed]);

        Assert.Equal("content", File.ReadAllText(original));
        Assert.Empty(browser.Files);
        await browser.UndoCommand.ExecuteAsync(null);
        Assert.True(File.Exists(trashed));
        Assert.Equal(original, _trash.OriginalOf(trashed));
    }

    [Theory]
    [InlineData(PasteConflictAction.KeepBoth)]
    [InlineData(PasteConflictAction.Skip)]
    [InlineData(PasteConflictAction.Cancel)]
    public async Task PutBackAsksWhenTheNameIsTaken(PasteConflictAction answer)
    {
        var original = _temp.File("a.txt", "old");
        var trashed = Trash(original);
        File.WriteAllText(original, "new");
        _dialogs.Setup(x => x.ResolveConflictAsync(It.IsAny<PasteConflict>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PasteConflictDecision(answer));
        var browser = await OpenAsync();

        await browser.PutBackAsync([trashed]);

        _dialogs.Verify(x => x.ResolveConflictAsync(It.IsAny<PasteConflict>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal("new", File.ReadAllText(original));
        Assert.Equal(answer != PasteConflictAction.KeepBoth, File.Exists(trashed));
        Assert.Equal(answer == PasteConflictAction.KeepBoth, File.Exists(Path.Combine(_temp.Path, "a 1.txt")));
    }

    [Fact]
    public async Task AnItemOfUnknownOriginStaysAndIsExplained()
    {
        var path = Path.Combine(_trashPath, "unknown.txt");
        File.WriteAllText(path, "x");
        var browser = await OpenAsync();
        browser.SetSelectedItems(browser.Files);
        Assert.False(browser.CanPutBack);
        await browser.PutBackAsync([path]);
        Assert.True(File.Exists(path));
        Assert.Contains("does not know where it was", browser.StatusMessage);
    }

    [Fact]
    public void AnotherItemWithTheSameTrashNameHasNoKnownOrigin()
    {
        var trashed = Trash(_temp.File("a.txt"));
        File.Delete(trashed);
        File.WriteAllText(trashed, "other");
        File.SetCreationTimeUtc(trashed, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Null(_trash.OriginalOf(trashed));
    }

    [Fact]
    public async Task ItemsInATrashedFolderKnowTheirOrigin()
    {
        var folder = _temp.Folder("folder");
        File.WriteAllText(Path.Combine(folder, "inner.txt"), "x");
        var trashed = Trash(folder);
        var browser = await OpenAsync(trashed);
        Assert.True(browser.IsInTrash);
        Assert.False(browser.IsTrash);
        await browser.PutBackAsync([Path.Combine(trashed, "inner.txt")]);
        Assert.True(File.Exists(Path.Combine(folder, "inner.txt")));
    }

    [Fact]
    public async Task NothingCanBeAddedOrRenamedInTheTrash()
    {
        var outside = _temp.File("outside.txt");
        var trashed = Trash(_temp.File("a.txt"));
        await _fixture.Clipboard.Object.CopyAsync([outside]);
        var browser = await OpenAsync();
        browser.SetSelectedItems(browser.Files);

        Assert.False(browser.CanPaste);
        Assert.False(browser.CanRename);
        Assert.False(browser.CanCreate);
        Assert.False(browser.CreateFolderCommand.CanExecute("x"));
        Assert.True(browser.CanOperateOnSelection);
        Assert.Throws<InvalidOperationException>(() => { _ = browser.RenameItemAsync(trashed, "b.txt"); });
        Assert.Throws<InvalidOperationException>(() => { _ = browser.CreateFolderInAsync(_trashPath, "x"); });
        await Assert.ThrowsAsync<InvalidOperationException>(() => browser.TransferPathsAsync([outside], _trashPath, true));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public async Task EmptyTrashDeletesEveryItemButNothingElse()
    {
        var target = _temp.Folder("linked");
        File.WriteAllText(Path.Combine(target, "keep.txt"), "x");
        Directory.CreateSymbolicLink(Path.Combine(_trashPath, "link"), target);
        var locked = Directory.CreateDirectory(Path.Combine(_trashPath, "read-only")).FullName;
        File.WriteAllText(Path.Combine(locked, "inner.txt"), "x");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        File.WriteAllText(Path.Combine(_trashPath, ".hidden"), "x");
        File.WriteAllText(Path.Combine(_drivePath, "external.txt"), "x");
        var browser = await OpenAsync();

        var paths = await browser.ListTrashAsync();
        Assert.Equal(4, paths.Count);
        await browser.EmptyTrashAsync(paths);

        Assert.Empty(Directory.EnumerateFileSystemEntries(_trashPath));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_drivePath));
        Assert.True(File.Exists(Path.Combine(target, "keep.txt")));
        Assert.Empty(browser.Files);
        await Assert.ThrowsAsync<InvalidOperationException>(() => browser.EmptyTrashAsync([target]));
    }

    private MainWindowViewModel Window(FileBrowserViewModel left, FileBrowserViewModel right, IExternalAppService? apps = null) =>
        new(left, new SidebarViewModel(new ExplorerLocations(), trash: _trash), new DualPaneService(), left, right,
            dialogs: _dialogs.Object, locations: new ExplorerLocations(), externalApps: apps);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyTrashAlwaysAsksFirst(bool confirmed)
    {
        File.WriteAllText(Path.Combine(_trashPath, "a.txt"), "x");
        var left = await OpenAsync();
        var vm = Window(left, await OpenAsync(_temp.Path));
        _dialogs.Setup(x => x.ConfirmEmptyTrashAsync(1)).ReturnsAsync(confirmed);
        await vm.EmptyTrashCommand.ExecuteAsync(null);
        _dialogs.Verify(x => x.ConfirmEmptyTrashAsync(1), Times.Once);
        Assert.Equal(!confirmed, File.Exists(Path.Combine(_trashPath, "a.txt")));
    }

    [Fact]
    public async Task TheSidebarOpensTheTrash()
    {
        var left = await OpenAsync(_temp.Path);
        var vm = Window(left, await OpenAsync(_temp.Path));
        var item = vm.SidebarViewModel.Items.Last(entry => !entry.IsUserAdded);
        Assert.Equal((SidebarItemType.Trash, "Trash"), (item.ItemType, item.Name));
        await vm.ActivateSidebarItemCommand.ExecuteAsync(item);
        Assert.True(left.IsTrash);
        Assert.Same(item, vm.SelectedSidebarItem);
        Assert.Equal("Trash", vm.ActiveTab.Title);
    }

    [Fact]
    public async Task AProtectedTrashIsExplained()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root") return;
        var left = await OpenAsync(_temp.Path);
        var apps = new Mock<IExternalAppService>();
        var vm = Window(left, await OpenAsync(_temp.Path), apps.Object);
        _dialogs.Setup(x => x.ExplainTrashAccessAsync()).ReturnsAsync(TrashAccessChoice.OpenSettings);
        File.SetUnixFileMode(_trashPath, UnixFileMode.None);
        try
        {
            await vm.ActivateSidebarItemCommand.ExecuteAsync(vm.SidebarViewModel.Items.Single(item => item.ItemType == SidebarItemType.Trash));
            apps.Verify(x => x.OpenFullDiskAccessSettings(), Times.Once);
            Assert.Equal(_temp.Path, left.CurrentPath);
        }
        finally { File.SetUnixFileMode(_trashPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
    }
}
