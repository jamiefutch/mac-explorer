using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using MacExplorer.Dialogs;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

public partial class FileBrowserViewModel
{
    private const int HistoryNoticeDelay = 500;
    private readonly IFileOperationQueue _queue;
    private readonly List<FileOperation> _operations = [];

    public IFileOperationQueue Queue => _queue;
    /// <summary>An operation that this pane started is running or waiting.</summary>
    public bool HasRunningOperation => _operations.Count > 0;
    public bool IsCopying => HasRunningOperation && _operations.All(operation => operation.IsCopy);
    public bool CanCancelOperation => _operations.Any(operation => operation.Activity is { CanCancel: true });
    private IExplorerDialogService? OpenDialogs => _dialogs is { IsClosed: false } dialogs ? dialogs : _queue.OpenDialogs?.Invoke();

    [RelayCommand(CanExecute = nameof(CanCancelOperation))]
    private void CancelOperation()
    {
        foreach (var operation in _operations.ToArray()) Cancel(operation);
    }

    private void Cancel(FileOperation operation)
    {
        operation.Cancel();
        NotifyAvailability();
    }

    private static FileOperation Quick(params string[] paths) => new(paths);

    private FileOperation Begin(string title, IReadOnlyCollection<string> paths, bool copying = false, bool mayWait = false,
        IReadOnlyCollection<string>? drivePaths = null)
    {
        var activity = new FileOperationActivityViewModel
        {
            Title = title, Status = "Starting", IsActive = true, IsIndeterminate = true, CanCancel = true
        };
        var operation = new FileOperation(paths, copying) { Activity = activity, MayWait = mayWait, DrivePaths = drivePaths ?? [] };
        activity.CancelCommand = new RelayCommand(() => Cancel(operation));
        activity.DismissCommand = new RelayCommand(() => DismissOperation(activity));
        return operation;
    }

    private static string TitleFor(string verb, string place, IReadOnlyList<string> paths) =>
        $"{verb} {(paths.Count == 1 ? $"“{Path.GetFileName(paths[0])}”" : $"{paths.Count} items")} {place}";

    private static IEnumerable<string> DrivePaths(IReadOnlyList<string> sources) =>
        sources.Count <= 20 ? sources : sources.Select(Path.GetDirectoryName).OfType<string>().Distinct(PathSafety.Comparer);

    private void FinishOperation(FileOperationActivityViewModel activity, string status, string details)
    {
        activity.Status = status;
        activity.Details = details;
        activity.IsActive = false;
        activity.IsIndeterminate = false;
        activity.CanCancel = false;
        activity.CanDismiss = true;
        _queue.NotifyChanged();
    }

    private void OnQueueChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(VisibleOperations));
        OnPropertyChanged(nameof(HasVisibleOperations));
        OnPropertyChanged(nameof(HasOperationHistory));
        OnPropertyChanged(nameof(HasCompletedOperations));
        OnPropertyChanged(nameof(Queue));
        NotifyAvailability();
    }

    private void OnFoldersChanged(object? sender, FileOperationCompletedEventArgs args)
    {
        if (sender != this) RunInBackground(() => RefreshIfAffectedAsync(args.AffectedDirectories), "Refresh after an operation");
        RunInBackground(RefreshFreeSpaceAsync, "Free space");
    }

    private async Task MutateAsync(FileOperation operation, IReadOnlyCollection<string> affected, Func<Task> work, Func<string[]?>? select = null)
    {
        var (path, selection) = (CurrentPath, SelectedItems.Select(item => item.Path).ToHashSet(PathSafety.Comparer));
        _operations.Add(operation);
        OnPropertyChanged(nameof(HasRunningOperation));
        var hasStarted = false;
        try
        {
            await _queue.RunAsync(operation, async () =>
            {
                hasStarted = true;
                await work();
            }, async () =>
            {
                if (!hasStarted) return;
                if (select?.Invoke() is { } created && PathSafety.Comparer.Equals(path, CurrentPath) && selection.SetEquals(SelectedItems.Select(item => item.Path)))
                    _preferredSelection = created;
                await RefreshIfAffectedAsync(affected);
                if (affected.Count > 0) AnnounceOperation(affected);
            });
        }
        finally
        {
            _operations.Remove(operation);
            OnPropertyChanged(nameof(HasRunningOperation));
            NotifyAvailability();
        }
    }

    private static void UpdateOperation(FileOperationActivityViewModel activity, int processed, int total, string details)
    {
        activity.Progress = total == 0 ? 100 : Math.Clamp(processed * 100d / total, 0, 100);
        activity.IsIndeterminate = false;
        activity.Status = $"{processed} of {total} items";
        activity.Details = details;
    }

    private static void UpdateOperation(FileOperationActivityViewModel activity, ByteProgress bytes, string details)
    {
        activity.IsIndeterminate = bytes.Fraction is null;
        activity.Progress = (bytes.Fraction ?? 0) * 100;
        activity.Status = bytes.Percent;
        activity.Details = $"{details} {bytes.Text}";
    }

    /// <summary>Record whatever completed as one undo step, even when the work fails or is cancelled part-way.</summary>
    private async Task RecordAfterAsync(List<UndoableOperation> completed, Func<Task> work)
    {
        try { await work(); }
        finally { await _undoRedoService.RecordOperationsAsync(completed); }
    }

    private async Task<PasteConflictDecision?> ResolveConflictAsync(FileOperationActivityViewModel activity, PasteConflict conflict,
        CancellationToken cancellationToken)
    {
        if (Avalonia.Application.Current is not null && !Dispatcher.UIThread.CheckAccess())
            return await Dispatcher.UIThread.InvokeAsync(() => ResolveConflictAsync(activity, conflict, cancellationToken));
        using var question = await _queue.EnterQuestionAsync(cancellationToken);
        if (OpenDialogs is not { } dialogs) return null;
        activity.Status = "Waiting for your answer";
        return await dialogs.ResolveConflictAsync(conflict, cancellationToken);
    }

    [RelayCommand(CanExecute = nameof(CanPaste), AllowConcurrentExecutions = true)]
    private async Task PasteAsync()
    {
        var destination = CurrentPath;
        var clipboardOperation = _clipboardService.GetClipboardOperation() ?? ClipboardOperation.Copy;
        var copying = clipboardOperation != ClipboardOperation.Cut;
        var affected = new HashSet<string>(PathSafety.Comparer);
        FileOperationActivityViewModel? activity = null;
        try
        {
            var paths = (await _clipboardService.GetClipboardPathsAsync()).ToArray();
            if (!copying && _queue.IsRemoving(paths))
            {
                StatusMessage = "These items are already being moved";
                return;
            }
            var targets = paths.Select(path => Path.Combine(destination, Path.GetFileName(path)));
            var verb = copying ? "Copying" : "Moving";
            var operation = Begin(TitleFor(verb, $"to {Path.GetFileName(destination)}", paths), [.. paths, .. targets, .. paths.Length == 0 ? [destination] : Array.Empty<string>()],
                copying, true, [.. DrivePaths(paths), destination]);
            activity = operation.Activity!;
            var progress = new Progress<PasteProgressEventArgs>(args =>
            {
                if (!activity.IsActive || !activity.CanCancel) return;
                var details = $"{verb} {Path.GetFileName(args.SourcePath)}.";
                if (args.Bytes is { } bytes) UpdateOperation(activity, bytes, details);
                else UpdateOperation(activity, args.CompletedCount, args.TotalCount, details);
            });
            PasteResult result = null!;
            PasteItemResult[] successes = [];
            PasteItemResult[] failures = [];
            PasteItemResult? partial = null;
            await MutateAsync(operation, affected, async () =>
            {
                result = await _clipboardService.PasteAsync(destination, operation.CancellationToken, progress,
                    (conflict, cancellation) => ResolveConflictAsync(activity, conflict, cancellation), new PasteSnapshot(paths, clipboardOperation));
                successes = result.Items.Where(item => item.Status == PasteItemStatus.Succeeded).ToArray();
                failures = result.Items.Where(item => item.Status == PasteItemStatus.Failed).ToArray();
                partial = result.Items.FirstOrDefault(item => item.IsPartial);
                PasteItemResult[] created = partial is null ? successes : [.. successes, partial];
                foreach (var item in created) affected.Add(Path.GetDirectoryName(item.DestinationPath)!);
                if (failures.Length > 0) affected.Add(destination);
                foreach (var item in created.Concat(failures).Where(item => item.Operation == ClipboardOperation.Cut))
                    affected.Add(Path.GetDirectoryName(item.SourcePath)!);
                operation.HasFailed = failures.Length > 0;
                await _undoRedoService.RecordOperationsAsync(created.SelectMany(item => FileTransfer.UndoSteps(item.SourcePath,
                    item.Transfer ?? new FileTransferResult(item.DestinationPath, ReplacedTrashPath: item.ReplacedTrashPath),
                    item.Operation != ClipboardOperation.Cut)).ToArray());
            }, () => (partial is null ? successes : [.. successes, partial]).Select(item => item.DestinationPath).ToArray());
            var skipped = result.Items.Count(item => item.Status == PasteItemStatus.Skipped);
            var details = $"{successes.Length} succeeded; {skipped} skipped; {failures.Length} failed.";
            var partialNote = partial is null ? "" : $" “{Path.GetFileName(partial.DestinationPath)}” was copied in part.";
            details += partialNote;
            if (failures.Length > 0) details += $" {failures[0].Error}";
            if (result.ClipboardSyncError is not null) details += $" Clipboard update failed: {result.ClipboardSyncError}";
            UpdateOperation(activity, result.Items.Count, result.Items.Count, details);
            FinishOperation(activity, result.IsCancelled ? "Cancelled" : failures.Length > 0 ? "Completed with errors" : "Completed", details);
            var collision = successes.FirstOrDefault(item =>
                !PathSafety.Comparer.Equals(Path.GetFileName(item.SourcePath), Path.GetFileName(item.DestinationPath)));
            StatusMessage = $"Pasted {successes.Length}; skipped {skipped}; failed {failures.Length}"
                + (collision is null ? "" : $"; kept existing items and created {Path.GetFileName(collision.DestinationPath)}")
                + (result.ClipboardSyncError is null ? "" : $"; clipboard update failed: {result.ClipboardSyncError}")
                + (result.IsCancelled ? "; cancelled" + (partial is null ? "" : "." + partialNote) : "") + (failures.Length > 0 ? $". {failures[0].Error}" : "");
            if (failures.Length > 0)
                await NotifyOperationFailureAsync("Paste failed", $"{failures.Length} item(s) could not be pasted. {failures[0].Error}");
        }
        catch (OperationCanceledException)
        {
            if (activity is not null) FinishOperation(activity, "Cancelled", "Nothing was pasted.");
            StatusMessage = "Paste cancelled";
        }
        catch (Exception ex)
        {
            if (activity is not null) FinishOperation(activity, "Failed", ex.Message);
            StatusMessage = $"Paste failed: {ex.Message}";
            await NotifyOperationFailureAsync("Paste failed", StatusMessage);
        }
        finally { await UpdateClipboardAsync(); }
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private Task UndoAsync() => ApplyHistoryAsync("Undo", "Operation undone", _undoRedoService.UndoPaths, _undoRedoService.UndoAsync);

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private Task RedoAsync() => ApplyHistoryAsync("Redo", "Operation redone", _undoRedoService.RedoPaths, _undoRedoService.RedoAsync);

    /// <summary>The panel shows the step only when it takes longer than a moment.</summary>
    private async Task ApplyHistoryAsync(string name, string done, IReadOnlyCollection<string>? paths, Func<Task> apply)
    {
        var finished = new TaskCompletionSource();
        var activity = new FileOperationActivityViewModel { Title = name, Status = "Running", IsActive = true, IsIndeterminate = true };
        RunInBackground(ShowWhenSlowAsync, "Undo notice");
        try
        {
            await MutateAsync(new FileOperation(paths ?? []), [CurrentPath], apply);
            StatusMessage = done;
        }
        catch (Exception ex)
        {
            StatusMessage = $"{name} failed: {ex.Message}";
            await NotifyOperationFailureAsync($"{name} failed", StatusMessage);
        }
        finally
        {
            finished.SetResult();
            activity.IsActive = false;
            if (OperationHistory.Remove(activity)) _queue.NotifyChanged();
        }

        async Task ShowWhenSlowAsync()
        {
            if (await Task.WhenAny(finished.Task, Task.Delay(HistoryNoticeDelay)) == finished.Task || finished.Task.IsCompleted) return;
            _queue.Show(activity);
            _queue.NotifyChanged();
        }
    }

    /// <summary>Move selected items to the operating system Trash.</summary>
    public async Task DeleteItemsAsync(IReadOnlyList<string> paths)
    {
        var targets = paths.Select(PathSafety.FullPath).Distinct(PathSafety.Comparer).ToArray();
        if (targets.Length == 0) throw new ArgumentException("Select items to delete.", nameof(paths));
        foreach (var target in targets) PathSafety.EnsureNotRoot(target);
        var operation = Begin(TitleFor("Moving", "to Trash", targets), targets, mayWait: true);
        var (activity, token) = (operation.Activity!, operation.CancellationToken);
        var processed = 0;
        var undo = new List<UndoableOperation>();
        try
        {
            await MutateAsync(operation, targets.Select(x => Path.GetDirectoryName(x)!).ToArray(), () => RecordAfterAsync(undo, async () =>
            {
                foreach (var target in targets)
                {
                    token.ThrowIfCancellationRequested();
                    var trashedPath = await _fileSystemService.MoveToTrashAsync(target);
                    if (!string.IsNullOrWhiteSpace(trashedPath))
                        undo.Add(new UndoableOperation
                        {
                            OperationType = "trash",
                            SourcePath = target,
                            DestinationPath = trashedPath,
                            Timestamp = DateTime.UtcNow
                        });
                    processed++;
                    UpdateOperation(activity, processed, targets.Length,
                        string.IsNullOrWhiteSpace(trashedPath)
                            ? "Moved to system Trash; undo is unavailable on this platform."
                            : $"Moved {Path.GetFileName(target)} to Trash.");
                }
            }));
            FinishOperation(activity, "Completed", $"{processed} item(s) moved to Trash.");
            StatusMessage = $"Moved {processed} item(s) to Trash";
        }
        catch (OperationCanceledException)
        {
            FinishOperation(activity, "Cancelled", $"{processed} item(s) were moved to Trash before cancellation.");
            StatusMessage = $"Cancelled after moving {processed} item(s) to Trash";
        }
        catch (Exception ex)
        {
            FinishOperation(activity, "Failed", $"{processed} item(s) moved before failure: {ex.Message}");
            throw;
        }
    }

    public async Task DeleteItemsPermanentlyAsync(IReadOnlyList<string> paths)
    {
        var targets = paths.Select(PathSafety.FullPath).Distinct(PathSafety.Comparer).ToArray();
        if (targets.Length == 0) throw new ArgumentException("Select items to delete.", nameof(paths));
        foreach (var target in targets) PathSafety.EnsureNotRoot(target);
        var operation = Begin(TitleFor("Deleting", "permanently", targets), targets, mayWait: true);
        var (activity, token) = (operation.Activity!, operation.CancellationToken);
        var processed = 0;
        try
        {
            await MutateAsync(operation, targets.Select(x => Path.GetDirectoryName(x)!).ToArray(), async () =>
            {
                foreach (var target in targets)
                {
                    token.ThrowIfCancellationRequested();
                    await _fileSystemService.DeleteAsync(target, permanently: true);
                    processed++;
                    UpdateOperation(activity, processed, targets.Length, $"Deleted {Path.GetFileName(target)}.");
                }
            });
            FinishOperation(activity, "Completed", $"{processed} item(s) permanently deleted.");
            StatusMessage = $"Permanently deleted {processed} item(s)";
        }
        catch (OperationCanceledException)
        {
            FinishOperation(activity, "Cancelled", $"{processed} item(s) were permanently deleted before cancellation.");
            StatusMessage = $"Cancelled after permanently deleting {processed} item(s)";
        }
        catch (Exception ex)
        {
            FinishOperation(activity, "Failed", $"{processed} item(s) deleted before failure: {ex.Message}");
            throw;
        }
    }

    public Task RenameItemAsync(string sourcePath, string newName, bool select = true)
    {
        var source = PathSafety.FullPath(sourcePath);
        PathSafety.EnsureNotRoot(source);
        PathSafety.ValidateName(newName);
        var parent = Path.GetDirectoryName(source)!;
        EnsureNotInTrash(parent);
        var target = Path.Combine(parent, newName);
        return MutateAsync(Quick(source, target), new[] { parent }, async () =>
        {
            await _fileSystemService.RenameAsync(source, newName);
            await _undoRedoService.RecordOperationAsync(new UndoableOperation
            {
                OperationType = "rename", SourcePath = source, DestinationPath = target, Timestamp = DateTime.UtcNow
            });
        }, () => select ? new[] { target } : null);
    }
    public Task CreateFolderInAsync(string parentPath, string name)
    {
        var parent = PathSafety.FullPath(parentPath);
        PathSafety.ValidateName(name);
        EnsureNotInTrash(parent);
        var target = Path.Combine(parent, name);
        return MutateAsync(Quick(target), new[] { parent }, async () =>
        {
            await _fileSystemService.CreateFolderAsync(parent, name);
            await _undoRedoService.RecordOperationAsync(new UndoableOperation
            {
                OperationType = "createfolder", DestinationPath = target, Timestamp = DateTime.UtcNow
            });
        }, () => new[] { target });
    }
    public Task CreateFileInAsync(string parentPath, string name)
    {
        var parent = PathSafety.FullPath(parentPath);
        PathSafety.ValidateName(name);
        EnsureNotInTrash(parent);
        var target = Path.Combine(parent, name);
        return MutateAsync(Quick(target), new[] { parent }, async () =>
        {
            await _fileSystemService.CreateFileAsync(target);
            await _undoRedoService.RecordOperationAsync(new UndoableOperation
            {
                OperationType = "createfile", DestinationPath = target, Timestamp = DateTime.UtcNow
            });
        }, () => new[] { target });
    }

    public Task RenameItemsAsync(IReadOnlyList<BatchRenameItem> plan)
    {
        var steps = new List<UndoableOperation>();
        return MutateAsync(Quick([.. plan.Select(item => item.Path), .. plan.Select(item => Path.Combine(Path.GetDirectoryName(item.Path)!, item.NewName))]), plan.Select(item => Path.GetDirectoryName(item.Path)!).Distinct(PathSafety.Comparer).ToArray(),
            () => RecordAfterAsync(steps, () => BatchRename.ApplyAsync(_fileSystemService, plan, steps)),
            () => plan.Select(item => Path.Combine(Path.GetDirectoryName(item.Path)!, item.NewName)).ToArray());
    }

    /// <summary>Copy each item next to itself, as one step even when search results come from several folders.</summary>
    public Task DuplicateAsync(IReadOnlyList<string> paths) => TransferAsync(paths, source => Path.GetDirectoryName(source)!, copy: true);

    /// <summary>Move or copy external/internal drop paths into a destination folder.</summary>
    public Task TransferPathsAsync(IReadOnlyList<string> sources, string destination, bool copy)
    {
        var folder = PathSafety.FullPath(destination);
        return TransferAsync(sources, _ => folder, copy);
    }

    private async Task TransferAsync(IReadOnlyList<string> sources, Func<string, string> destinationFor, bool copy)
    {
        var snapshot = sources.Select(PathSafety.FullPath).Distinct(PathSafety.Comparer).ToArray();
        if (snapshot.Length == 0) return;
        foreach (var source in snapshot) PathSafety.EnsureNotRoot(source);
        var destinations = snapshot.Select(destinationFor).Distinct(PathSafety.Comparer).ToArray();
        foreach (var folder in destinations) EnsureNotInTrash(folder);
        var place = destinations.Length == 1 ? Path.GetFileName(destinations[0]) : $"{destinations.Length} folders";
        var targets = snapshot.Select(source => Path.Combine(destinationFor(source), Path.GetFileName(source)));
        var operation = Begin(TitleFor(copy ? "Copying" : "Moving", $"to {place}", snapshot), [.. snapshot, .. targets], copy, true, [.. DrivePaths(snapshot), .. destinations]);
        var (activity, token) = (operation.Activity!, operation.CancellationToken);
        var processed = 0;
        var created = new List<string>();
        var failures = new List<string>();
        var skipped = 0;
        var undo = new List<UndoableOperation>();
        var conflicts = new PasteConflictSession((conflict, cancellation) => ResolveConflictAsync(activity, conflict, cancellation));
        string? partial = null;
        using var meter = new TransferMeter(snapshot, token);
        IProgress<int> report = new Progress<int>(index =>
        {
            if (activity is { IsActive: true, CanCancel: true } && meter.Current is { } bytes)
                UpdateOperation(activity, bytes, $"{(copy ? "Copying" : "Moving")} {Path.GetFileName(snapshot[index])}.");
        });
        try
        {
            var affected = snapshot.Select(Path.GetDirectoryName).OfType<string>()
                .Concat(destinations).Distinct(PathSafety.Comparer).ToArray();
            await MutateAsync(operation, affected, () => RecordAfterAsync(undo, async () =>
            {
                meter.Start(report.Report);
                for (var index = 0; index < snapshot.Length; index++)
                {
                    token.ThrowIfCancellationRequested();
                    var source = snapshot[index];
                    var dest = destinationFor(source);
                    var transferred = false;
                    meter.Begin(index);
                    try
                    {
                        var sourceParent = Path.GetDirectoryName(source)!;
                        if (!copy && PathSafety.Comparer.Equals(PathSafety.FullPath(sourceParent), dest))
                        {
                            processed++;
                            continue;
                        }
                        var result = await FileTransfer.ExecuteAsync(_fileSystemService, source, dest, copy, conflicts,
                            snapshot.Length - processed, token, meter);
                        processed++;
                        if (result.DestinationPath is null)
                        {
                            skipped++;
                            UpdateOperation(activity, processed, snapshot.Length, $"Skipped {Path.GetFileName(source)}.");
                            continue;
                        }
                        undo.AddRange(FileTransfer.UndoSteps(source, result, copy));
                        if (result.IsPartial)
                        {
                            partial = Path.GetFileName(result.DestinationPath);
                            throw new OperationCanceledException(token);
                        }
                        created.Add(result.DestinationPath);
                        transferred = true;
                        UpdateOperation(activity, processed, snapshot.Length,
                            $"{(copy ? "Copied" : "Moved")} {Path.GetFileName(source)}.");
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Serilog.Log.Warning(ex, "Unable to transfer {SourcePath} to {Destination}", source, dest);
                        processed++;
                        failures.Add($"{Path.GetFileName(source)}: {ex.Message}");
                    }
                    finally { meter.End(index, transferred); }
                }
            }));
            var status = failures.Count == 0 ? "Completed" : "Completed with errors";
            var details = $"{created.Count} succeeded; {skipped} skipped; {failures.Count} failed."
                + (failures.Count > 0 ? $" {failures[0]}" : string.Empty);
            FinishOperation(activity, status, details);
            StatusMessage = $"{(copy ? "Copied" : "Moved")} {created.Count} item(s) to {place}"
                + (skipped > 0 ? $"; skipped {skipped}" : string.Empty)
                + (failures.Count > 0 ? $"; {failures.Count} failed. {failures[0]}" : string.Empty);
        }
        catch (OperationCanceledException)
        {
            var partialNote = partial is null ? string.Empty : $" “{partial}” was copied in part.";
            FinishOperation(activity, "Cancelled", $"{created.Count} item(s) transferred before cancellation.{partialNote}");
            StatusMessage = $"Cancelled after transferring {created.Count} item(s)" + (partial is null ? string.Empty : $".{partialNote}");
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Transfer to {Destination} failed", place);
            FinishOperation(activity, "Failed", ex.Message);
            StatusMessage = $"Transfer failed: {ex.Message}";
        }
    }

    private void AnnounceOperation(IEnumerable<string> affected)
    {
        var args = new FileOperationCompletedEventArgs(affected);
        _queue.NotifyFoldersChanged(this, args);
        if (FileOperationCompleted is not { } handlers) return;
        foreach (EventHandler<FileOperationCompletedEventArgs> handler in handlers.GetInvocationList())
        {
            try { handler(this, args); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"File operation observer failed: {ex}"); }
        }
    }

    private async Task NotifyOperationFailureAsync(string title, string message)
    {
        if (OpenDialogs is not { } dialogs) return;
        try { await dialogs.ShowMessageAsync(title, message); }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Unable to show file operation error dialog");
            StatusMessage = $"{message} (Unable to show error dialog: {ex.Message})";
        }
    }
}
