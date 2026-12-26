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

public class LiveRefreshSearchTests
{
    private static async Task WaitAsync(Func<bool> condition, int milliseconds = 8000)
    {
        for (var i = 0; i < milliseconds / 10 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    private static (FileBrowserViewModel Browser, List<string> Searches) Create()
    {
        var fileSystem = new FileSystemService();
        var inner = new SearchService(fileSystem);
        var searches = new List<string>();
        var search = new Mock<ISearchService>();
        search.Setup(x => x.SearchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>()))
            .Returns((string query, string path, CancellationToken token, IProgress<IReadOnlyList<object>>? found) =>
            {
                searches.Add(query);
                return inner.SearchAsync(query, path, token, found);
            });
        return (new FileBrowserViewModel(fileSystem, new ClipboardService(fileSystem), search.Object, new UndoRedoService(fileSystem)) { LiveRefreshEnabled = true }, searches);
    }

    private static string[] Names(FileBrowserViewModel browser) => browser.Files.Select(file => file.Name).Order(StringComparer.Ordinal).ToArray();

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChangeInTheFolderDoesNotRepeatTheSearch(bool clearWithCommand)
    {
        using var temp = new TemporaryDirectory();
        temp.File("match.txt", "x");
        temp.File("other.txt", "x");
        var (browser, searches) = Create();
        try
        {
            await browser.NavigateToAsync(temp.Path);
            await WaitAsync(() => false, 1000);
            browser.SearchQuery = "match";
            await WaitAsync(() => searches.Count == 1 && !browser.IsBusy);
            var results = browser.Files.ToArray();
            Assert.Equal("match.txt", Assert.Single(results).Name);

            temp.File("match 2.txt", "x");
            await WaitAsync(() => searches.Count > 1, 2000);
            Assert.Single(searches);
            Assert.Same(results[0], Assert.Single(browser.Files));

            if (clearWithCommand) browser.CancelSearchCommand.Execute(null);
            else browser.SearchQuery = string.Empty;
            await WaitAsync(() => browser.Files.Count == 3);
            Assert.Equal(new[] { "match 2.txt", "match.txt", "other.txt" }, Names(browser));
            Assert.Single(searches);

            File.Delete(Path.Combine(temp.Path, "other.txt"));
            await WaitAsync(() => browser.Files.Count == 2);
            Assert.Equal(new[] { "match 2.txt", "match.txt" }, Names(browser));
        }
        finally { browser.Dispose(); }
    }

    [AvaloniaFact]
    public async Task AskingForARefreshStillRepeatsTheSearch()
    {
        using var temp = new TemporaryDirectory();
        temp.File("match.txt", "x");
        var (browser, searches) = Create();
        try
        {
            await browser.NavigateToAsync(temp.Path);
            browser.SearchQuery = "match";
            await WaitAsync(() => searches.Count == 1 && !browser.IsBusy);
            temp.File("match 2.txt", "x");
            await browser.RefreshCommand.ExecuteAsync(null);
            await WaitAsync(() => browser.Files.Count == 2);
            Assert.Equal(new[] { "match 2.txt", "match.txt" }, Names(browser));
            Assert.Equal(2, searches.Count);
        }
        finally { browser.Dispose(); }
    }
}
