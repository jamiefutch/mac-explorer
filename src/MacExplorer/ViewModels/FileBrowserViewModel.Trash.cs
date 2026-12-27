using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Models;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

public partial class FileBrowserViewModel
{
    private readonly TrashService? _trash;

    public bool IsTrash => _trash?.IsTrash(CurrentPath) == true;
    /// <summary>True for the Trash and for folders inside it, where nothing can be added or renamed.</summary>
    public bool IsInTrash => _trash?.IsInTrash(CurrentPath) == true;
    /// <summary>Items come from different folders, so the view says which.</summary>
    public bool ShowsLocation => IsShowingSearchResults || IsTrash;
    public bool HasSingleSelection => !IsBusy && SelectedItems.Count == 1;
    public bool CanPutBack => !IsBusy && _trash is not null && IsInTrash
        && SelectedItems.Any(item => _trash.OriginalOf(item.Path) is not null);
    public bool CanEmptyTrash => !IsBusy && IsTrash && _listing.Count > 0;

    private void EnsureNotInTrash(string folder)
    {
        if (_trash?.IsInTrash(folder) == true)
            throw new InvalidOperationException("Items in the Trash cannot be added or renamed. Put the item back first.");
    }

    private List<FileSystemObject> ShowOriginalLocations(List<FileSystemObject> items)
    {
        foreach (var item in items)
            item.Location = _trash!.OriginalOf(item.Path) is { } original ? Path.GetDirectoryName(original) ?? string.Empty : string.Empty;
        return items;
    }

    private async Task<List<FileSystemObject>> FetchTrashAsync(CancellationToken cancellationToken)
    {
        var items = new List<FileSystemObject>();
        foreach (var folder in await Task.Run(_trash!.Folders, cancellationToken))
        {
            try { items.AddRange(await FetchFolderAsync(folder, cancellationToken)); }
            catch (Exception ex) when (ex is (IOException or UnauthorizedAccessException) && !_trash.IsTrash(folder))
            {
                Serilog.Log.Warning(ex, "Unable to list the Trash of a drive {Path}", folder);
            }
        }
        return ShowOriginalLocations(items);
    }

    /// <summary>Move items back to where Mac Explorer took them from.</summary>
    public async Task PutBackAsync(IReadOnlyList<string> paths)
    {
        if (_trash is null) return;
        var plan = paths.Select(path => (Source: path, Target: _trash.OriginalOf(path))).ToArray();
        var affected = plan.SelectMany(item => new[] { CurrentPath, Path.GetDirectoryName(item.Source), Path.GetDirectoryName(item.Target) })
            .OfType<string>().Distinct(PathSafety.Comparer).ToArray();
        var operation = Begin(TitleFor("Putting", "back", paths), [.. paths, .. plan.Select(item => item.Target).OfType<string>()], mayWait: true);
        var (activity, token) = (operation.Activity!, operation.CancellationToken);
        var conflicts = new PasteConflictSession((conflict, cancellation) => ResolveConflictAsync(activity, conflict, cancellation));
        var undo = new List<UndoableOperation>();
        var failures = new List<string>();
        var restored = 0;
        var processed = 0;
        try
        {
            await MutateAsync(operation, affected, () => RecordAfterAsync(undo, async () =>
            {
                foreach (var (source, target) in plan)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if (target is null)
                            throw new InvalidOperationException("Mac Explorer does not know where it was. Use Reveal in Finder and put it back there.");
                        var steps = await PutBackAsync(source, target, conflicts, plan.Length - processed, token);
                        undo.AddRange(steps);
                        if (steps.Length > 0) restored++;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Serilog.Log.Warning(ex, "Unable to put back {Path}", source);
                        failures.Add($"{Path.GetFileName(source)}: {ex.Message}");
                    }
                    processed++;
                    UpdateOperation(activity, processed, plan.Length, $"Checked {Path.GetFileName(source)}.");
                }
            }));
            var summary = $"Put back {restored} item(s)" + (failures.Count > 0 ? $"; {failures.Count} failed. {failures[0]}" : string.Empty);
            FinishOperation(activity, failures.Count == 0 ? "Completed" : "Completed with errors", summary);
            StatusMessage = summary;
            if (failures.Count > 0) await NotifyOperationFailureAsync("Put Back failed", string.Join("\n", failures.Take(5)));
        }
        catch (OperationCanceledException)
        {
            FinishOperation(activity, "Cancelled", $"{restored} item(s) were put back before cancellation.");
            StatusMessage = $"Cancelled after putting back {restored} item(s)";
        }
        catch (Exception ex)
        {
            FinishOperation(activity, "Failed", ex.Message);
            throw;
        }
    }

    private async Task<UndoableOperation[]> PutBackAsync(string source, string target, PasteConflictSession conflicts,
        int remaining, CancellationToken cancellationToken)
    {
        var parent = Path.GetDirectoryName(target)!;
        var drive = target.Split('/') is ["", "Volumes", var name, ..] ? $"/Volumes/{name}" : null;
        if (drive is not null && !Directory.Exists(drive)) throw new IOException($"The drive {Path.GetFileName(drive)} is not connected.");
        await Task.Run(() => Directory.CreateDirectory(parent), cancellationToken);
        string? replaced = null;
        if (Path.Exists(target))
        {
            var action = await conflicts.ResolveAsync(new PasteConflict(source, target, remaining), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (action == PasteConflictAction.Skip) return [];
            if (action == PasteConflictAction.Replace) replaced = await _fileSystemService.MoveToTrashAsync(target);
            else target = FileTransfer.UniquePath(parent, Path.GetFileName(target), Directory.Exists(source));
        }
        try { await _fileSystemService.MoveAsync(source, target); }
        catch when (replaced is not null && !Path.Exists(target))
        {
            await _fileSystemService.MoveAsync(replaced, target);
            throw;
        }
        return FileTransfer.UndoSteps(source, new FileTransferResult(target, replaced is not null, replaced), copy: false);
    }

    /// <summary>Everything the Trash holds now, hidden items included.</summary>
    public async Task<IReadOnlyList<string>> ListTrashAsync() => _trash is null ? []
        : (await FetchTrashAsync(CancellationToken.None)).Select(item => item.Path).ToArray();

    /// <summary>Delete the given top-level Trash items. One that cannot be deleted does not stop the others.</summary>
    public async Task EmptyTrashAsync(IReadOnlyList<string> paths)
    {
        if (_trash is null || paths.Count == 0) return;
        if (paths.Any(path => Path.GetDirectoryName(path) is not { } folder || !_trash.IsInTrash(folder)))
            throw new InvalidOperationException("Only items in the Trash can be deleted this way.");
        var operation = Begin("Emptying the Trash", paths, mayWait: true);
        var (activity, token) = (operation.Activity!, operation.CancellationToken);
        var processed = 0;
        var failures = new List<string>();
        try
        {
            await MutateAsync(operation, [_trash.TrashPath], async () =>
            {
                foreach (var path in paths)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        await Task.Run(() => FolderProtection.MakeTreeRemovable(path), token);
                        await _fileSystemService.DeleteAsync(path, permanently: true);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Serilog.Log.Warning(ex, "Unable to delete {Path} from the Trash", path);
                        failures.Add($"{Path.GetFileName(path)}: {ex.Message}");
                    }
                    processed++;
                    UpdateOperation(activity, processed, paths.Count, $"Deleted {processed - failures.Count} item(s).");
                }
            });
            var summary = $"Deleted {processed - failures.Count} item(s) from the Trash"
                + (failures.Count > 0 ? $"; {failures.Count} failed. {failures[0]}" : string.Empty);
            FinishOperation(activity, failures.Count == 0 ? "Completed" : "Completed with errors", summary);
            StatusMessage = summary;
            if (failures.Count > 0) await NotifyOperationFailureAsync("Some items could not be deleted", string.Join("\n", failures.Take(5)));
        }
        catch (OperationCanceledException)
        {
            FinishOperation(activity, "Cancelled", $"{processed - failures.Count} item(s) were deleted before cancellation.");
            StatusMessage = $"Cancelled after deleting {processed - failures.Count} item(s)";
        }
        catch (Exception ex)
        {
            FinishOperation(activity, "Failed", ex.Message);
            throw;
        }
    }
}
