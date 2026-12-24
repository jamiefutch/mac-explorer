using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Models;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class SearchQueryTests
{
    [Theory]
    [InlineData("report", "My Report.txt", true)]
    [InlineData("my report", "my report.txt", true)]
    [InlineData("*.pdf", "a.PDF", true)]
    [InlineData("*.pdf", "a.pdf.txt", false)]
    [InlineData("file?.txt", "file12.txt", false)]
    [InlineData("type:image", "a.png", true)]
    [InlineData("type:md", "a.md", true)]
    [InlineData("holiday type:image", "work.png", false)]
    [InlineData("\"type:x\"", "a type:x b", true)]
    [InlineData("12:30", "12:30 notes", true)]
    [InlineData("size:", "anything", true)]
    public void MatchesNames(string query, string name, bool expected) =>
        Assert.Equal(expected, SearchQuery.Parse(query).MatchesName(name, false));

    [Theory]
    [InlineData("size:>big")]
    [InlineData("modified:someday")]
    public void ExplainsFiltersItCannotRead(string query) => Assert.Throws<FormatException>(() => SearchQuery.Parse(query));

    [Fact]
    public async Task SearchCombinesSizeDateContentAndFolderFilters()
    {
        using var temp = new TemporaryDirectory();
        void Write(string name, string content, int daysOld = 0)
        {
            var path = Path.Combine(temp.Path, name);
            File.WriteAllText(path, content);
            File.SetLastWriteTime(path, DateTime.Now.AddDays(-daysOld));
        }
        // The phrase straddles the reader's block boundary.
        Write("large.txt", new string('x', 32 * 1024 - 3) + "Annual Report");
        Write("old.txt", "annual report", 30);
        Write("binary.bin", "\0annual report");
        temp.Folder("folder.txt");
        var service = new SearchService(new FileSystemService());
        async Task<string[]> Find(string query) => (await service.SearchAsync(query, temp.Path, TestContext.Current.CancellationToken))
            .Cast<FileSystemObject>().Select(item => item.Name).Order().ToArray();
        Assert.Equal(new[] { "large.txt", "old.txt" }, await Find("content:\"annual report\""));
        Assert.Equal(new[] { "large.txt" }, await Find("content:\"annual report\" modified:week"));
        Assert.Equal(new[] { "large.txt" }, await Find("size:>1kb"));
        Assert.Equal(new[] { "old.txt" }, await Find("*.txt size:<1kb"));
        Assert.Equal(new[] { "folder.txt" }, await Find("type:folder"));
    }

    [Fact]
    public async Task FileFiltersWorkAcrossManyCandidateGroups()
    {
        using var temp = new TemporaryDirectory();
        for (var i = 0; i < 450; i++) File.WriteAllText(Path.Combine(temp.Path, $"f{i:000}"), i % 100 == 99 ? "needle" : "hay");
        var results = await new SearchService(new FileSystemService()).SearchAsync("content:needle", temp.Path, TestContext.Current.CancellationToken);
        Assert.Equal(4, results.Count());
    }
}
