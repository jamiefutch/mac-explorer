using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;

namespace MacExplorer.Tests;

internal sealed class ExplorerFixture
{
    public Mock<IFileSystemService> FileSystem { get; } = new();
    public Mock<ISearchService> Search { get; } = new();
    public Mock<IClipboardService> Clipboard { get; } = new();
    public Dictionary<string, FileSystemObject[]> Listings { get; } = new();
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "MacExplorer-tests", Guid.NewGuid().ToString("N"));
    private string[] _clipboardPaths = Array.Empty<string>();
    private ClipboardOperation? _operation;

    public ExplorerFixture()
    {
        FileSystem.Setup(x => x.GetFileSystemObjectsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string path, CancellationToken _) => Task.FromResult<IEnumerable<object>>(Listings.TryGetValue(path, out var items)
                ? items : Array.Empty<FileSystemObject>()));
        FileSystem.Setup(x => x.GetParentPath(It.IsAny<string>()))
            .Returns((string path) => string.IsNullOrWhiteSpace(path) ? null : Directory.GetParent(path)?.FullName);
        FileSystem.Setup(x => x.MoveToTrashAsync(It.IsAny<string>()))
            .ReturnsAsync((string?)null);
        Clipboard.Setup(x => x.GetClipboardPathsAsync()).Returns(() => Task.FromResult<IEnumerable<string>>(_clipboardPaths));
        Clipboard.Setup(x => x.GetClipboardOperation()).Returns(() => _operation);
        Clipboard.Setup(x => x.CopyAsync(It.IsAny<IEnumerable<string>>()))
            .Returns((IEnumerable<string> paths) => SetClipboard(paths, ClipboardOperation.Copy));
        Clipboard.Setup(x => x.CutAsync(It.IsAny<IEnumerable<string>>()))
            .Returns((IEnumerable<string> paths) => SetClipboard(paths, ClipboardOperation.Cut));
        Clipboard.Setup(x => x.ClearAsync()).Returns(() => SetClipboard(Array.Empty<string>(), null));
        Clipboard.Setup(x => x.PasteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>(),
                It.IsAny<IProgress<PasteProgressEventArgs>?>(), It.IsAny<PasteConflictResolver?>(), It.IsAny<PasteSnapshot?>()))
            .ReturnsAsync(new PasteResult(Array.Empty<PasteItemResult>()));
        Search.Setup(x => x.SearchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>()))
            .ReturnsAsync(Array.Empty<object>());
    }

    private Task SetClipboard(IEnumerable<string> paths, ClipboardOperation? operation)
    {
        _clipboardPaths = paths.ToArray();
        _operation = operation;
        Clipboard.Raise(x => x.ClipboardChanged += null, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public FileBrowserViewModel Browser() =>
        new(FileSystem.Object, Clipboard.Object, Search.Object, new UndoRedoService(FileSystem.Object), queue: Queue);
    public FileOperationQueue Queue { get; } = new();
    public FileItem File(string name) => new(Path.Combine(Root, name));
    public string Folder(string name) => Path.Combine(Root, name);
}

/// <summary>Owns one unique test directory; never cleans arbitrary clipboard paths.</summary>
internal sealed class TemporaryDirectory : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MacExplorer-tests-" + Guid.NewGuid().ToString("N"));
    public TemporaryDirectory() => Directory.CreateDirectory(Path);
    public string Folder(string name)
    {
        var result = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(result);
        return result;
    }
    public string File(string name, string content = "content")
    {
        var result = System.IO.Path.Combine(Path, name);
        System.IO.File.WriteAllText(result, content);
        return result;
    }
    public void Dispose()
    {
        // The owned, absolute directory is fixed at construction and scoped to this instance.
        if (!Directory.Exists(Path)) return;
        try { Directory.Delete(Path, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            FolderProtection.MakeTreeRemovable(Path);
            if (OperatingSystem.IsMacOS()) System.Diagnostics.Process.Start("/bin/chmod", new[] { "-RN", Path }).WaitForExit();
            Directory.Delete(Path, true);
        }
    }
}
