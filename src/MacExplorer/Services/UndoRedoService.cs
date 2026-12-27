using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MacExplorer.Services;

/// <summary>Executes recorded file operations and updates history only after success.</summary>
public class UndoRedoService : IUndoRedoService
{
    private readonly IFileSystemService _fileSystemService;
    // The newest group is last. A group is undone and redone as one step.
    private readonly List<UndoableOperation[]> _undoGroups = new();
    private readonly List<UndoableOperation[]> _redoGroups = new();
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly object _stateGate = new();
    private const int MaxHistorySize = 100;

    public UndoRedoService(IFileSystemService fileSystemService) =>
        _fileSystemService = fileSystemService ?? throw new ArgumentNullException(nameof(fileSystemService));

    public event EventHandler<FileOperationCompletedEventArgs>? OperationApplied;
    public bool CanUndo { get { lock (_stateGate) return _undoGroups.Count > 0; } }
    public bool CanRedo { get { lock (_stateGate) return _redoGroups.Count > 0; } }

    public IReadOnlyCollection<string> UndoPaths => PathsOf(_undoGroups);
    public IReadOnlyCollection<string> RedoPaths => PathsOf(_redoGroups);
    private IReadOnlyCollection<string> PathsOf(List<UndoableOperation[]> groups)
    {
        lock (_stateGate)
            return groups.Count == 0 ? [] : groups[^1].SelectMany(operation => new[] { operation.SourcePath, operation.DestinationPath, operation.TrashedPath })
                .Where(path => !string.IsNullOrWhiteSpace(path)).Select(path => path!).Distinct(PathSafety.Comparer).ToArray();
    }

    public Task RecordOperationAsync(UndoableOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return RecordOperationsAsync(new[] { operation });
    }

    public async Task RecordOperationsAsync(IReadOnlyCollection<UndoableOperation> operations)
    {
        ArgumentNullException.ThrowIfNull(operations);
        if (operations.Count == 0) return;
        await _operationGate.WaitAsync();
        try
        {
            lock (_stateGate)
            {
                _undoGroups.Add(operations.ToArray());
                if (_undoGroups.Count > MaxHistorySize) _undoGroups.RemoveRange(0, _undoGroups.Count - MaxHistorySize);
                _redoGroups.Clear();
            }
        }
        finally { _operationGate.Release(); }
        NotifyHistoryChanged();
    }

    public Task<bool> CanUndoAsync() => Task.FromResult(CanUndo);
    public Task<bool> CanRedoAsync() => Task.FromResult(CanRedo);

    public Task UndoAsync() => ApplyAsync(_undoGroups, _redoGroups, ExecuteUndoOperation, newestFirst: true);

    public Task RedoAsync() => ApplyAsync(_redoGroups, _undoGroups, ExecuteRedoOperation, newestFirst: false);

    /// <summary>
    /// Applies the latest group. If a step fails, the steps already applied move to the other
    /// history and the rest stay put, so both histories keep describing what is on disk.
    /// </summary>
    private async Task ApplyAsync(List<UndoableOperation[]> from, List<UndoableOperation[]> to,
        Func<UndoableOperation, Task> execute, bool newestFirst)
    {
        var applied = new List<UndoableOperation>();
        await _operationGate.WaitAsync();
        try
        {
            UndoableOperation[]? group;
            lock (_stateGate) group = from.Count == 0 ? null : from[^1];
            if (group is null) return;
            try
            {
                foreach (var operation in newestFirst ? group.Reverse() : group)
                {
                    await execute(operation);
                    applied.Add(operation);
                }
            }
            finally
            {
                lock (_stateGate)
                {
                    var done = group.Where(applied.Contains).ToArray();
                    var remaining = group.Except(done).ToArray();
                    if (done.Length > 0)
                    {
                        if (remaining.Length > 0) from[^1] = remaining; else from.RemoveAt(from.Count - 1);
                        to.Add(done);
                    }
                }
            }
        }
        finally
        {
            _operationGate.Release();
            if (applied.Count > 0) NotifyApplied(applied);
        }
    }

    public async Task ClearHistoryAsync()
    {
        await _operationGate.WaitAsync();
        try
        {
            lock (_stateGate)
            {
                _undoGroups.Clear();
                _redoGroups.Clear();
            }
        }
        finally { _operationGate.Release(); }
        NotifyHistoryChanged();
    }

    private async Task ExecuteUndoOperation(UndoableOperation operation)
    {
        switch (operation.OperationType.ToLowerInvariant())
        {
            case "copy":
            case "createfolder":
            case "createfile":
                // The item may hold work added since it was created, so it is only ever moved to Trash.
                if (Directory.Exists(operation.DestinationPath) || File.Exists(operation.DestinationPath))
                    operation.TrashedPath = await FolderProtection.RelocateAsync(operation.DestinationPath, operation.OwnFolder,
                        () => _fileSystemService.MoveToTrashAsync(operation.DestinationPath));
                break;
            case "move":
                await _fileSystemService.MoveAsync(operation.DestinationPath, operation.SourcePath);
                break;
            case "trash":
                await _fileSystemService.MoveAsync(operation.DestinationPath, operation.SourcePath);
                break;
            case "rename":
                await _fileSystemService.RenameAsync(operation.DestinationPath, Path.GetFileName(operation.SourcePath));
                break;
            default:
                throw new NotSupportedException($"Undo is not supported for operation '{operation.OperationType}'.");
        }
    }

    private async Task ExecuteRedoOperation(UndoableOperation operation)
    {
        if (operation.TrashedPath is { } trashed)
        {
            if (Directory.Exists(trashed) || File.Exists(trashed))
            {
                // Forget the Trash path only once this worked, so a failed redo can be tried again.
                await FolderProtection.RelocateAsync(trashed, operation.OwnFolder, async () =>
                {
                    await _fileSystemService.MoveAsync(trashed, operation.DestinationPath);
                    return operation.DestinationPath;
                });
                operation.TrashedPath = null;
                return;
            }
            operation.TrashedPath = null;
        }
        switch (operation.OperationType.ToLowerInvariant())
        {
            case "copy":
                await _fileSystemService.CopyAsync(operation.SourcePath, operation.DestinationPath);
                operation.OwnFolder = FolderProtection.Capture(operation.DestinationPath);
                break;
            case "move":
                await _fileSystemService.MoveAsync(operation.SourcePath, operation.DestinationPath);
                break;
            case "trash":
                operation.DestinationPath = await _fileSystemService.MoveToTrashAsync(operation.SourcePath)
                    ?? throw new NotSupportedException("The operating system did not return the Trash path required for redo.");
                break;
            case "rename":
                await _fileSystemService.RenameAsync(operation.SourcePath, Path.GetFileName(operation.DestinationPath));
                break;
            case "createfolder":
                await _fileSystemService.CreateFolderAsync(
                    Path.GetDirectoryName(operation.DestinationPath) ?? string.Empty,
                    Path.GetFileName(operation.DestinationPath));
                break;
            case "createfile":
                await _fileSystemService.CreateFileAsync(operation.DestinationPath);
                break;
            default:
                throw new NotSupportedException($"Redo is not supported for operation '{operation.OperationType}'.");
        }
    }

    private void NotifyApplied(IEnumerable<UndoableOperation> operations)
    {
        var directories = operations.SelectMany(operation => new[] { operation.SourcePath, operation.DestinationPath })
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => Path.GetDirectoryName(path)!)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(PathSafety.Comparer)
            .ToArray();
        Notify(OperationApplied, new FileOperationCompletedEventArgs(directories));
        NotifyHistoryChanged();
    }

    private void NotifyHistoryChanged() =>
        Notify(OperationApplied, new FileOperationCompletedEventArgs(Array.Empty<string>()));

    private void Notify(EventHandler<FileOperationCompletedEventArgs>? handlers, FileOperationCompletedEventArgs args)
    {
        if (handlers is null) return;
        foreach (EventHandler<FileOperationCompletedEventArgs> handler in handlers.GetInvocationList())
        {
            try { handler(this, args); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Undo history observer failed: {ex}"); }
        }
    }
}
