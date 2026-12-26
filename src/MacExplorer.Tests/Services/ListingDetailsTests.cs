using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MacExplorer.Models;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class ListingDetailsTests
{
    [Fact]
    public async Task ListedItemsHaveTheSameDetailsAsItemsReadByPath()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating links needs extra rights on Windows.");
        using var temp = new TemporaryDirectory();
        string At(string name) => Path.Combine(temp.Path, name);
        File.WriteAllText(At("report.txt"), "content");
        File.WriteAllText(At(".hidden"), "x");
        File.WriteAllText(At("locked.md"), "locked");
        File.SetAttributes(At("locked.md"), FileAttributes.ReadOnly);
        Directory.CreateDirectory(At("folder"));
        Directory.CreateDirectory(At("Tool.app"));
        File.CreateSymbolicLink(At("link.txt"), At("report.txt"));
        File.CreateSymbolicLink(At("broken.txt"), At("missing.txt"));
        Directory.CreateSymbolicLink(At("folder link"), At("folder"));

        var listed = (await new FileSystemService().GetFileSystemObjectsAsync(temp.Path, TestContext.Current.CancellationToken))
            .Cast<FileSystemObject>().ToDictionary(item => item.Name);

        Assert.Equal(8, listed.Count);
        foreach (var item in listed.Values)
        {
            FileSystemObject byPath = item.IsFolder ? new DirectoryItem(item.Path) : new FileItem(item.Path);
            Assert.Equal(Details(byPath), Details(item));
        }
        Assert.Equal(7, listed["report.txt"].Size);
        Assert.True(listed[".hidden"].IsHidden);
        Assert.True(listed["locked.md"].IsReadOnly);
        Assert.True(listed["folder link"].IsFolder);
        Assert.Equal("Text Document", listed["link.txt"].Type);
        Assert.True(listed["broken.txt"].IsFile);
    }

    [Fact]
    public void AnItemThatDisappearsDuringTheListingIsNotAnError()
    {
        using var temp = new TemporaryDirectory();
        var file = Path.Combine(temp.Path, "gone.txt");
        var folder = Path.Combine(temp.Path, "gone");
        File.WriteAllText(file, "x");
        Directory.CreateDirectory(folder);
        var entries = new DirectoryInfo(temp.Path).EnumerateFileSystemInfos().ToArray();
        File.Delete(file);
        Directory.Delete(folder);
        foreach (var entry in entries) entry.Refresh();

        Assert.Equal("gone.txt", new FileItem(entries.OfType<FileInfo>().Single()).Name);
        Assert.Equal("gone", new DirectoryItem(entries.OfType<DirectoryInfo>().Single()).Name);
    }

    private static object Details(FileSystemObject item) => (item.Name, item.Path, item.Size, item.Type, item.Extension,
        (item.DateModified, item.DateCreated, item.DateAccessed, item.Attributes),
        (item.IsHidden, item.IsReadOnly, item.IsFolder, item.IsPackage, item.OpensAsFolder, item.Icon));
}
