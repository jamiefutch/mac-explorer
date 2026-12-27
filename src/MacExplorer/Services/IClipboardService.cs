using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace MacExplorer.Services;

/// <summary>
/// Interface for clipboard operations (cut/copy/paste)
/// </summary>
public interface IClipboardService
{
    /// <summary>
    /// Cut files/folders to clipboard
    /// </summary>
    Task CutAsync(IEnumerable<string> paths);

    /// <summary>
    /// Copy files/folders to clipboard
    /// </summary>
    Task CopyAsync(IEnumerable<string> paths);

    /// <summary>
    /// Paste files/folders from clipboard
    /// </summary>
    Task<PasteResult> PasteAsync(string destinationPath, System.Threading.CancellationToken cancellationToken = default,
        IProgress<PasteProgressEventArgs>? progress = null,
        PasteConflictResolver? resolveConflict = null, PasteSnapshot? snapshot = null);

    event EventHandler? ClipboardChanged;

    /// <summary>
    /// Clear clipboard contents
    /// </summary>
    Task ClearAsync();

    /// <summary>
    /// Check if clipboard has data
    /// </summary>
    Task<bool> HasClipboardDataAsync();

    /// <summary>
    /// Get clipboard file paths
    /// </summary>
    Task<IEnumerable<string>> GetClipboardPathsAsync();

    /// <summary>
    /// Get clipboard operation type
    /// </summary>
    ClipboardOperation? GetClipboardOperation();

    /// <summary>
    /// Check if paste is possible at destination
    /// </summary>
    Task<bool> CanPasteAsync(string destinationPath);
}

public enum ClipboardOperation
{
    None,
    Copy,
    Cut
}
