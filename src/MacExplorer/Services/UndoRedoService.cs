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
    private readonly Stack<UndoableOperation> _undoStack = new();
    private readonly Stack<UndoableOperation> _redoStack = new();
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly object _stateGate = new();
    private const int MaxHistorySize = 100;

    public UndoRedoService(IFileSystemService fileSystemService) =>
        _fileSystemService = fileSystemService ?? throw new ArgumentNullException(nameof(fileSystemService));

    public event EventHandler<FileOperationCompletedEventArgs>? OperationApplied;
    public bool CanUndo { get { lock (_stateGate) return _undoStack.Count > 0; } }
    public bool CanRedo { get { lock (_stateGate) return _redoStack.Count > 0; } }

    public async Task RecordOperationAsync(UndoableOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        await _operationGate.WaitAsync();
        try
        {
            lock (_stateGate)
            {
                _undoStack.Push(operation);
                while (_undoStack.Count > MaxHistorySize) _undoStack.Pop();
                _redoStack.Clear();
            }
        }
        finally { _operationGate.Release(); }
        NotifyHistoryChanged();
    }

    public Task<bool> CanUndoAsync() => Task.FromResult(CanUndo);
    public Task<bool> CanRedoAsync() => Task.FromResult(CanRedo);

    public async Task UndoAsync()
    {
        await _operationGate.WaitAsync();
        UndoableOperation? operation;
        try
        {
            lock (_stateGate) operation = _undoStack.Count == 0 ? null : _undoStack.Peek();
            if (operation is null) return;
            await ExecuteUndoOperation(operation);
            lock (_stateGate)
            {
                _undoStack.Pop();
                _redoStack.Push(operation);
            }
        }
        finally { _operationGate.Release(); }
        if (operation is not null) NotifyApplied(operation);
    }

    public async Task RedoAsync()
    {
        await _operationGate.WaitAsync();
        UndoableOperation? operation;
        try
        {
            lock (_stateGate) operation = _redoStack.Count == 0 ? null : _redoStack.Peek();
            if (operation is null) return;
            await ExecuteRedoOperation(operation);
            lock (_stateGate)
            {
                _redoStack.Pop();
                _undoStack.Push(operation);
            }
        }
        finally { _operationGate.Release(); }
        if (operation is not null) NotifyApplied(operation);
    }

    public async Task ClearHistoryAsync()
    {
        await _operationGate.WaitAsync();
        try
        {
            lock (_stateGate)
            {
                _undoStack.Clear();
                _redoStack.Clear();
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
                if (Directory.Exists(operation.DestinationPath) || File.Exists(operation.DestinationPath))
                    await _fileSystemService.DeleteAsync(operation.DestinationPath, permanently: true);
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
            case "createfolder":
                if (Directory.Exists(operation.DestinationPath))
                    await _fileSystemService.DeleteAsync(operation.DestinationPath, permanently: true);
                break;
            default:
                throw new NotSupportedException($"Undo is not supported for operation '{operation.OperationType}'.");
        }
    }

    private async Task ExecuteRedoOperation(UndoableOperation operation)
    {
        switch (operation.OperationType.ToLowerInvariant())
        {
            case "copy":
                await _fileSystemService.CopyAsync(operation.SourcePath, operation.DestinationPath);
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
            default:
                throw new NotSupportedException($"Redo is not supported for operation '{operation.OperationType}'.");
        }
    }

    private void NotifyApplied(UndoableOperation operation)
    {
        var directories = new[] { operation.SourcePath, operation.DestinationPath }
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
