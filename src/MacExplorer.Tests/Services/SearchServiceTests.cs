using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using MacExplorer.Models;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class SearchServiceTests
{
    private readonly ISearchService _searchService;
    private readonly IFileSystemService _fileSystemService;

    public SearchServiceTests()
    {
        _fileSystemService = new FileSystemService();
        _searchService = new SearchService(_fileSystemService);
    }

    [Fact]
    public async Task SearchAsync_ShouldReturnEmptyWhenQueryIsEmpty()
    {
        // Arrange
        var testPath = Path.GetTempPath();

        // Act
        var results = await _searchService.SearchAsync(string.Empty, testPath, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(results);
        Assert.Empty(results);
    }

    [Fact]
    public async Task SearchRecursesCaseInsensitivelyAndReturnsRealMatches()
    {
        using var temp = new TemporaryDirectory();
        temp.Folder("nested");
        var match = temp.File("nested/QuarterlyReport.txt");
        temp.File("unrelated.txt");
        var results = (await _searchService.SearchAsync("REPORT", temp.Path, CancellationToken.None))
            .Cast<FileSystemObject>().ToArray();
        Assert.Equal(match, Assert.Single(results).Path);
    }

    [Fact]
    public async Task SearchHonorsCancellationTokenBeforeEnumeration()
    {
        using var temp = new TemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _searchService.SearchAsync("query", temp.Path, cancellation.Token));
    }

    [Fact]
    public async Task SearchReportsUnreadableDescendantButPropagatesUnreadableRoot()
    {
        using var temp = new TemporaryDirectory();
        var child = temp.Folder("blocked");
        var file = temp.File("match.txt");
        var fs = new Mock<IFileSystemService>();
        fs.Setup(x => x.EnumerateEntries(temp.Path, It.IsAny<CancellationToken>()))
            .Returns(new[]
            {
                new FileSystemEntry(temp.Path, "match.txt", false, false),
                new FileSystemEntry(temp.Path, "blocked", true, false)
            });
        fs.Setup(x => x.EnumerateEntries(child, It.IsAny<CancellationToken>()))
            .Throws(new UnauthorizedAccessException("blocked"));
        var search = new SearchService(fs.Object);
        var result = Assert.IsType<SearchResults>(await search.SearchAsync("match", temp.Path, TestContext.Current.CancellationToken));
        Assert.Equal(file, Assert.IsType<FileItem>(Assert.Single(result)).Path);
        Assert.Contains(child, Assert.Single(result.Warnings));
        fs.Setup(x => x.EnumerateEntries(temp.Path, It.IsAny<CancellationToken>()))
            .Throws(new UnauthorizedAccessException("root blocked"));
        var rootFailure = new SearchService(fs.Object);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => rootFailure.SearchAsync("match", temp.Path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UnexpectedEnumerationFailureCompletesSearch()
    {
        using var temp = new TemporaryDirectory();
        var fs = new Mock<IFileSystemService>();
        fs.Setup(x => x.EnumerateEntries(temp.Path, It.IsAny<CancellationToken>()))
            .Throws(new InvalidOperationException("enumeration failed"));
        var search = new SearchService(fs.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            search.SearchAsync("match", temp.Path, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task SearchReusesIndexAcrossQueriesForSameRoot()
    {
        using var temp = new TemporaryDirectory();
        var calls = 0;
        var fs = new Mock<IFileSystemService>();
        fs.Setup(x => x.EnumerateEntries(temp.Path, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Interlocked.Increment(ref calls);
                return new[] { new FileSystemEntry(temp.Path, "alpha.txt", false, false) };
            });
        var search = new SearchService(fs.Object);
        var first = (await search.SearchAsync("alpha", temp.Path, TestContext.Current.CancellationToken)).Cast<FileSystemObject>().ToArray();
        var second = (await search.SearchAsync("alp", temp.Path, TestContext.Current.CancellationToken)).Cast<FileSystemObject>().ToArray();
        Assert.Single(first);
        Assert.Single(second);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ClearCacheForcesRescan()
    {
        using var temp = new TemporaryDirectory();
        var calls = 0;
        var fs = new Mock<IFileSystemService>();
        fs.Setup(x => x.EnumerateEntries(temp.Path, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Interlocked.Increment(ref calls);
                return new[] { new FileSystemEntry(temp.Path, "alpha.txt", false, false) };
            });
        var search = new SearchService(fs.Object);
        await search.SearchAsync("alpha", temp.Path, TestContext.Current.CancellationToken);
        search.ClearCache(temp.Path);
        await search.SearchAsync("alpha", temp.Path, TestContext.Current.CancellationToken);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task SearchSkipsSymlinkedDirectories()
    {
        using var temp = new TemporaryDirectory();
        var target = temp.Folder("target");
        var file = temp.File("target/match.txt");
        Directory.CreateSymbolicLink(Path.Combine(temp.Path, "link"), target);
        var results = (await _searchService.SearchAsync("match", temp.Path, TestContext.Current.CancellationToken))
            .Cast<FileSystemObject>().ToArray();
        Assert.Equal(file, Assert.Single(results).Path);
    }

    [Fact]
    public async Task SearchStopsAtMaxResultsAndWarns()
    {
        using var temp = new TemporaryDirectory();
        var entries = Enumerable.Range(0, SearchService.MaxResults + 5)
            .Select(i => new FileSystemEntry(temp.Path, $"match{i}.txt", false, false))
            .ToArray();
        var fs = new Mock<IFileSystemService>();
        fs.Setup(x => x.EnumerateEntries(temp.Path, It.IsAny<CancellationToken>())).Returns(entries);
        var search = new SearchService(fs.Object);
        var results = Assert.IsType<SearchResults>(await search.SearchAsync("match", temp.Path, TestContext.Current.CancellationToken));
        Assert.Equal(SearchService.MaxResults, results.Count);
        Assert.Contains(results.Warnings, warning => warning.Contains(SearchService.MaxResults.ToString()));
    }

    [Fact]
    public async Task CancelledQueryDoesNotCancelSharedIndexBuild()
    {
        using var temp = new TemporaryDirectory();
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fs = new Mock<IFileSystemService>();
        fs.Setup(x => x.EnumerateEntries(temp.Path, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                started.TrySetResult(true);
                gate.Task.GetAwaiter().GetResult();
                return new[] { new FileSystemEntry(temp.Path, "match.txt", false, false) };
            });
        var search = new SearchService(fs.Object);
        using var cancellation = new CancellationTokenSource();
        var first = search.SearchAsync("match", temp.Path, cancellation.Token);
        await started.Task.WaitAsync(TestContext.Current.CancellationToken);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        gate.SetResult(true);
        var results = (await search.SearchAsync("match", temp.Path, TestContext.Current.CancellationToken))
            .Cast<FileSystemObject>().ToArray();
        Assert.Single(results);
    }

    [Fact]
    public async Task FilterAsync_ShouldFilterByExtension()
    {
        // Arrange
        var testFiles = new List<object>
        {
            new FileItem("test1.txt", Path.Combine(Path.GetTempPath(), "test1.txt"), 100, "Text", DateTime.Now, DateTime.Now, DateTime.Now, FileAttributes.Normal),
            new FileItem("test2.pdf", Path.Combine(Path.GetTempPath(), "test2.pdf"), 200, "PDF", DateTime.Now, DateTime.Now, DateTime.Now, FileAttributes.Normal),
            new FileItem("test3.txt", Path.Combine(Path.GetTempPath(), "test3.txt"), 300, "Text", DateTime.Now, DateTime.Now, DateTime.Now, FileAttributes.Normal)
        };

        var filters = new SearchFilters { Extension = ".txt" };

        // Act
        var results = await _searchService.FilterAsync(testFiles, filters);

        // Assert
        Assert.NotNull(results);
        Assert.Equal(2, results.Count());
    }

    [Fact]
    public async Task FilterAsync_ShouldFilterByName()
    {
        // Arrange
        var testFiles = new List<object>
        {
            new FileItem("document1.txt", Path.Combine(Path.GetTempPath(), "document1.txt"), 100, "Text", DateTime.Now, DateTime.Now, DateTime.Now, FileAttributes.Normal),
            new FileItem("document2.txt", Path.Combine(Path.GetTempPath(), "document2.txt"), 200, "Text", DateTime.Now, DateTime.Now, DateTime.Now, FileAttributes.Normal),
            new FileItem("image.png", Path.Combine(Path.GetTempPath(), "image.png"), 300, "Image", DateTime.Now, DateTime.Now, DateTime.Now, FileAttributes.Normal)
        };

        var filters = new SearchFilters { NameContains = "document" };

        // Act
        var results = await _searchService.FilterAsync(testFiles, filters);

        // Assert
        Assert.NotNull(results);
        Assert.Equal(2, results.Count());
    }

    [Fact]
    public async Task FilterAsync_ShouldFilterBySize()
    {
        // Arrange
        var testFiles = new List<object>
        {
            new FileItem("small.txt", Path.Combine(Path.GetTempPath(), "small.txt"), 100, "Text", DateTime.Now, DateTime.Now, DateTime.Now, FileAttributes.Normal),
            new FileItem("medium.txt", Path.Combine(Path.GetTempPath(), "medium.txt"), 10000, "Text", DateTime.Now, DateTime.Now, DateTime.Now, FileAttributes.Normal),
            new FileItem("large.txt", Path.Combine(Path.GetTempPath(), "large.txt"), 1000000, "Text", DateTime.Now, DateTime.Now, DateTime.Now, FileAttributes.Normal)
        };

        var filters = new SearchFilters { MinSize = 1000, MaxSize = 100000 };

        // Act
        var results = await _searchService.FilterAsync(testFiles, filters);

        // Assert
        Assert.NotNull(results);
        Assert.Single(results);
    }

    [Fact]
    public async Task FilterAsync_ShouldFilterByType()
    {
        // Arrange
        var testFiles = new List<object>
        {
            new FileItem("test.txt", Path.Combine(Path.GetTempPath(), "test.txt"), 100, "Text", DateTime.Now, DateTime.Now, DateTime.Now, FileAttributes.Normal),
            new DirectoryItem("folder", Path.Combine(Path.GetTempPath(), "folder"), DateTime.Now, DateTime.Now, DateTime.Now, FileAttributes.Normal),
            new FileItem("image.png", Path.Combine(Path.GetTempPath(), "image.png"), 200, "Image", DateTime.Now, DateTime.Now, DateTime.Now, FileAttributes.Normal)
        };

        var filters = new SearchFilters { IsFolder = true };

        // Act
        var results = await _searchService.FilterAsync(testFiles, filters);

        // Assert
        Assert.NotNull(results);
        Assert.Single(results);
    }
}
