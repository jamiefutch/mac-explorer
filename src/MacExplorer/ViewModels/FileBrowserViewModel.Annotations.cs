using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using MacExplorer.Models;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

/// <summary>Git status, Finder tags and folder sizes. None of these ever delays a listing.</summary>
public partial class FileBrowserViewModel
{
    private const string TagFilterPrefix = "tag:";
    private readonly ItemAnnotationService? _annotations;
    private IReadOnlyCollection<FileSystemObject> _annotated = Array.Empty<FileSystemObject>();
    private CancellationTokenSource? _annotationCts;
    // Every tab measures its own folder; share the disk between them.
    private static readonly SemaphoreSlim s_measuring = new(2, 2);

    /// <summary>The checked-out branch, or empty outside a repository.</summary>
    [ObservableProperty] private string _gitBranch = string.Empty;

    public bool SupportsTags => _annotations?.Tags.IsSupported == true;

    private bool IsShowingReleasedVolume => !string.IsNullOrWhiteSpace(CurrentPath)
        && _releasedVolumes.Any(root => Overlaps([CurrentPath], root));

    /// <summary>Reload everything for the listed items, replacing any load still running.</summary>
    public Task AnnotateAsync()
    {
        if (_annotations is null || _disposed) return Task.CompletedTask;
        _annotationCts?.Cancel();
        if (IsShowingReleasedVolume) return Task.CompletedTask;
        _annotationCts = new CancellationTokenSource();
        var token = _annotationCts.Token;
        var items = _unfiltered;
        return Task.WhenAll(LoadMarksAsync(items, token), GuardAsync(() => MeasureFoldersAsync(items, token)));
    }

    /// <summary>Reload only badges and tags, which other apps can change without touching the folder.</summary>
    public Task RefreshMarksAsync() => _annotations is null || _disposed || _annotationCts is null ? Task.CompletedTask
        : LoadMarksAsync(_unfiltered, _annotationCts.Token);

    private Task LoadMarksAsync(IReadOnlyCollection<FileSystemObject> items, CancellationToken token) => Task.WhenAll(
        GuardAsync(() => LoadGitStatusAsync(items, CurrentPath, token)),
        GuardAsync(() => LoadTagsAsync(items, token)));

    private static async Task GuardAsync(Func<Task> load)
    {
        try { await load(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Unable to load item details"); }
    }

    /// <summary>
    /// Copies what was known onto freshly listed items before they are shown. Without it every
    /// refresh would make badges blink, reorder a size sort, and empty a pane filtered by tag.
    /// </summary>
    private void SetUnfiltered(IReadOnlyCollection<FileSystemObject> items)
    {
        if (!ReferenceEquals(_unfiltered, items)) RunInBackground(RefreshFreeSpaceAsync, "Free space");
        _unfiltered = items;
        if (_annotations is null || ReferenceEquals(items, _annotated)) return;
        var known = new Dictionary<string, FileSystemObject>(PathSafety.Comparer);
        foreach (var item in _annotated) known[item.Path] = item;
        foreach (var item in items)
        {
            if (!known.TryGetValue(item.Path, out var old) || ReferenceEquals(old, item)) continue;
            (item.GitStatus, item.Tags) = (old.GitStatus, old.Tags);
            if (item.IsFolder) item.MeasuredSize = old.MeasuredSize;
        }
        _annotated = items;
    }

    private async Task LoadGitStatusAsync(IReadOnlyCollection<FileSystemObject> items, string folder, CancellationToken token)
    {
        var status = _annotations!.Settings.ShowGitStatus && folder.Length > 0
            ? await _annotations.Git.GetStatusAsync(folder, token) : null;
        token.ThrowIfCancellationRequested();
        GitBranch = status?.Branch ?? string.Empty;
        // A folder that is itself untracked or ignored covers everything inside it.
        var inherited = status?.Items.GetValueOrDefault(folder) ?? GitFileStatus.None;
        foreach (var item in items)
            item.GitStatus = status?.Items.GetValueOrDefault(item.Path, inherited) ?? GitFileStatus.None;
    }

    private async Task LoadTagsAsync(IReadOnlyCollection<FileSystemObject> items, CancellationToken token)
    {
        if (!SupportsTags) return;
        var snapshot = items.ToArray();
        var tags = await Task.Run(() => snapshot.Select(item =>
        {
            token.ThrowIfCancellationRequested();
            return _annotations!.Tags.Read(item.Path);
        }).ToArray(), token);
        token.ThrowIfCancellationRequested();
        for (var i = 0; i < snapshot.Length; i++) snapshot[i].Tags = tags[i];
        if (IsTagFilter) ReplaceFiles(_unfiltered);
    }

    private async Task MeasureFoldersAsync(IReadOnlyCollection<FileSystemObject> items, CancellationToken token)
    {
        // Unmeasured folders first: in a busy folder each refresh restarts this, and the last ones might never get a turn.
        var folders = items.Where(item => item.IsFolder).OrderBy(item => item.MeasuredSize is not null).ToArray();
        // A search can list thousands of nested folders, which would be measured over and over.
        var enabled = _annotations!.Settings.ShowFolderSizes && string.IsNullOrWhiteSpace(SearchQuery);
        foreach (var folder in folders)
        {
            if (!enabled) folder.MeasuredSize = null;
            folder.IsMeasuring = enabled && folder.MeasuredSize is null;
        }
        InvalidateSummary();
        if (!enabled) return;
        var changed = false;
        var sinceSummary = System.Diagnostics.Stopwatch.StartNew();
        foreach (var folder in folders)
        {
            FolderSize? size = null;
            // A linked folder's contents live, and are counted, somewhere else.
            if (!folder.Attributes.HasFlag(System.IO.FileAttributes.ReparsePoint))
            {
                await s_measuring.WaitAsync(token);
                try { size = await FolderSizeService.MeasureAsync(folder.Path, token); }
                finally { s_measuring.Release(); }
            }
            token.ThrowIfCancellationRequested();
            changed |= size != folder.MeasuredSize;
            folder.MeasuredSize = size;
            folder.IsMeasuring = false;
            if (sinceSummary.ElapsedMilliseconds < 250) continue;
            InvalidateSummary();
            sinceSummary.Restart();
        }
        InvalidateSummary();
        // The view sorts when it receives the items; do that once instead of moving rows for every folder.
        if (SortColumn == ExplorerColumnCatalog.Size && changed) OnPropertyChanged(nameof(Files));
    }

    private bool IsTagFilter => SupportsTags && FilterText.StartsWith(TagFilterPrefix, StringComparison.OrdinalIgnoreCase);

    private bool MatchesFilter(FileSystemObject item)
    {
        if (FilterText.Length == 0) return true;
        if (!IsTagFilter) return item.Name.Contains(FilterText, StringComparison.CurrentCultureIgnoreCase);
        var name = FilterText[TagFilterPrefix.Length..].Trim();
        return item.Tags.Any(tag => tag.Name.Contains(name, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>Adds the tag to every selected item, or removes it when all of them already have it.</summary>
    public async Task ToggleTagAsync(FinderTag tag)
    {
        if (!SupportsTags || SelectedItems.Count == 0) return;
        var paths = SelectedItems.Select(item => item.Path).ToArray();
        try
        {
            await Task.Run(() =>
            {
                // Read again: Finder may have changed the tags since they were listed.
                var current = paths.Select(path => (Path: path, Tags: _annotations!.Tags.Read(path))).ToArray();
                static bool Same(FinderTag a, FinderTag b) => string.Equals(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
                var remove = current.All(item => item.Tags.Any(existing => Same(existing, tag)));
                foreach (var (path, tags) in current)
                {
                    if (remove) _annotations!.Tags.Write(path, tags.Where(existing => !Same(existing, tag)).ToArray());
                    else if (!tags.Any(existing => Same(existing, tag))) _annotations!.Tags.Write(path, tags.Append(tag).ToArray());
                }
            });
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
        await AnnotateAsync();
    }

    public Task AddNewTagAsync() => _dialogs is null || SelectedItems.Count == 0 ? Task.CompletedTask
        : _dialogs.EditNameAsync("New tag", string.Empty, "Add", name => ToggleTagAsync(
            FinderTag.Standard.FirstOrDefault(tag => string.Equals(tag.Name, name.Trim(), StringComparison.CurrentCultureIgnoreCase))
            ?? new FinderTag(name.Trim(), 0)));
}
