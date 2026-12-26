using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Services;

public class SettingsServiceTests
{
    [Fact]
    public void SaveWritesAtomicallyAndLeavesNoTempFiles()
    {
        using var dir = new TemporaryDirectory();
        var service = new SettingsService(dir.Path);
        service.Save(new ExplorerLocations { ThemeId = "custom", ShowDotFiles = true });

        var files = Directory.GetFiles(dir.Path);
        Assert.Contains(files, path => path.EndsWith("config.json", StringComparison.Ordinal));
        Assert.DoesNotContain(files, path => path.EndsWith(".tmp", StringComparison.Ordinal));

        var loaded = service.Load(new ExplorerLocations());
        Assert.Equal("custom", loaded.ThemeId);
        Assert.True(loaded.ShowDotFiles);
    }

    [Fact]
    public void CorruptSettingsFallBackToDefaultsAndPreserveBackup()
    {
        using var dir = new TemporaryDirectory();
        var config = Path.Combine(dir.Path, "config.json");
        File.WriteAllText(config, "{ not valid json");
        var service = new SettingsService(dir.Path);

        var loaded = service.Load(new ExplorerLocations { ThemeId = "default" });

        Assert.Equal("default", loaded.ThemeId);
        var backup = Path.Combine(dir.Path, "config.json.bak");
        Assert.True(File.Exists(backup));
        Assert.Equal("{ not valid json", File.ReadAllText(backup));
    }

    [Fact]
    public void WithFallbacksPreservesLiveRefreshSetting()
    {
        var defaults = ExplorerLocations.CreateDefault();
        var configured = new ExplorerLocations { LiveRefreshEnabled = false };

        var resolved = configured.WithFallbacks(defaults);

        Assert.False(resolved.LiveRefreshEnabled);
        Assert.True(ExplorerLocations.CreateDefault().LiveRefreshEnabled);
    }
}

public class FileTransferTests
{
    private static FileBrowserViewModel CreateBrowser(IFileSystemService fileSystem)
    {
        var clipboard = new Mock<IClipboardService>();
        clipboard.Setup(x => x.GetClipboardPathsAsync()).ReturnsAsync(Array.Empty<string>());
        var search = new Mock<ISearchService>();
        search.Setup(x => x.SearchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>()))
            .ReturnsAsync(Array.Empty<object>());
        return new FileBrowserViewModel(fileSystem, clipboard.Object, search.Object, new UndoRedoService(fileSystem));
    }

    [Fact]
    public async Task CopyTransferKeepsExistingDestinationAndUsesCollisionSuffix()
    {
        using var dir = new TemporaryDirectory();
        var destination = dir.Folder("dest");
        var source = dir.File("a.txt", "new content");
        File.WriteAllText(Path.Combine(destination, "a.txt"), "existing");
        var browser = CreateBrowser(new FileSystemService());

        await browser.TransferPathsAsync(new[] { source }, destination, copy: true);

        Assert.True(File.Exists(source));
        Assert.Equal("existing", File.ReadAllText(Path.Combine(destination, "a.txt")));
        Assert.Equal("new content", File.ReadAllText(Path.Combine(destination, "a 1.txt")));
        Assert.Contains("Copied 1", browser.StatusMessage);
    }

    [Fact]
    public async Task MoveTransferMovesFileAndSkipsSameFolderNoOp()
    {
        using var dir = new TemporaryDirectory();
        var destination = dir.Folder("dest");
        var source = dir.File("move.txt", "payload");
        var browser = CreateBrowser(new FileSystemService());

        await browser.TransferPathsAsync(new[] { source }, destination, copy: false);

        Assert.False(File.Exists(source));
        Assert.Equal("payload", File.ReadAllText(Path.Combine(destination, "move.txt")));

        await browser.TransferPathsAsync(new[] { Path.Combine(destination, "move.txt") }, destination, copy: false);
        Assert.True(File.Exists(Path.Combine(destination, "move.txt")));
        Assert.False(File.Exists(Path.Combine(destination, "move 1.txt")));
    }

    [Fact]
    public async Task LiveRefreshPicksUpNewFilesAfterDebounce()
    {
        using var dir = new TemporaryDirectory();
        var browser = CreateBrowser(new FileSystemService());
        browser.LiveRefreshEnabled = true;
        await browser.NavigateToAsync(dir.Path, TestContext.Current.CancellationToken);
        Assert.Empty(browser.Files);

        File.WriteAllText(Path.Combine(dir.Path, "appeared.txt"), "x");

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (browser.Files.Count == 0 && DateTime.UtcNow < deadline)
            await Task.Delay(50, TestContext.Current.CancellationToken);

        Assert.Contains(browser.Files, item => item.Name == "appeared.txt");
        browser.Dispose();
    }
}
