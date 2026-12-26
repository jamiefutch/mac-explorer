using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Views;

public class IncrementalSearchTests
{
    private sealed record PendingSearch(TaskCompletionSource<IEnumerable<object>> Result, IProgress<IReadOnlyList<object>> Found, CancellationToken Token);

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Assert.True(condition());
    }

    private static async Task<(ExplorerFixture, FileBrowserViewModel, Dictionary<string, PendingSearch>)> CreateAsync()
    {
        var f = new ExplorerFixture();
        var searches = new Dictionary<string, PendingSearch>();
        f.Search.Setup(x => x.SearchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>()))
            .Returns((string query, string path, CancellationToken token, IProgress<IReadOnlyList<object>>? found) =>
            {
                var search = new PendingSearch(new TaskCompletionSource<IEnumerable<object>>(), found!, token);
                searches[query] = search;
                return search.Result.Task;
            });
        f.Listings[f.Root] = [f.File("listed.txt")];
        var browser = f.Browser();
        await browser.NavigateToAsync(f.Root);
        return (f, browser, searches);
    }

    private static string[] Names(FileBrowserViewModel browser) => browser.Files.Select(file => file.Name).ToArray();

    [AvaloniaFact]
    public async Task MatchesAppearWhileTheSearchIsRunning()
    {
        var (f, browser, searches) = await CreateAsync();
        browser.SearchQuery = "a";
        await WaitAsync(() => searches.ContainsKey("a"));
        Assert.True(browser.ShowBusyMessage);
        object[] all = [f.File("a1"), f.File("a2"), f.File("a3"), f.File("a4")];

        searches["a"].Found.Report(all[..2]);
        await WaitAsync(() => browser.Files.Count == 2);
        Assert.True(browser.IsSearching);
        Assert.False(browser.ShowBusyMessage);
        Assert.Equal("Searching… 2 found", browser.StatusMessage);
        var shown = browser.Files;
        browser.SetSelectedItems([browser.Files[0]]);

        searches["a"].Found.Report(all[2..3]);
        await WaitAsync(() => browser.Files.Count == 3);
        searches["a"].Result.SetResult(new SearchResults(all, ["folder: denied"]));
        await WaitAsync(() => !browser.IsBusy);

        Assert.Same(shown, browser.Files);
        Assert.Equal(["a1", "a2", "a3", "a4"], Names(browser));
        Assert.Equal("a1", browser.SelectedFile?.Name);
        Assert.StartsWith("Found 4 items; 1 folders could not be read", browser.StatusMessage);
    }

    [AvaloniaFact]
    public async Task ResultsOfAnOlderSearchAreIgnored()
    {
        var (f, browser, searches) = await CreateAsync();
        browser.SearchQuery = "a";
        await WaitAsync(() => searches.ContainsKey("a"));
        searches["a"].Found.Report([f.File("a1")]);
        await WaitAsync(() => Names(browser) is ["a1"]);

        browser.SearchQuery = "b";
        await WaitAsync(() => searches.ContainsKey("b"));
        Assert.True(searches["a"].Token.IsCancellationRequested);
        searches["b"].Found.Report([f.File("b1")]);
        searches["a"].Found.Report([f.File("a2")]);
        await WaitAsync(() => Names(browser) is ["b1"]);
        searches["a"].Result.SetResult([f.File("a1"), f.File("a2")]);
        searches["b"].Result.SetResult([f.File("b1"), f.File("b2")]);
        await WaitAsync(() => !browser.IsBusy);

        Assert.Equal(["b1", "b2"], Names(browser));
    }

    [AvaloniaFact]
    public async Task StoppingASearchKeepsWhatWasFound()
    {
        var (f, browser, searches) = await CreateAsync();
        browser.SearchQuery = "a";
        await WaitAsync(() => searches.ContainsKey("a"));
        searches["a"].Found.Report([f.File("a1")]);
        await WaitAsync(() => Names(browser) is ["a1"]);

        browser.CancelSearchCommand.Execute(null);
        Assert.True(searches["a"].Token.IsCancellationRequested);
        Assert.False(browser.IsSearching);
        Assert.Equal(["a1"], Names(browser));
        Assert.Contains("incomplete", browser.StatusMessage);
        Assert.Equal("a", browser.SearchQuery);
        searches["a"].Found.Report([f.File("a2")]);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["a1"], Names(browser));

        browser.CancelSearchCommand.Execute(null);
        Assert.Equal(["listed.txt"], Names(browser));
        Assert.Empty(browser.SearchQuery);
    }

    private sealed class Batches : IProgress<IReadOnlyList<object>>
    {
        public List<object> Items { get; } = [];
        public TaskCompletionSource First { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Report(IReadOnlyList<object> value)
        {
            Items.AddRange(value);
            First.TrySetResult();
        }
    }

    [Fact]
    public async Task TheServiceReportsMatchesBeforeSlowFoldersAreRead()
    {
        using var temp = new TemporaryDirectory();
        temp.File("match 1.txt");
        temp.File(Path.Combine(temp.Folder("slow"), "match 2.txt"));
        var real = new FileSystemService();
        using var gate = new ManualResetEventSlim();
        var files = new Mock<IFileSystemService>();
        files.Setup(x => x.EnumerateEntries(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string path, CancellationToken token) =>
            {
                if (Path.GetFileName(path) == "slow") gate.Wait(token);
                return real.EnumerateEntries(path, token);
            });
        var batches = new Batches();
        var search = new SearchService(files.Object).SearchAsync("match", temp.Path, TestContext.Current.CancellationToken, batches);
        try
        {
            await batches.First.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.False(search.IsCompleted);
            Assert.Equal("match 1.txt", ((FileSystemObject)Assert.Single(batches.Items)).Name);
        }
        finally { gate.Set(); }
        var results = (await search).ToArray();
        Assert.Equal(2, results.Length);
        Assert.Equal(batches.Items, results.Take(batches.Items.Count));
    }
}
