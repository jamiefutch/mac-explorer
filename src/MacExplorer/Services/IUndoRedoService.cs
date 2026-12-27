using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace MacExplorer.Services;

/// <summary>
/// Interface for undo/redo service
/// </summary>
public interface IUndoRedoService
{
    event EventHandler<FileOperationCompletedEventArgs>? OperationApplied;
    /// <summary>What the next undo changes; empty when unknown.</summary>
    System.Collections.Generic.IReadOnlyCollection<string> UndoPaths => [];
    System.Collections.Generic.IReadOnlyCollection<string> RedoPaths => [];

    bool CanUndo { get; }
    bool CanRedo { get; }

    /// <summary>
    /// Record an undoable operation
    /// </summary>
    Task RecordOperationAsync(UndoableOperation operation);

    /// <summary>
    /// Record several operations, in the order they happened, that undo and redo as one step
    /// </summary>
    Task RecordOperationsAsync(IReadOnlyCollection<UndoableOperation> operations);

    /// <summary>
    /// Check if undo is available
    /// </summary>
    Task<bool> CanUndoAsync();

    /// <summary>
    /// Check if redo is available
    /// </summary>
    Task<bool> CanRedoAsync();

    /// <summary>
    /// Undo the last operation
    /// </summary>
    Task UndoAsync();

    /// <summary>
    /// Redo the last undone operation
    /// </summary>
    Task RedoAsync();

    /// <summary>
    /// Clear undo/redo history
    /// </summary>
    Task ClearHistoryAsync();
}

public class UndoableOperation
{
    public string OperationType { get; set; } = string.Empty;
    public string SourcePath { get; set; } = string.Empty;
    public string DestinationPath { get; set; } = string.Empty;
    /// <summary>Where undo put a created item, so redo can bring back the same one.</summary>
    public string? TrashedPath { get; set; }
    internal FolderProtection? OwnFolder { get; set; }
    public DateTime Timestamp { get; set; }
    public Dictionary<string, object> Metadata { get; set; } = new Dictionary<string, object>();
}
