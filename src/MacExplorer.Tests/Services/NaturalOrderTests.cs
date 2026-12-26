using System;
using System.Linq;
using System.Threading.Tasks;
using MacExplorer.Models;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class NaturalOrderTests
{
    [Theory]
    [InlineData("Chapter 1|Chapter 2|Chapter 3|Chapter 10|Chapter 11|Chapter 20")]
    [InlineData("a.txt|B.txt|c.txt")]
    [InlineData("file02|file2|file10")]
    [InlineData("v1.2|v1.10|v2.0")]
    [InlineData("10000000000000000000000|20000000000000000000000|100000000000000000000000")]
    public void NumbersSortByValue(string names)
    {
        var expected = names.Split('|');
        Assert.Equal(expected, expected.Reverse().Order(NaturalOrder.Instance));
        Assert.Equal(expected, expected.Order(StringComparer.Ordinal).Order(NaturalOrder.Instance));
    }

    [Fact]
    public void NamesWithoutNumbersKeepTheirOrder()
    {
        string[] names = ["zebra", "Éclair", "eclipse", "apple", "Über", "umbra", "naïve", "native", "résumé", "resume", "_x", "a b", "a-b"];
        Assert.Equal(names.Order(StringComparer.CurrentCultureIgnoreCase), names.Order(NaturalOrder.Instance));
    }

    [Fact]
    public async Task ListingsAndColumnsUseIt()
    {
        using var temp = new TemporaryDirectory();
        foreach (var number in new[] { 10, 2, 1 })
        {
            temp.File($"file{number}.txt");
            temp.Folder($"folder{number}");
        }
        string[] expected = ["folder1", "folder2", "folder10", "file1.txt", "file2.txt", "file10.txt"];
        var items = (await new FileSystemService().GetFileSystemObjectsAsync(temp.Path)).Cast<FileSystemObject>().ToArray();
        Assert.Equal(expected, items.Select(item => item.Name));
        Assert.Equal(expected, items.Reverse().Order(new FoldersFirstComparer(ExplorerColumnCatalog.Name, false)).Select(item => item.Name));
        Assert.Equal(expected, items.Reverse().Order(new FoldersFirstComparer(ExplorerColumnCatalog.Path, false)).Select(item => item.Name));
    }
}
