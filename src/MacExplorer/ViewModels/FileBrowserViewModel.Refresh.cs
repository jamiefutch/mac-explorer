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

/// <summary>Keeps the listing current after changes on disk.</summary>
public partial class FileBrowserViewModel
{
    public async Task RefreshIfAffectedAsync(IReadOnlyCollection<string> dirs)
    {
        var affected = dirs.ToArray();
        if (string.IsNullOrWhiteSpace(CurrentPath)) return;
        // A mutation in an ancestor may have removed/renamed our current folder.
        // Search results can also include descendants of the current folder.
        if (affected.Any(x => PathSafety.Comparer.Equals(PathSafety.FullPath(x), CurrentPath)
            || IsLexicalDescendant(CurrentPath, PathSafety.FullPath(x))
            || (!string.IsNullOrWhiteSpace(SearchQuery) && IsLexicalDescendant(x, CurrentPath)))
            || (IsTrash && affected.Any(_trash!.IsInTrash)))
        {
            if (IsWorking)
            {
                _refreshPending = true;
                if (_isRefreshing) await _backgroundRefreshFinished;
                return;
            }
            await RefreshInBackgroundAsync();
        }
    }

    /// <summary>The pane stays usable meanwhile, and opening another folder ends it.</summary>
    private async Task RefreshInBackgroundAsync()
    {
        using var cancellation = new CancellationTokenSource();
        var finished = new TaskCompletionSource();
        var started = Environment.TickCount64;
        (_backgroundRefresh, _backgroundRefreshFinished, _isRefreshing) = (cancellation, finished.Task, true);
        try { await RefreshCoreAsync(cancellation.Token); }
        finally
        {
            _watcher.LastRefreshDuration = Environment.TickCount64 - started;
            (_backgroundRefresh, _isRefreshing) = (null, false);
            NotifyAvailability();
            finished.SetResult();
        }
    }

    private Task StopBackgroundRefreshAsync()
    {
        _backgroundRefresh?.Cancel();
        return _backgroundRefreshFinished;
    }

    private void OnUndoRedoOperationApplied(object? sender, FileOperationCompletedEventArgs args)
    {
        if (args.AffectedDirectories.Count == 0)
        {
            NotifyAvailability();
            return;
        }

        if (Avalonia.Application.Current == null || Dispatcher.UIThread.CheckAccess())
            RunInBackground(() => RefreshIfAffectedAsync(args.AffectedDirectories), "Undo/redo refresh");
        else
            Dispatcher.UIThread.Post(() => RunInBackground(() => RefreshIfAffectedAsync(args.AffectedDirectories), "Undo/redo refresh"));
    }

    private void UpdateWatcher()
    {
        if (_disposed) return;
        var path = _liveRefreshEnabled ? CurrentPath : null;
        if (string.IsNullOrWhiteSpace(path) || _releasedVolumes.Any(IsOnVolume) || !Directory.Exists(path)) _watcher.Stop();
        else _watcher.Watch(path);
    }

    private void OnFolderChanged()
    {
        if (_disposed || !_liveRefreshEnabled) return;
        void Trigger()
        {
            if (_disposed || !_liveRefreshEnabled || string.IsNullOrWhiteSpace(CurrentPath) || _releasedVolumes.Any(IsOnVolume)) return;
            if (!string.IsNullOrWhiteSpace(SearchQuery) && Directory.Exists(CurrentPath))
            {
                _listingIsStale = true;
                return;
            }
            RunInBackground(() => RefreshIfAffectedAsync(new[] { CurrentPath }), "Live refresh");
        }
        if (Avalonia.Application.Current == null) Trigger();
        else Dispatcher.UIThread.Post(Trigger);
    }
}
