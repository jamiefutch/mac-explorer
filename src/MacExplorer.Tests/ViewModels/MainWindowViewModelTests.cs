using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using MacExplorer.Dialogs;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.ViewModels;

public class MainWindowViewModelTests
{
    [AvaloniaFact]
    public void ColumnVisibilityDefaultsTogglesResetsAndSynchronizesAcrossWindows()
    {
        var f = new ExplorerFixture();
        var locations = new ExplorerLocations();
        var left = f.Browser();
        var first = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(),
            left, f.Browser(), locations: locations);
        var secondLeft = f.Browser();
        var second = new MainWindowViewModel(secondLeft, new SidebarViewModel(), Mock.Of<IDualPaneService>(),
            secondLeft, f.Browser(), locations: locations);
        try
        {
            Assert.Equal(new[] { "Name", "DateModified", "Type", "Size" }, first.VisibleColumns);
            first.ToggleColumn(ExplorerColumnCatalog.Path);
            Assert.Contains(ExplorerColumnCatalog.Path, second.VisibleColumns);
            first.ToggleColumn(ExplorerColumnCatalog.Name);
            Assert.Contains(ExplorerColumnCatalog.Name, first.VisibleColumns);

            first.ResetColumns();

            Assert.Equal(ExplorerColumnCatalog.Defaults, first.VisibleColumns);
            Assert.Equal(ExplorerColumnCatalog.Defaults, locations.VisibleColumns);
            Assert.Equal(ExplorerColumnCatalog.Defaults, second.VisibleColumns);
        }
        finally
        {
            first.Dispose();
            second.Dispose();
        }
    }

    [AvaloniaFact]
    public void InvalidSavedColumnSelectionFallsBackToCurrentDefaults()
    {
        var defaults = ExplorerLocations.CreateDefault();
        var locations = new ExplorerLocations { VisibleColumns = new List<string> { "unknown" } };

        var loaded = locations.WithFallbacks(defaults);

        Assert.Equal(ExplorerColumnCatalog.Defaults, loaded.VisibleColumns);
    }

    [AvaloniaFact]
    public void SavedColumnSelectionRoundTripsThroughSettingsJson()
    {
        var settings = new ExplorerLocations { VisibleColumns = new List<string> { "Name", "Path", "Attributes" } };

        var loaded = JsonSerializer.Deserialize<ExplorerLocations>(JsonSerializer.Serialize(settings));

        Assert.Equal(settings.VisibleColumns, loaded?.VisibleColumns);
    }

    [AvaloniaFact]
    public async Task TabsPreservePaneStateAndCloseWithoutRemovingTheLastTab()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(),
            left, f.Browser(), browserFactory: f.Browser);
        await left.NavigateToAsync(f.Root);

        await vm.NewTabCommand.ExecuteAsync(null);
        Assert.Equal(2, vm.Tabs.Count);
        Assert.Same(vm.Tabs[1].LeftBrowser, vm.ActiveBrowser);
        Assert.Equal(f.Root, vm.ActiveBrowser.CurrentPath);
        Assert.True(vm.CloseActiveTab());
        Assert.Single(vm.Tabs);
        Assert.False(vm.CloseActiveTab());
        var closeRequested = false;
        vm.CloseWindowRequested += (_, _) => closeRequested = true;
        vm.CloseTabCommand.Execute(vm.Tabs[0]);
        Assert.True(closeRequested);
    }

    [AvaloniaFact]
    public async Task NewWindowStartsAtTheActiveFolder()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(),
            left, f.Browser(), browserFactory: f.Browser);
        var currentFolder = f.Folder("current-folder");
        await left.NavigateToAsync(currentFolder);

        var newWindow = vm.CreateNewWindowViewModel();
        await newWindow.InitializeAsync();

        Assert.Equal(currentFolder, newWindow.LeftBrowser.CurrentPath);
        newWindow.Dispose();
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task ConfiguredLocationsDriveSidebarPaneDefaultsAndInitialHomeNavigation()
    {
        var f = new ExplorerFixture();
        using var cloudDrive = new TemporaryDirectory();
        var roots = new ExplorerLocations
        {
            HomePath = f.Root,
            DesktopPath = f.Folder("desktop"),
            DocumentsPath = f.Folder("documents"),
            DownloadsPath = f.Folder("downloads"),
            PicturesPath = f.Folder("pictures"),
            MusicPath = f.Folder("music"),
            VideosPath = f.Folder("videos"),
            ICloudDrivePath = cloudDrive.Path,
            InitialLeftPath = f.Folder("initial-left"),
            InitialRightPath = f.Folder("initial-right")
        };
        var sidebar = new SidebarViewModel(roots);
        Assert.Equal(roots.HomePath, Assert.Single(sidebar.Items, item => item.Name == "Home").Path);
        Assert.Equal(roots.DownloadsPath, Assert.Single(sidebar.Items, item => item.Name == "Downloads").Path);
        var cloudItem = Assert.Single(sidebar.Items, item => item.Name == "iCloud Drive");
        Assert.Equal(SidebarItemType.Cloud, cloudItem.ItemType);
        Assert.Equal(cloudDrive.Path, cloudItem.Path);

        var dualPane = new DualPaneService(roots);
        Assert.Equal(roots.InitialLeftPath, dualPane.LeftPath);
        Assert.Equal(roots.InitialRightPath, dualPane.RightPath);

        var left = f.Browser();
        var vm = new MainWindowViewModel(left, sidebar, dualPane, left, f.Browser(), locations: roots);
        await vm.InitializeAsync();
        Assert.Equal(roots.InitialLeftPath, left.CurrentPath);
        await vm.ToggleDualPaneCommand.ExecuteAsync(null);
        Assert.Equal(roots.InitialRightPath, vm.RightBrowser.CurrentPath);
        vm.ActivateBrowser(vm.RightBrowser);
        await vm.ActivateSidebarItemCommand.ExecuteAsync(cloudItem);
        Assert.Equal(cloudDrive.Path, vm.RightBrowser.CurrentPath);
        Assert.Equal(cloudItem, vm.SelectedSidebarItem);
    }

    [AvaloniaFact]
    public async Task OpeningFileDispatchesExactPathToShellButFolderNavigatesOnly()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var right = f.Browser();
        var shell = new Mock<IShellOpenService>();
        shell.Setup(x => x.OpenAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right, shell.Object);
        await left.NavigateToAsync(f.Root);
        var file = f.File("spaces and 'quotes'.txt");
        await vm.OpenItemAsync(left, file);
        shell.Verify(x => x.OpenAsync(file.Path), Times.Once);
        Assert.Equal(f.Root, left.CurrentPath);
        var folder = new DirectoryItem(f.Folder("child"));
        await vm.OpenItemAsync(left, folder);
        Assert.Equal(folder.Path, left.CurrentPath);
        shell.Verify(x => x.OpenAsync(It.IsAny<string>()), Times.Once);
        // An invisible right pane is not allowed to dispatch an open.
        await vm.OpenItemAsync(right, file);
        shell.Verify(x => x.OpenAsync(It.IsAny<string>()), Times.Once);
    }

    [AvaloniaFact]
    public async Task ShellFailureIsReportedWithoutChangingFolder()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var shell = new Mock<IShellOpenService>();
        shell.Setup(x => x.OpenAsync(It.IsAny<string>())).ThrowsAsync(new IOException("no association"));
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, f.Browser(), shell.Object);
        await left.NavigateToAsync(f.Root);
        await vm.OpenItemAsync(left, f.File("unknown.xyz"));
        Assert.Equal(f.Root, left.CurrentPath);
        Assert.Contains("no association", left.StatusMessage);
    }

    [AvaloniaFact]
    public async Task DeleteMovesSelectedItemsToTrashAndMakesReturnedTrashPathUndoable()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var right = f.Browser();
        var dialogs = new Mock<IExplorerDialogService>();
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right, dialogs: dialogs.Object);
        await left.NavigateToAsync(f.Root);
        var selected = f.File("selected.txt");
        var trashed = Path.Combine(Path.GetTempPath(), "Trash", selected.Name);
        f.FileSystem.Setup(x => x.MoveToTrashAsync(selected.Path)).ReturnsAsync(trashed);
        left.SetSelectedItems(new[] { selected });
        await vm.DeleteCommand.ExecuteAsync(null);
        f.FileSystem.Verify(x => x.MoveToTrashAsync(selected.Path), Times.Once);
        f.FileSystem.Verify(x => x.DeleteAsync(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        Assert.True(left.UndoCommand.CanExecute(null));
        f.FileSystem.Setup(x => x.MoveAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IProgress<TransferProgress>?>(), It.IsAny<System.Threading.CancellationToken>())).Returns(Task.CompletedTask);
        await left.UndoCommand.ExecuteAsync(null);
        f.FileSystem.Verify(x => x.MoveAsync(trashed, selected.Path, It.IsAny<IProgress<TransferProgress>?>(), It.IsAny<System.Threading.CancellationToken>()), Times.Once);
        Assert.False(left.UndoCommand.CanExecute(null));
        Assert.True(left.RedoCommand.CanExecute(null));
        await left.RedoCommand.ExecuteAsync(null);
        f.FileSystem.Verify(x => x.MoveToTrashAsync(selected.Path), Times.Exactly(2));
    }

    [AvaloniaFact]
    public async Task DeleteDoesNotOfferUndoWhenSystemTrashDoesNotReturnAPath()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, f.Browser(),
            dialogs: new Mock<IExplorerDialogService>().Object);
        await left.NavigateToAsync(f.Root);
        left.SetSelectedItems(new[] { f.File("no-undo.txt") });
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.False(left.UndoCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task PermanentDeleteRequiresConfirmation()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var dialogs = new Mock<IExplorerDialogService>();
        dialogs.Setup(x => x.ConfirmPermanentDeleteAsync(It.IsAny<IReadOnlyList<string>>())).ReturnsAsync(false);
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, f.Browser(),
            dialogs: dialogs.Object);
        await left.NavigateToAsync(f.Root);
        var selected = f.File("confirm.txt");
        left.SetSelectedItems(new[] { selected });

        await vm.PermanentlyDeleteCommand.ExecuteAsync(null);
        dialogs.Verify(x => x.ConfirmPermanentDeleteAsync(It.Is<IReadOnlyList<string>>(paths =>
            paths.Count == 1 && paths[0] == selected.Path)), Times.Once);
        f.FileSystem.Verify(x => x.DeleteAsync(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);

        dialogs.Setup(x => x.ConfirmPermanentDeleteAsync(It.IsAny<IReadOnlyList<string>>())).ReturnsAsync(true);
        f.FileSystem.Setup(x => x.DeleteAsync(selected.Path, true)).Returns(Task.CompletedTask);
        await vm.PermanentlyDeleteCommand.ExecuteAsync(null);
        f.FileSystem.Verify(x => x.DeleteAsync(selected.Path, true), Times.Once);
    }

    [AvaloniaFact]
    public async Task NameDialogCallbackKeepsOriginalPaneAndPathWhenActivePaneChanges()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var right = f.Browser();
        var dialogs = new Mock<IExplorerDialogService>();
        Func<string, Task>? apply = null;
        var closed = new TaskCompletionSource<bool>();
        dialogs.Setup(x => x.EditNameAsync("Rename", "original.txt", "Rename", It.IsAny<Func<string, Task>>()))
            .Returns((string title, string initial, string label, Func<string, Task> callback) => { apply = callback; return closed.Task; });
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right, dialogs: dialogs.Object);
        await left.NavigateToAsync(f.Root);
        await right.NavigateToAsync(f.Folder("right"));
        vm.IsDualPaneVisible = true;
        var original = f.File("original.txt");
        left.SetSelectedItems(new[] { original });
        f.FileSystem.Setup(x => x.RenameAsync(original.Path, "renamed.txt")).Returns(Task.CompletedTask);
        var pending = vm.RenameCommand.ExecuteAsync(null);
        Assert.NotNull(apply);
        vm.ActivateBrowser(right);
        await apply!("renamed.txt");
        closed.SetResult(true);
        await pending;
        f.FileSystem.Verify(x => x.RenameAsync(original.Path, "renamed.txt"), Times.Once);
        Assert.Same(right, vm.ActiveBrowser);
    }

    [Fact]
    public async Task ShellOpenRejectsMissingFileWithoutStartingAProcess()
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "not-there.txt");
        await Assert.ThrowsAsync<FileNotFoundException>(() => new ShellOpenService().OpenAsync(missing));
    }

    [Fact]
    public void ToggleShowDotFilesCommandSyncsBetweenBrowsersAndPersists()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var right = f.Browser();
        var locations = new ExplorerLocations { ShowDotFiles = false };
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right, locations: locations);

        Assert.False(vm.ShowDotFiles);
        Assert.False(left.ShowDotFiles);
        Assert.False(right.ShowDotFiles);

        vm.ToggleShowDotFilesCommand.Execute(null);

        Assert.True(vm.ShowDotFiles);
        Assert.True(left.ShowDotFiles);
        Assert.True(right.ShowDotFiles);
        Assert.True(locations.ShowDotFiles);

        vm.ToggleShowDotFilesCommand.Execute(null);

        Assert.False(vm.ShowDotFiles);
        Assert.False(left.ShowDotFiles);
        Assert.False(right.ShowDotFiles);
        Assert.False(locations.ShowDotFiles);
    }

    [Fact]
    public void ToggleShowStatusMessagesCommandPersistsAndUpdatesProperty()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var right = f.Browser();
        var locations = new ExplorerLocations { ShowStatusMessages = true };
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right, locations: locations);

        Assert.True(vm.ShowStatusMessages);
        Assert.True(left.ShowStatusMessages);
        Assert.True(right.ShowStatusMessages);

        vm.ToggleShowStatusMessagesCommand.Execute(null);

        Assert.False(vm.ShowStatusMessages);
        Assert.False(left.ShowStatusMessages);
        Assert.False(right.ShowStatusMessages);
        Assert.False(locations.ShowStatusMessages);

        vm.ToggleShowStatusMessagesCommand.Execute(null);

        Assert.True(vm.ShowStatusMessages);
        Assert.True(left.ShowStatusMessages);
        Assert.True(right.ShowStatusMessages);
        Assert.True(locations.ShowStatusMessages);
    }

    [Fact]
    public void DetachAllTabsAndAdoptTabsTransfersOwnershipWithoutDisposing()
    {
        var f = new ExplorerFixture();
        var targetLeft = f.Browser();
        var targetRight = f.Browser();
        var sourceLeft = f.Browser();
        var sourceRight = f.Browser();

        var targetVm = new MainWindowViewModel(targetLeft, new SidebarViewModel(), Mock.Of<IDualPaneService>(), targetLeft, targetRight);
        var sourceVm = new MainWindowViewModel(sourceLeft, new SidebarViewModel(), Mock.Of<IDualPaneService>(), sourceLeft, sourceRight);

        var originalActive = targetVm.ActiveTab;
        var detached = sourceVm.DetachAllTabs();

        Assert.Single(detached);
        Assert.Empty(sourceVm.Tabs);

        sourceVm.Dispose();

        targetVm.AdoptTabs(detached);

        Assert.Equal(2, targetVm.Tabs.Count);
        Assert.Same(originalActive, targetVm.ActiveTab);
        Assert.False(targetVm.Tabs[1].IsActive);
        Assert.Same(sourceLeft, targetVm.Tabs[1].LeftBrowser);
        Assert.Same(sourceRight, targetVm.Tabs[1].RightBrowser);

        targetVm.Dispose();
    }

    [Fact]
    public async Task HasBusyTabNotifiesWhenInactiveTabChangesBusyState()
    {
        var f = new ExplorerFixture();
        var activeLeft = f.Browser();
        var activeRight = f.Browser();
        var inactiveLeft = f.Browser();
        var inactiveRight = f.Browser();

        var vm = new MainWindowViewModel(activeLeft, new SidebarViewModel(), Mock.Of<IDualPaneService>(), activeLeft, activeRight);
        var inactiveTab = new ExplorerTabViewModel(inactiveLeft, inactiveRight) { IsActive = false };
        vm.AdoptTabs(new[] { inactiveTab });

        var slowPath = f.Folder("slow");
        var completion = new TaskCompletionSource<IEnumerable<object>>();
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(slowPath, It.IsAny<System.Threading.CancellationToken>()))
            .Returns(completion.Task);

        var busyNotifications = 0;
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainWindowViewModel.HasBusyTab))
                busyNotifications++;
        };

        Assert.False(vm.HasBusyTab);

        var nav = inactiveLeft.NavigateToAsync(slowPath);
        Assert.True(vm.HasBusyTab);
        Assert.True(busyNotifications >= 1);

        var afterBusy = busyNotifications;
        completion.SetResult(Array.Empty<object>());
        await nav;
        Assert.False(vm.HasBusyTab);
        Assert.True(busyNotifications > afterBusy);

        vm.Dispose();
    }

    private static readonly string Mounts = Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, "Volumes");
    private static readonly string Usb = Path.Combine(Mounts, "USB");

    private static MainWindowViewModel DriveWindow(ExplorerFixture f, FakeVolumeMonitor monitor,
        IDriveEjector? ejector = null, IExplorerDialogService? dialogs = null)
    {
        var left = f.Browser();
        var locations = new ExplorerLocations();
        return new MainWindowViewModel(left, new SidebarViewModel(locations, monitor), Mock.Of<IDualPaneService>(),
            left, f.Browser(), dialogs: dialogs, locations: locations, browserFactory: f.Browser, driveEjector: ejector);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(condition());
    }

    [AvaloniaFact]
    public async Task ActivatingADriveNavigatesAndSelectsIt()
    {
        var f = new ExplorerFixture();
        var vm = DriveWindow(f, new FakeVolumeMonitor(Usb));
        var drive = Assert.Single(vm.SidebarViewModel.Items, item => item.ItemType == SidebarItemType.Drive);

        await vm.ActivateSidebarItemCommand.ExecuteAsync(drive);

        Assert.Equal(Usb, vm.LeftBrowser.CurrentPath);
        Assert.Same(drive, vm.SelectedSidebarItem);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task EjectMovesEveryPaneOnTheDriveAndSparesOthers()
    {
        var f = new ExplorerFixture();
        // An empty mount directory can linger, so listing the old path would still succeed here.
        var monitor = new FakeVolumeMonitor(Usb, Usb + "2");
        var vm = DriveWindow(f, monitor);
        await vm.LeftBrowser.NavigateToAsync(Usb);
        await vm.RightBrowser.NavigateToAsync(Path.Combine(Usb, "deep", "folder"));
        ExplorerTabViewModel Tab() => new(f.Browser(), f.Browser());
        var affected = Tab();
        var unrelated = Tab();
        vm.AdoptTabs(new[] { affected, unrelated });
        await affected.LeftBrowser.NavigateToAsync(Path.Combine(Usb, "child"));
        await affected.RightBrowser.NavigateToAsync(Usb);
        await unrelated.LeftBrowser.NavigateToAsync(f.Root);
        await unrelated.RightBrowser.NavigateToAsync(Path.Combine(Usb + "2", "child"));
        f.FileSystem.Invocations.Clear();

        monitor.Set(Usb + "2");

        foreach (var browser in new[] { vm.LeftBrowser, vm.RightBrowser, affected.LeftBrowser, affected.RightBrowser })
        {
            Assert.Equal(Mounts, browser.CurrentPath);
            Assert.Equal("The drive \"USB\" is no longer available. Opened the nearest accessible parent.", browser.StatusMessage);
            Assert.False(browser.IsBusy);
        }
        Assert.Equal(f.Root, unrelated.LeftBrowser.CurrentPath);
        Assert.Equal(Path.Combine(Usb + "2", "child"), unrelated.RightBrowser.CurrentPath);
        Assert.Empty(unrelated.RightBrowser.StatusMessage);
        Assert.Null(vm.SelectedSidebarItem);
        f.FileSystem.Verify(x => x.GetFileSystemObjectsAsync(It.Is<string>(path => path != Mounts),
            It.IsAny<System.Threading.CancellationToken>()), Times.Never);
        vm.Dispose();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EjectWhileBusyIsHandledWhenThePaneFinishes(bool endsOnDrive)
    {
        var f = new ExplorerFixture();
        var monitor = new FakeVolumeMonitor(Usb);
        var vm = DriveWindow(f, monitor);
        await vm.LeftBrowser.NavigateToAsync(endsOnDrive ? f.Root : Usb);
        var target = endsOnDrive ? Path.Combine(Usb, "slow") : f.Folder("slow");
        var listing = new TaskCompletionSource<IEnumerable<object>>();
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(target, It.IsAny<System.Threading.CancellationToken>()))
            .Returns(listing.Task);
        var navigation = vm.LeftBrowser.NavigateToAsync(target);

        monitor.Set();
        Assert.True(vm.LeftBrowser.IsWorking);
        listing.SetResult(Array.Empty<object>());
        await navigation;

        if (endsOnDrive) await WaitUntilAsync(() => vm.LeftBrowser.StatusMessage.Contains("no longer available"));
        else Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(endsOnDrive ? Mounts : target, vm.LeftBrowser.CurrentPath);
        Assert.Equal(endsOnDrive, vm.LeftBrowser.StatusMessage.Contains("no longer available"));
        Assert.False(vm.LeftBrowser.IsBusy);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task EjectStopsARunningSearchAndClearsItsQuery()
    {
        var f = new ExplorerFixture();
        var monitor = new FakeVolumeMonitor(Usb);
        var vm = DriveWindow(f, monitor);
        await vm.LeftBrowser.NavigateToAsync(Usb);
        vm.LeftBrowser.SearchQuery = "report";
        Assert.True(vm.LeftBrowser.IsSearching);

        monitor.Set();

        Assert.Equal(Mounts, vm.LeftBrowser.CurrentPath);
        Assert.False(vm.LeftBrowser.IsBusy);
        Assert.Empty(vm.LeftBrowser.SearchQuery);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task EjectClimbsPastUnreadableParents()
    {
        var f = new ExplorerFixture();
        var monitor = new FakeVolumeMonitor(Usb);
        var vm = DriveWindow(f, monitor);
        await vm.LeftBrowser.NavigateToAsync(Usb);
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(Mounts, It.IsAny<System.Threading.CancellationToken>()))
            .ThrowsAsync(new UnauthorizedAccessException("denied"));

        monitor.Set();

        Assert.Equal(Path.GetPathRoot(Mounts), vm.LeftBrowser.CurrentPath);
        Assert.Contains("Opened the nearest accessible parent", vm.LeftBrowser.StatusMessage);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task AttachingAnotherDrivePreservesTheSelection()
    {
        var f = new ExplorerFixture();
        var monitor = new FakeVolumeMonitor(Usb);
        var vm = DriveWindow(f, monitor);
        await vm.LeftBrowser.NavigateToAsync(f.Root);
        // The user may have moved the selection without activating it.
        var selected = vm.SidebarViewModel.Items[2];
        vm.SelectedSidebarItem = selected;

        monitor.Set(Usb, Path.Combine(Mounts, "Backup"));

        Assert.Same(selected, vm.SelectedSidebarItem);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void NewWindowsShareTheVolumeMonitorAndDisposeReleasesIt()
    {
        var f = new ExplorerFixture();
        var monitor = new FakeVolumeMonitor();
        var vm = DriveWindow(f, monitor);
        var newWindow = vm.CreateNewWindowViewModel();
        var movedTab = vm.CreateViewModelForActiveTab();

        monitor.Set(Usb);

        foreach (var window in new[] { vm, newWindow, movedTab })
        {
            Assert.Contains(window.SidebarViewModel.Items, item => item.ItemType == SidebarItemType.Drive && item.Path == Usb);
            window.Dispose();
        }
        Assert.False(monitor.HasSubscribers);
    }

    private static SidebarItem Drive(MainWindowViewModel vm) =>
        vm.SidebarViewModel.Items.Single(item => item.ItemType == SidebarItemType.Drive);

    /// <summary>A real ejector whose tool finishes when the returned source is completed.</summary>
    private static (DriveEjector Ejector, TaskCompletionSource<ArchiveProcessResult> Tool, Mock<IArchiveProcessRunner> Runner)
        Ejector(FakeVolumeMonitor monitor)
    {
        var tool = new TaskCompletionSource<ArchiveProcessResult>();
        var runner = new Mock<IArchiveProcessRunner>();
        runner.Setup(x => x.RunAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<IProgress<string>?>(),
            It.IsAny<System.Threading.CancellationToken>(), It.IsAny<string?>())).Returns(tool.Task);
        return (new DriveEjector(monitor, runner.Object), tool, runner);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EjectingFromTheSidebarMovesPanesInEveryWindowAndTab(bool pollSeesRemovalFirst)
    {
        var f = new ExplorerFixture();
        var monitor = new FakeVolumeMonitor();
        monitor.SetVolumes(new VolumeInfo("USB", Usb, null, DriveEjection.Umount));
        var (ejector, tool, _) = Ejector(monitor);
        var dialogs = new Mock<IExplorerDialogService>();
        var vm = DriveWindow(f, monitor, ejector, dialogs.Object);
        var other = DriveWindow(f, monitor, ejector);
        var inactive = new ExplorerTabViewModel(f.Browser(), f.Browser());
        vm.AdoptTabs(new[] { inactive });
        await vm.LeftBrowser.NavigateToAsync(f.Root);
        await inactive.RightBrowser.NavigateToAsync(Path.Combine(Usb, "child"));
        await other.LeftBrowser.NavigateToAsync(Usb);
        Assert.True(vm.CanEject(Drive(vm)));
        Assert.False(vm.CanEject(vm.SidebarViewModel.Items[0]));
        Assert.False(vm.CanEject(null));

        var eject = vm.EjectDriveAsync(Drive(vm));
        Assert.Equal("Ejecting \"USB\"…", vm.LeftBrowser.StatusMessage);
        Assert.False(other.CanEject(Drive(other)));
        if (pollSeesRemovalFirst) monitor.Set();
        else monitor.Refreshing = () => monitor.Set();
        Assert.Equal(Usb, other.LeftBrowser.CurrentPath);
        tool.SetResult(new ArchiveProcessResult(0, "", ""));
        await eject;

        const string message = "\"USB\" was unmounted.";
        Assert.Equal((f.Root, message), (vm.LeftBrowser.CurrentPath, vm.LeftBrowser.StatusMessage));
        Assert.Equal((Mounts, message), (inactive.RightBrowser.CurrentPath, inactive.RightBrowser.StatusMessage));
        Assert.Equal((Mounts, message), (other.LeftBrowser.CurrentPath, other.LeftBrowser.StatusMessage));
        Assert.DoesNotContain(vm.SidebarViewModel.Items, item => item.ItemType == SidebarItemType.Drive);
        dialogs.Verify(x => x.ShowMessageAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);

        // A later removal of the same drive is reported as usual again.
        monitor.Refreshing = null;
        monitor.Set(Usb);
        await other.LeftBrowser.NavigateToAsync(Usb);
        monitor.Set();
        Assert.Contains("no longer available", other.LeftBrowser.StatusMessage);
        vm.Dispose();
        other.Dispose();
    }

    [AvaloniaFact]
    public async Task EjectedDisksAreReportedAsSafeToRemove()
    {
        var f = new ExplorerFixture();
        var monitor = new FakeVolumeMonitor();
        monitor.SetVolumes(new VolumeInfo("USB", Usb, null, DriveEjection.DiskutilEject, "disk4"));
        var (ejector, tool, _) = Ejector(monitor);
        var vm = DriveWindow(f, monitor, ejector);
        await vm.LeftBrowser.NavigateToAsync(Usb);
        monitor.Refreshing = () => monitor.Set();
        tool.SetResult(new ArchiveProcessResult(0, "<plist><dict/></plist>", ""));

        await vm.EjectDriveAsync(Drive(vm));

        Assert.Equal((Mounts, "\"USB\" was ejected and is safe to remove."), (vm.LeftBrowser.CurrentPath, vm.LeftBrowser.StatusMessage));
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task FailedEjectKeepsPanesResumesWatchingAndShowsWhichAppIsUsingTheDrive()
    {
        using var dir = new TemporaryDirectory();
        var f = new ExplorerFixture();
        var monitor = new FakeVolumeMonitor();
        monitor.SetVolumes(new VolumeInfo("USB", dir.Path, null, DriveEjection.Umount));
        var (ejector, tool, _) = Ejector(monitor);
        var dialogs = new Mock<IExplorerDialogService>();
        var vm = DriveWindow(f, monitor, ejector, dialogs.Object);
        await vm.LeftBrowser.NavigateToAsync(dir.Path);
        await vm.RightBrowser.NavigateToAsync(System.IO.Path.GetTempPath());
        Assert.True(vm.LeftBrowser.IsWatching);

        var eject = vm.EjectDriveAsync(Drive(vm));
        Assert.False(vm.LeftBrowser.IsWatching);
        Assert.True(vm.RightBrowser.IsWatching);
        // Moving around on the drive must not start watching it again.
        await vm.LeftBrowser.NavigateToAsync(dir.Folder("child"));
        Assert.False(vm.LeftBrowser.IsWatching);
        tool.SetResult(new ArchiveProcessResult(1, "Unmount was dissented by PID 12 (/Applications/TextEdit)", ""));
        await eject;

        const string message = "\"USB\" is in use by TextEdit. Close anything open on it and try again.";
        Assert.Equal((System.IO.Path.Combine(dir.Path, "child"), message), (vm.LeftBrowser.CurrentPath, vm.LeftBrowser.StatusMessage));
        Assert.True(vm.LeftBrowser.IsWatching);
        Assert.True(vm.CanEject(Drive(vm)));
        dialogs.Verify(x => x.ShowMessageAsync("Could not eject \"USB\"", message), Times.Once);
        vm.Dispose();
    }

    [AvaloniaTheory]
    [InlineData("source", true)]
    [InlineData("destination", true)]
    [InlineData("elsewhere", false)]
    public async Task EjectIsRefusedOnlyWhileAnotherWindowPastesFromOrToTheDrive(string involved, bool refused)
    {
        using var dir = new TemporaryDirectory();
        var f = new ExplorerFixture();
        var monitor = new FakeVolumeMonitor();
        monitor.SetVolumes(new VolumeInfo("USB", dir.Path, null, DriveEjection.Umount));
        var (ejector, tool, runner) = Ejector(monitor);
        tool.SetResult(new ArchiveProcessResult(0, "", ""));
        var dialogs = new Mock<IExplorerDialogService>();
        var vm = DriveWindow(f, monitor, ejector, dialogs.Object);
        var other = DriveWindow(f, monitor, ejector);
        var paste = new TaskCompletionSource<PasteResult>();
        f.Clipboard.Setup(x => x.PasteAsync(It.IsAny<string>(), It.IsAny<System.Threading.CancellationToken>(),
            It.IsAny<IProgress<PasteProgressEventArgs>?>(), It.IsAny<PasteConflictResolver?>(), It.IsAny<PasteSnapshot?>())).Returns(paste.Task);
        await vm.LeftBrowser.NavigateToAsync(dir.Path);
        await f.Clipboard.Object.CopyAsync(new[] { Path.Combine(involved == "source" ? dir.Path : f.Root, "report.txt") });
        await other.LeftBrowser.NavigateToAsync(involved == "destination" ? dir.Path : f.Folder("target"));
        var pasting = other.LeftBrowser.PasteCommand.ExecuteAsync(null);
        Assert.True(other.LeftBrowser.HasRunningOperation);

        await vm.EjectDriveAsync(Drive(vm));

        const string message = "Mac Explorer is still working with files on \"USB\". Wait for that to finish, or cancel it, and try again.";
        Assert.Equal(refused, vm.LeftBrowser.StatusMessage == message);
        Assert.Equal(refused ? 0 : 1, runner.Invocations.Count);
        dialogs.Verify(x => x.ShowMessageAsync(It.IsAny<string>(), message), refused ? Times.Once : Times.Never);
        // The first window had already let go of the drive when the other one objected.
        Assert.True(vm.LeftBrowser.IsWatching);

        paste.SetResult(new PasteResult(Array.Empty<PasteItemResult>()));
        await pasting;
        await vm.EjectDriveAsync(Drive(vm));
        Assert.Equal(refused ? 1 : 2, runner.Invocations.Count);
        vm.Dispose();
        other.Dispose();
    }

    [AvaloniaFact]
    public async Task EjectIsRefusedDuringUndoAndArchiveExtractionButNotWhileLoading()
    {
        var f = new ExplorerFixture();
        var monitor = new FakeVolumeMonitor();
        monitor.SetVolumes(new VolumeInfo("USB", Usb, null, DriveEjection.Umount));
        var (ejector, tool, runner) = Ejector(monitor);
        tool.SetResult(new ArchiveProcessResult(0, "", ""));
        var undoing = new TaskCompletionSource();
        var undo = new Mock<IUndoRedoService>();
        undo.Setup(x => x.CanUndo).Returns(true);
        undo.Setup(x => x.UndoAsync()).Returns(undoing.Task);
        var left = new FileBrowserViewModel(f.FileSystem.Object, f.Clipboard.Object, f.Search.Object, undo.Object);
        var dialogs = new Mock<IExplorerDialogService>();
        var extracting = new TaskCompletionSource<bool>();
        dialogs.Setup(x => x.PromptArchiveDestinationAsync(It.IsAny<string>())).ReturnsAsync(Path.Combine(Usb, "out"));
        dialogs.Setup(x => x.ShowOperationProgressAsync(It.IsAny<string>(),
            It.IsAny<Func<IProgress<ArchiveProgress>, System.Threading.CancellationToken, Task<bool>>>())).Returns(extracting.Task);
        var vm = new MainWindowViewModel(left, new SidebarViewModel(new ExplorerLocations(), monitor), Mock.Of<IDualPaneService>(),
            left, f.Browser(), dialogs: dialogs.Object, driveEjector: ejector);
        f.Listings[f.Root] = new FileSystemObject[] { f.File("a.zip") };
        await left.NavigateToAsync(f.Root);

        var running = left.UndoCommand.ExecuteAsync(null);
        await vm.EjectDriveAsync(Drive(vm));
        Assert.Empty(runner.Invocations);
        undoing.SetResult();
        await running;

        left.SetSelectedItems(left.Files);
        running = vm.ExtractArchiveAsync(left);
        await vm.EjectDriveAsync(Drive(vm));
        Assert.Empty(runner.Invocations);
        extracting.SetResult(true);
        await running;

        var listing = new TaskCompletionSource<IEnumerable<object>>();
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(f.Folder("slow"), It.IsAny<System.Threading.CancellationToken>()))
            .Returns(listing.Task);
        running = left.NavigateToAsync(f.Folder("slow"));
        await vm.EjectDriveAsync(Drive(vm));
        Assert.Single(runner.Invocations);
        listing.SetResult(Array.Empty<object>());
        await running;
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task EjectingCancelsASearchOnTheDrive()
    {
        var f = new ExplorerFixture();
        var monitor = new FakeVolumeMonitor();
        monitor.SetVolumes(new VolumeInfo("USB", Usb, null, DriveEjection.Umount));
        var (ejector, tool, _) = Ejector(monitor);
        var vm = DriveWindow(f, monitor, ejector);
        await vm.LeftBrowser.NavigateToAsync(Usb);
        await vm.RightBrowser.NavigateToAsync(f.Root);
        vm.LeftBrowser.SearchQuery = vm.RightBrowser.SearchQuery = "report";
        Assert.True(vm.LeftBrowser.IsSearching && vm.RightBrowser.IsSearching);

        var eject = vm.EjectDriveAsync(Drive(vm));

        Assert.False(vm.LeftBrowser.IsSearching);
        Assert.Empty(vm.LeftBrowser.SearchQuery);
        Assert.Equal("report", vm.RightBrowser.SearchQuery);
        tool.SetResult(new ArchiveProcessResult(1, "", ""));
        await eject;
        vm.Dispose();
    }

    [AvaloniaTheory]
    [InlineData(EjectOutcome.InUse, null, "\"USB\" is in use by another app. Close anything open on it and try again.")]
    [InlineData(EjectOutcome.NotRemovable, null, "\"USB\" is an internal drive and cannot be ejected.")]
    [InlineData(EjectOutcome.TimedOut, null, "\"USB\" has not finished ejecting. Do not unplug it until it disappears from the sidebar.")]
    [InlineData(EjectOutcome.Failed, "no permission", "\"USB\" could not be ejected: no permission")]
    [InlineData(EjectOutcome.AlreadyEjecting, null, "\"USB\" is already being ejected.")]
    public async Task EveryEjectFailureHasAClearMessage(EjectOutcome outcome, string? detail, string message)
    {
        var f = new ExplorerFixture();
        var ejector = new Mock<IDriveEjector>();
        ejector.Setup(x => x.EjectAsync(It.IsAny<VolumeInfo>())).ReturnsAsync(new EjectResult(outcome, detail));
        var dialogs = new Mock<IExplorerDialogService>();
        var vm = DriveWindow(f, new FakeVolumeMonitor(Usb), ejector.Object, dialogs.Object);

        await vm.EjectDriveAsync(Drive(vm));

        Assert.Equal(message, vm.LeftBrowser.StatusMessage);
        dialogs.Verify(x => x.ShowMessageAsync("Could not eject \"USB\"", message),
            outcome == EjectOutcome.AlreadyEjecting ? Times.Never : Times.Once);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void NewWindowsShareTheEjectorAndDrivesWithoutAMechanismCannotBeEjected()
    {
        var f = new ExplorerFixture();
        var monitor = new FakeVolumeMonitor();
        monitor.SetVolumes(new VolumeInfo("USB", Usb, null, DriveEjection.Umount));
        var ejector = new Mock<IDriveEjector>();
        var vm = DriveWindow(f, monitor, ejector.Object);
        var windows = new[] { vm, vm.CreateNewWindowViewModel(), vm.CreateViewModelForActiveTab() };
        Assert.All(windows, window => Assert.True(window.CanEject(Drive(window))));

        monitor.Set(Usb);
        Assert.All(windows, window => Assert.False(window.CanEject(Drive(window))));

        foreach (var window in windows) window.Dispose();
        ejector.VerifyAdd(x => x.Ejecting += It.IsAny<EventHandler<DriveEjectEventArgs>>(), Times.Exactly(3));
        ejector.VerifyRemove(x => x.Ejecting -= It.IsAny<EventHandler<DriveEjectEventArgs>>(), Times.Exactly(3));
        ejector.VerifyRemove(x => x.Finished -= It.IsAny<EventHandler<DriveEjectEventArgs>>(), Times.Exactly(3));
    }
}
