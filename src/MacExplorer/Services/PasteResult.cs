using System;
using System.Collections.Generic;
using System.Linq;

namespace MacExplorer.Services;

public enum PasteItemStatus { Succeeded, Skipped, Failed, Cancelled }

public sealed class PasteProgressEventArgs : EventArgs
{
    public PasteProgressEventArgs(ClipboardOperation operation, string sourcePath, int completedCount, int totalCount)
    {
        Operation = operation;
        SourcePath = sourcePath;
        CompletedCount = completedCount;
        TotalCount = totalCount;
    }

    public ClipboardOperation Operation { get; }
    public string SourcePath { get; }
    public int CompletedCount { get; }
    public int TotalCount { get; }
    /// <summary>Set once a copy takes longer than a moment.</summary>
    public ByteProgress? Bytes { get; init; }
}

public sealed class PasteItemResult
{
    public string SourcePath { get; init; } = string.Empty;
    public string DestinationPath { get; init; } = string.Empty;
    public ClipboardOperation Operation { get; init; }
    public PasteItemStatus Status { get; init; }
    public string? Error { get; init; }
    /// <summary>Set when an existing item was replaced and its place in Trash is known.</summary>
    public string? ReplacedTrashPath { get; init; }
    internal FileTransferResult? Transfer { get; init; }
    public bool IsPartial => Status == PasteItemStatus.Cancelled && Transfer?.DestinationPath is not null;
}

/// <summary>What the clipboard held when Paste was chosen.</summary>
public sealed record PasteSnapshot(string[] Paths, ClipboardOperation Operation);

public sealed class PasteResult
{
    public IReadOnlyList<PasteItemResult> Items { get; }
    public bool IsCancelled { get; }
    public string? ClipboardSyncError { get; }
    public PasteResult(IEnumerable<PasteItemResult> items, bool isCancelled = false, string? clipboardSyncError = null)
    {
        Items = Array.AsReadOnly(items.ToArray());
        IsCancelled = isCancelled;
        ClipboardSyncError = clipboardSyncError;
    }
}
