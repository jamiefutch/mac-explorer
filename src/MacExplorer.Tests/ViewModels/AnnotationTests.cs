using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using MacExplorer.Dialogs;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.ViewModels;

public class AnnotationTests
{
    private sealed class MemoryTags : IFinderTagService
    {
        public Dictionary<string, IReadOnlyList<FinderTag>> Values { get; } = new();
        public bool IsSupported { get; init; } = true;
        public IReadOnlyList<FinderTag> Read(string path) => Values.TryGetValue(path, out var tags) ? tags : Array.Empty<FinderTag>();
        public void Write(string path, IReadOnlyList<FinderTag> tags) => Values[path] = tags;
    }

    private sealed class FakeGit : IGitStatusService
    {
        public Func<string, CancellationToken, Task<GitFolderStatus?>> Load { get; set; } = (_, _) => Task.FromResult<GitFolderStatus?>(null);
        public Task<GitFolderStatus?> GetStatusAsync(string folder, CancellationToken cancellationToken) => Load(folder, cancellationToken);
    }

    private static FileBrowserViewModel Browser(IGitStatusService git, IFinderTagService tags, ExplorerLocations settings)
    {
        var fileSystem = new FileSystemService();
        return new(fileSystem, new ClipboardService(fileSystem), new SearchService(fileSystem), new UndoRedoService(fileSystem),
            new ItemAnnotationService(git, tags, settings));
    }

    [AvaloniaFact]
    public async Task ShowsBranchAndBadgesUntilTurnedOff()
    {
        using var temp = new TemporaryDirectory();
        var file = Path.Combine(temp.Path, "a.txt");
        File.WriteAllText(file, "");
        temp.Folder("other");
        var settings = new ExplorerLocations();
        var git = new FakeGit { Load = (_, _) => Task.FromResult<GitFolderStatus?>(new("main", new Dictionary<string, GitFileStatus> { [file] = GitFileStatus.Modified })) };
        using var browser = Browser(git, new MemoryTags(), settings);
        await browser.NavigateToAsync(temp.Path);
        await browser.AnnotateAsync();
        Assert.Equal("main", browser.GitBranch);
        Assert.Equal("M", browser.Files.Single(item => item.Name == "a.txt").GitBadge);
        Assert.Null(browser.Files.Single(item => item.Name == "other").GitBadge);
        settings.ShowGitStatus = false;
        await browser.AnnotateAsync();
        Assert.Empty(browser.GitBranch);
        Assert.All(browser.Files, item => Assert.False(item.HasMarks));
    }

    [AvaloniaFact]
    public async Task EjectingStopsReadingTheDriveUntilTheEjectEnds()
    {
        using var temp = new TemporaryDirectory();
        var tokens = new List<CancellationToken>();
        var git = new FakeGit
        {
            Load = async (_, token) =>
            {
                tokens.Add(token);
                await Task.Delay(Timeout.Infinite, token);
                return null;
            }
        };
        using var browser = Browser(git, new MemoryTags(), new ExplorerLocations());
        await browser.NavigateToAsync(temp.Path);
        Assert.False(Assert.Single(tokens).IsCancellationRequested);

        browser.ReleaseVolume(browser.CurrentPath);
        Assert.True(tokens[0].IsCancellationRequested);
        await browser.AnnotateAsync();
        Assert.Single(tokens);

        browser.ResumeWatching(browser.CurrentPath);
        Assert.Equal(2, tokens.Count);
        Assert.False(tokens[1].IsCancellationRequested);
    }

    [AvaloniaFact]
    public async Task SlowStatusNeverBlocksNavigationOrOverwritesTheNextFolder()
    {
        using var temp = new TemporaryDirectory();
        var (slow, fast) = (temp.Folder("slow"), temp.Folder("fast"));
        var release = new TaskCompletionSource<GitFolderStatus?>();
        var git = new FakeGit { Load = (folder, _) => folder == slow ? release.Task : Task.FromResult<GitFolderStatus?>(new("fast", new Dictionary<string, GitFileStatus>())) };
        using var browser = Browser(git, new MemoryTags(), new ExplorerLocations());
        await browser.NavigateToAsync(slow);
        Assert.False(browser.IsBusy);
        await browser.NavigateToAsync(fast);
        await browser.AnnotateAsync();
        release.SetResult(new("slow", new Dictionary<string, GitFileStatus>()));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal("fast", browser.GitBranch);
    }

    [AvaloniaFact]
    public async Task MeasuresFoldersOnlyWhenEnabledAndKeepsSizesAcrossARefresh()
    {
        using var temp = new TemporaryDirectory();
        File.WriteAllBytes(Path.Combine(temp.Folder("big"), "x"), new byte[2048]);
        temp.Folder("empty");
        var settings = new ExplorerLocations();
        using var browser = Browser(new FakeGit(), new MemoryTags(), settings);
        await browser.NavigateToAsync(temp.Path);
        await browser.AnnotateAsync();
        FileSystemObject Big() => browser.Files.Single(item => item.Name == "big");
        Assert.Empty(Big().SizeText);
        settings.ShowFolderSizes = true;
        await browser.AnnotateAsync();
        Assert.Equal(2048, Big().Size);
        Assert.Equal(FileSystemObject.FormatBytes(2048), Big().SizeText);
        await browser.RefreshAsync(CancellationToken.None);
        Assert.Equal(2048, Big().Size);
        settings.ShowFolderSizes = false;
        await browser.AnnotateAsync();
        Assert.Equal(0, Big().Size);
        Assert.Empty(Big().SizeText);
        Assert.StartsWith("≥", new DirectoryItem(temp.Path) { MeasuredSize = new FolderSize(1, 1) }.SizeText);
    }

    [AvaloniaFact]
    public async Task TagsCanBeToggledForASelectionAndFiltered()
    {
        using var temp = new TemporaryDirectory();
        foreach (var name in new[] { "a", "b", "c" }) File.WriteAllText(Path.Combine(temp.Path, name), "");
        var tags = new MemoryTags();
        var (red, custom) = (FinderTag.Standard[0], new FinderTag("Mine", 0));
        tags.Values[Path.Combine(temp.Path, "a")] = new[] { custom };
        using var browser = Browser(new FakeGit(), tags, new ExplorerLocations());
        await browser.NavigateToAsync(temp.Path);
        browser.SetSelectedItems(browser.Files.Where(item => item.Name != "c"));
        await browser.ToggleTagAsync(red);
        Assert.Equal(new[] { custom, red }, tags.Read(Path.Combine(temp.Path, "a")));
        browser.FilterText = "tag:red";
        Assert.Equal(new[] { "a", "b" }, browser.Files.Select(item => item.Name).Order());
        browser.FilterText = "tag:mine";
        Assert.Equal("a", Assert.Single(browser.Files).Name);
        browser.FilterText = "";
        browser.SetSelectedItems(browser.Files.Where(item => item.Name != "c"));
        await browser.ToggleTagAsync(red);
        Assert.Equal(new[] { custom }, tags.Read(Path.Combine(temp.Path, "a")));
        Assert.Empty(tags.Read(Path.Combine(temp.Path, "b")));
    }

    [AvaloniaFact]
    public async Task SavedSearchesPersistRunFromTheSidebarAndCanBeRemoved()
    {
        using var temp = new TemporaryDirectory();
        var folder = temp.Folder("docs");
        File.WriteAllText(Path.Combine(folder, "a.pdf"), "");
        File.WriteAllText(Path.Combine(folder, "b.txt"), "");
        var defaults = ExplorerLocations.CreateDefault();
        defaults.InitialLeftPath = defaults.InitialRightPath = temp.Path;
        var settings = new SettingsService(Path.Combine(temp.Path, "config"));
        var dialogs = new Mock<IExplorerDialogService>();
        dialogs.Setup(x => x.EditNameAsync("Save search", It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Func<string, Task>>()))
            .Returns((string _, string _, string _, Func<string, Task> apply) => apply("PDFs"));
        MainWindowViewModel Launch()
        {
            var locations = settings.Load(defaults).WithFallbacks(defaults);
            FileBrowserViewModel Create() => Browser(new FakeGit(), new MemoryTags(), locations);
            var left = Create();
            return new(left, new SidebarViewModel(locations), new DualPaneService(locations), left, Create(),
                dialogs: dialogs.Object, locations: locations, settingsService: settings);
        }
        var first = Launch();
        await first.LeftBrowser.NavigateToAsync(folder);
        first.LeftBrowser.SearchQuery = "*.pdf";
        await first.SaveSearchCommand.ExecuteAsync(null);

        var next = Launch();
        await next.LeftBrowser.NavigateToAsync(temp.Path);
        var saved = Assert.Single(next.SidebarViewModel.Items, item => item.ItemType == SidebarItemType.Search);
        await next.ActivateSidebarItemCommand.ExecuteAsync(saved);
        Assert.Equal(folder, next.LeftBrowser.CurrentPath);
        await next.LeftBrowser.SearchCommand.ExecuteAsync(null);
        Assert.Equal("a.pdf", Assert.Single(next.LeftBrowser.Files).Name);
        next.RemoveQuickAccessItem(saved);
        Assert.DoesNotContain(Launch().SidebarViewModel.Items, item => item.ItemType == SidebarItemType.Search);
    }
}
