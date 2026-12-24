using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Dialogs;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.ViewModels;

/// <summary>Defects found while reviewing the work for issues 26 to 40.</summary>
public class ReviewRegressionTests
{
    private static FileBrowserViewModel Browser(IFileSystemService fileSystem, ItemAnnotationService? annotations = null) =>
        new(fileSystem, new ClipboardService(fileSystem), new SearchService(fileSystem), new UndoRedoService(fileSystem), annotations);

    private static MainWindowViewModel Window(FileBrowserViewModel left, FileBrowserViewModel right, IExplorerDialogService dialogs) =>
        new(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right, dialogs: dialogs);

    [AvaloniaFact]
    public async Task BatchRenameNumbersItemsInTheOrderTheyAreShown()
    {
        using var temp = new TemporaryDirectory();
        foreach (var name in new[] { "b", "c", "a" }) File.WriteAllText(Path.Combine(temp.Path, name), "");
        IReadOnlyList<string> offered = Array.Empty<string>();
        var dialogs = new Mock<IExplorerDialogService>();
        dialogs.Setup(x => x.BatchRenameAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<Func<IReadOnlyList<BatchRenameItem>, Task>>()))
            .Returns((IReadOnlyList<string> paths, Func<IReadOnlyList<BatchRenameItem>, Task> _) => { offered = paths; return Task.CompletedTask; });
        var fileSystem = new FileSystemService();
        var browser = Browser(fileSystem);
        var vm = Window(browser, Browser(fileSystem), dialogs.Object);
        await browser.NavigateToAsync(temp.Path);
        browser.SetSelectedItems(new[] { "c", "a", "b" }.Select(name => browser.Files.Single(file => file.Name == name)));
        await vm.RenameCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "a", "b", "c" }, offered.Select(Path.GetFileName));
        browser.SortDescending = true;
        await vm.RenameCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "c", "b", "a" }, offered.Select(Path.GetFileName));
    }

    [Fact]
    public async Task BatchRenameHandlesAFolderTogetherWithSomethingInsideIt()
    {
        using var temp = new TemporaryDirectory();
        var folder = temp.Folder("outer");
        var inside = Path.Combine(folder, "inner.txt");
        File.WriteAllText(inside, "");
        var steps = new List<UndoableOperation>();
        await BatchRename.ApplyAsync(new FileSystemService(), BatchRename.Plan(new[] { folder, inside }, new BatchRenameOptions(Prefix: "x-")), steps);
        Assert.True(File.Exists(Path.Combine(temp.Path, "x-outer", "x-inner.txt")));
        Assert.Equal(2, steps.Count);
    }

    [AvaloniaFact]
    public async Task DuplicatingItemsFromSeveralFoldersIsOneUndoStep()
    {
        using var temp = new TemporaryDirectory();
        var fileSystem = new TrashingFileSystem(temp.Folder("trash"));
        var files = new[] { "one", "two" }.Select(name => Path.Combine(temp.Folder(name), "f.txt")).ToArray();
        foreach (var file in files) File.WriteAllText(file, "");
        var browser = Browser(fileSystem);
        await browser.NavigateToAsync(temp.Path);
        await browser.DuplicateAsync(files);
        Assert.All(files, file => Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(file)!).Length));
        await browser.UndoCommand.ExecuteAsync(null);
        Assert.All(files, file => Assert.Single(Directory.GetFiles(Path.GetDirectoryName(file)!)));
        Assert.False(browser.CanUndo);
    }

    [Fact]
    public async Task AFailedRedoCanBeRetriedWithoutLosingEdits()
    {
        using var temp = new TemporaryDirectory();
        var undo = new UndoRedoService(new TrashingFileSystem(temp.Folder("trash")));
        var (source, copy) = (Path.Combine(temp.Path, "source"), Path.Combine(temp.Path, "copy"));
        File.WriteAllText(source, "original");
        File.WriteAllText(copy, "edited");
        await undo.RecordOperationAsync(new UndoableOperation { OperationType = "copy", SourcePath = source, DestinationPath = copy });
        await undo.UndoAsync();
        File.WriteAllText(copy, "in the way");
        await Assert.ThrowsAnyAsync<IOException>(undo.RedoAsync);
        File.Delete(copy);
        await undo.RedoAsync();
        Assert.Equal("edited", File.ReadAllText(copy));
    }

    [AvaloniaFact]
    public async Task APartlyFailedUndoStillUpdatesTheListing()
    {
        using var temp = new TemporaryDirectory();
        var (from, to) = (temp.Folder("from"), temp.Folder("to"));
        var files = new[] { "a", "b" }.Select(name => Path.Combine(from, name)).ToArray();
        foreach (var file in files) File.WriteAllText(file, "");
        var browser = Browser(new FileSystemService());
        await browser.NavigateToAsync(to);
        await browser.TransferPathsAsync(files, to, copy: false);
        Assert.Equal(2, browser.Files.Count);
        File.WriteAllText(files[0], "blocks undoing a");
        await browser.UndoCommand.ExecuteAsync(null);
        Assert.Equal("a", Assert.Single(browser.Files).Name);
        Assert.StartsWith("Undo failed", browser.StatusMessage);
    }

    [AvaloniaFact]
    public async Task CancelInTheProgressDialogReachesThePaste()
    {
        using var temp = new TemporaryDirectory();
        var owner = new Window();
        owner.Show();
        try
        {
            var f = new ExplorerFixture();
            var received = new TaskCompletionSource<CancellationToken>();
            f.Clipboard.Setup(x => x.PasteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>(),
                    It.IsAny<IProgress<PasteProgressEventArgs>?>(), It.IsAny<PasteConflictResolver?>()))
                .Returns(async (string _, CancellationToken token, IProgress<PasteProgressEventArgs>? _, PasteConflictResolver? _) =>
                {
                    received.SetResult(token);
                    for (var i = 0; i < 200 && !token.IsCancellationRequested; i++) await Task.Delay(10, CancellationToken.None);
                    return new PasteResult(Array.Empty<PasteItemResult>(), token.IsCancellationRequested);
                });
            var browser = f.Browser();
            browser.ConfigureDialogs(new ExplorerDialogService(owner));
            await browser.NavigateToAsync(f.Root);
            await f.Clipboard.Object.CopyAsync(new[] { f.Folder("x") });
            await browser.RefreshClipboardAvailabilityAsync();
            var paste = browser.PasteCommand.ExecuteAsync(null);
            var token = await received.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
            owner.OwnedWindows.Single().GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Cancel"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(token.IsCancellationRequested);
            await paste;
        }
        finally { owner.Close(); }
    }

    private sealed class NoGit : IGitStatusService
    {
        public Task<GitFolderStatus?> GetStatusAsync(string folder, CancellationToken cancellationToken) => Task.FromResult<GitFolderStatus?>(null);
    }

    [AvaloniaFact]
    public async Task RefreshingATagFilteredPaneKeepsItsItemsAndSelection()
    {
        using var temp = new TemporaryDirectory();
        foreach (var name in new[] { "a", "b" }) File.WriteAllText(Path.Combine(temp.Path, name), "");
        var tags = new Mock<IFinderTagService>();
        tags.Setup(x => x.IsSupported).Returns(true);
        tags.Setup(x => x.Read(It.IsAny<string>())).Returns((string path) =>
            Path.GetFileName(path) == "a" ? new[] { FinderTag.Standard[0] } : Array.Empty<FinderTag>());
        using var browser = Browser(new FileSystemService(), new ItemAnnotationService(new NoGit(), tags.Object, new ExplorerLocations()));
        await browser.NavigateToAsync(temp.Path);
        await browser.AnnotateAsync();
        browser.FilterText = "tag:red";
        browser.SetSelectedItems(browser.Files);
        var smallest = browser.Files.Count;
        browser.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(browser.Files)) smallest = Math.Min(smallest, browser.Files.Count); };
        await browser.RefreshAsync(CancellationToken.None);
        await browser.AnnotateAsync();
        Assert.Equal(1, smallest);
        Assert.Equal("a", browser.SelectedFile?.Name);
    }

    [AvaloniaFact]
    public async Task FilteringWhileALargeFolderLoadsKeepsTheSelectionVisible()
    {
        var f = new ExplorerFixture();
        f.Listings[f.Root] = Enumerable.Range(0, 1600).Select(i => (FileSystemObject)f.File($"f{i:0000}")).ToArray();
        var browser = f.Browser();
        await browser.NavigateToAsync(f.Root);
        browser.SetSelectedItems(browser.Files.ToArray());
        var refresh = browser.RefreshAsync(CancellationToken.None);
        browser.FilterText = "f0001";
        await refresh;
        Assert.Equal("f0001", Assert.Single(browser.Files).Name);
        Assert.All(browser.SelectedItems, item => Assert.Contains(item, browser.Files));
    }

    [AvaloniaFact]
    public async Task ADualPaneTabSurvivesLosingItsLeftFolder()
    {
        using var temp = new TemporaryDirectory();
        var locations = ExplorerLocations.CreateDefault();
        locations.InitialLeftPath = temp.Path;
        locations.IsDualPaneVisible = true;
        var right = temp.Folder("right");
        locations.SessionTabs.Add(new SessionTab { LeftPath = Path.Combine(temp.Path, "gone"), RightPath = right });
        var fileSystem = new FileSystemService();
        var left = Browser(fileSystem);
        var vm = new MainWindowViewModel(left, new SidebarViewModel(locations), new DualPaneService(locations), left, Browser(fileSystem), locations: locations);
        await vm.InitializeAsync();
        Assert.Equal((temp.Path, right), (vm.LeftBrowser.CurrentPath, vm.RightBrowser.CurrentPath));
    }

    [Fact]
    public void AnExplicitExtensionAlsoFindsBundles() => Assert.True(SearchQuery.Parse("type:app").MatchesName("Mail.app", isDirectory: true));
}
