using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MacExplorer.Services;

namespace MacExplorer.Tests;

/// <summary>The real filesystem with a folder standing in for Trash, which Linux test hosts do not have.</summary>
internal sealed class TrashingFileSystem(string trash) : FileSystemService, IFileSystemService
{
    public Exception? TrashError { get; set; }
    public string? FailCopyOf { get; set; }
    public bool FailStagedMove { get; set; }

    Task IFileSystemService.MoveAsync(string source, string destination) =>
        (FailStagedMove && Path.GetFileName(source).StartsWith(".macexplorer-", StringComparison.Ordinal)) || IsReadOnlyFolder(source)
            ? Task.FromException(new IOException("rename failed")) : MoveAsync(source, destination);

    private static bool IsReadOnlyFolder(string path) => !OperatingSystem.IsWindows() && Directory.Exists(path)
        && new DirectoryInfo(path).LinkTarget is null && (File.GetUnixFileMode(path) & UnixFileMode.UserWrite) == 0;

    Task<string?> IFileSystemService.MoveToTrashAsync(string path)
    {
        if (TrashError is not null) return Task.FromException<string?>(TrashError);
        var target = Path.Combine(trash, Guid.NewGuid().ToString("N") + "-" + Path.GetFileName(path));
        if (Directory.Exists(path)) Directory.Move(path, target); else File.Move(path, target);
        return Task.FromResult<string?>(target);
    }

    Task IFileSystemService.CopyAsync(string source, string destination, bool overwrite)
    {
        if (source != FailCopyOf) return CopyAsync(source, destination, overwrite);
        File.WriteAllText(destination, "partial");
        return Task.FromException(new IOException("disk full"));
    }
}
