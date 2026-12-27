using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MacExplorer.Services;

public sealed record FolderSize(long Bytes, int UnreadableFolders, int Items = 0, int Files = 0);
public sealed record DiskUsageEntry(string Path, bool IsFolder, long Bytes)
{
    public string Name => System.IO.Path.GetFileName(Path);
}
public sealed record DiskUsage(IReadOnlyList<DiskUsageEntry> Entries, long TotalBytes, int UnreadableFolders);

/// <summary>Adds up file lengths. Symbolic links are counted as nothing and never followed.</summary>
public static class FolderSizeService
{
    // Other disks, devices, or a second view of the same files. Counted only when measured directly.
    private static readonly HashSet<string> s_separate = new(StringComparer.Ordinal)
        { "/System/Volumes", "/Volumes", "/dev", "/proc", "/sys" };

    public static Task<FolderSize> MeasureAsync(string folder, CancellationToken cancellationToken) =>
        Task.Run(() => Measure(folder, cancellationToken), cancellationToken);

    internal static FolderSize Measure(string folder, CancellationToken cancellationToken, Action<FolderSize>? progress = null)
    {
        long bytes = 0;
        var unreadable = 0;
        var items = 0;
        var files = 0;
        var sinceReport = System.Diagnostics.Stopwatch.StartNew();
        var pending = new Stack<string>();
        pending.Push(folder);
        while (pending.TryPop(out var current))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (progress is not null && sinceReport.ElapsedMilliseconds >= 100)
            {
                progress(new FolderSize(bytes, unreadable, items));
                sinceReport.Restart();
            }
            try
            {
                foreach (var (path, isFolder, length) in Children(current))
                {
                    if ((++items & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                    if (isFolder) pending.Push(path);
                    else { bytes += length; files++; }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { unreadable++; }
        }
        return new FolderSize(bytes, unreadable, items, files);
    }

    /// <summary>The items directly inside a folder, largest first.</summary>
    public static Task<DiskUsage> MeasureChildrenAsync(string folder, IProgress<string>? progress, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var entries = new List<DiskUsageEntry>();
        var unreadable = 0;
        foreach (var (path, isFolder, length) in Children(folder).ToArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(Path.GetFileName(path));
            var size = isFolder ? Measure(path, cancellationToken) : new FolderSize(length, 0);
            unreadable += size.UnreadableFolders;
            entries.Add(new DiskUsageEntry(path, isFolder, size.Bytes));
        }
        return new DiskUsage(entries.OrderByDescending(entry => entry.Bytes).ToArray(), entries.Sum(entry => entry.Bytes), unreadable);
    }, cancellationToken);

    private static IEnumerable<(string Path, bool IsFolder, long Length)> Children(string folder) =>
        new FileSystemEnumerable<(string, bool, long)>(folder,
            (ref System.IO.Enumeration.FileSystemEntry entry) => (entry.ToFullPath(), entry.IsDirectory, entry.IsDirectory ? 0 : entry.Length),
            new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 })
        {
            ShouldIncludePredicate = (ref System.IO.Enumeration.FileSystemEntry entry) => (entry.Attributes & FileAttributes.ReparsePoint) == 0
                && !(entry.IsDirectory && entry.Directory.Length <= 7 && s_separate.Contains(entry.ToFullPath()))
        };
}
