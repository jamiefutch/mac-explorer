using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MacExplorer.Dialogs;
using MacExplorer.Models;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

/// <summary>Lets go of a drive before it is ejected and leaves it once it is gone.</summary>
public partial class FileBrowserViewModel
{
    private readonly Queue<(string Mount, string? Message)> _removedVolumes = new();
    private readonly HashSet<string> _releasedVolumes = new(PathSafety.Comparer);

    /// <summary>Leaves an ejected volume, now or as soon as the pane finishes its current work.</summary>
    internal Task LeaveRemovedVolumeAsync(string mountPath, string? message = null)
    {
        _removedVolumes.Enqueue((PathSafety.FullPath(mountPath), message));
        return LeaveRemovedVolumesAsync();
    }

    private async Task LeaveRemovedVolumesAsync()
    {
        while (!_disposed && !IsWorking && _removedVolumes.TryDequeue(out var removed))
        {
            var (mount, message) = removed;
            if (!IsOnVolume(mount)) continue;
            _refreshPending = false;
            StopSearch();
            _searchService.ClearCache(CurrentPath);
            SetQuerySilently(string.Empty);
            IsWorking = true;
            // Start above the mount: an empty mount directory can linger and would list successfully.
            try { await OpenNearestParentAsync(mount, CancellationToken.None); }
            finally { IsWorking = false; }
            if (_refreshPending) await RefreshCoreAsync(CancellationToken.None);
            var name = Path.GetFileName(mount) is { Length: > 0 } segment ? segment : mount;
            StatusMessage = message ?? $"The drive \"{name}\" is no longer available."
                + (string.IsNullOrWhiteSpace(CurrentPath) ? " No accessible parent folder." : " Opened the nearest accessible parent.");
            await ResumeDeferredSearchAsync();
        }
    }

    private bool IsOnVolume(string root) => !string.IsNullOrWhiteSpace(CurrentPath)
        && (PathSafety.Comparer.Equals(CurrentPath, root) || IsLexicalDescendant(CurrentPath, root));

    /// <summary>Whether a file operation reads or writes below <paramref name="root"/>, or replaces one of its parents.</summary>
    internal bool IsOperatingOn(string root) => _queue.IsOperatingOn(root);

    internal static bool Overlaps(IEnumerable<string> paths, string root) => paths.Any(path =>
        PathSafety.Comparer.Equals(PathSafety.FullPath(path), root) || IsLexicalDescendant(path, root) || IsLexicalDescendant(root, path));

    /// <summary>Stops this pane's own reads of a volume that is about to be ejected, until <see cref="ResumeWatching"/>.</summary>
    internal void ReleaseVolume(string root)
    {
        _releasedVolumes.Add(root);
        if (IsSearching && Overlaps([CurrentPath], root)) ClearSearch();
        if (IsShowingReleasedVolume) _annotationCts?.Cancel();
        UpdateWatcher();
    }

    internal bool IsWatching => _watcher.IsWatching;
    internal void ResumeWatching(string root)
    {
        var wasPaused = IsShowingReleasedVolume;
        if (!_releasedVolumes.Remove(root)) return;
        UpdateWatcher();
        if (wasPaused && Directory.Exists(CurrentPath)) _ = AnnotateAsync();
    }
}
