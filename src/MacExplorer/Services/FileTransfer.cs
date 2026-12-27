using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MacExplorer.Services;

/// <summary>Where one item ended up. A null destination means it was skipped.</summary>
public sealed record FileTransferResult(string? DestinationPath, bool Replaced = false, string? ReplacedTrashPath = null)
{
    internal FolderProtection? OwnCopy { get; init; }
    /// <summary>The copy of a folder was cancelled; the files copied so far are complete and stay.</summary>
    public bool IsPartial { get; init; }
}

/// <summary>Copies or moves one item into a folder; shared by paste, drag-and-drop, and copy to the other pane.</summary>
public static class FileTransfer
{
    public static async Task<FileTransferResult> ExecuteAsync(IFileSystemService fileSystem, string source, string folder,
        bool copy, PasteConflictSession conflicts, int remaining, CancellationToken cancellationToken,
        IProgress<TransferProgress>? progress = null)
    {
        PathSafety.EnsureNotRoot(source);
        PathSafety.EnsureOutside(source, folder);
        var target = Path.Combine(folder, Path.GetFileName(source));
        if (Exists(target))
        {
            // Copying an item into its own folder means "duplicate", which is not a conflict.
            var inPlace = PathSafety.Comparer.Equals(PathSafety.Canonical(Path.GetDirectoryName(source)!), PathSafety.Canonical(folder));
            var action = inPlace ? PasteConflictAction.KeepBoth
                : await conflicts.ResolveAsync(new PasteConflict(source, target, remaining), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (action == PasteConflictAction.Skip) return new FileTransferResult(null);
            if (action == PasteConflictAction.Replace)
            {
                var trashed = await ReplaceAsync(fileSystem, source, target, copy, progress, cancellationToken);
                return new FileTransferResult(target, true, trashed) { OwnCopy = copy ? FolderProtection.Capture(target) : null };
            }
            target = UniquePath(folder, Path.GetFileName(source), Directory.Exists(source));
        }
        if (!copy)
        {
            await fileSystem.MoveAsync(source, target, progress, cancellationToken);
            return new FileTransferResult(target);
        }
        try { await fileSystem.CopyAsync(source, target, false, progress, cancellationToken); }
        catch (OperationCanceledException) when (HasCopiedItems(target))
        {
            return new FileTransferResult(target) { OwnCopy = FolderProtection.Capture(target), IsPartial = true };
        }
        return new FileTransferResult(target) { OwnCopy = FolderProtection.Capture(target) };
    }

    /// <summary>
    /// The new item is staged beside the existing one, which only goes to Trash once the
    /// staged item is complete. A failed copy therefore never costs the existing item.
    /// </summary>
    private static async Task<string?> ReplaceAsync(IFileSystemService fileSystem, string source, string target, bool copy,
        IProgress<TransferProgress>? progress, CancellationToken cancellationToken)
    {
        // Moving the existing folder to Trash would take the item we are transferring with it.
        PathSafety.EnsureOutside(target, source);
        var staged = Path.Combine(Path.GetDirectoryName(target)!, ".macexplorer-" + Guid.NewGuid().ToString("N"));
        if (copy)
        {
            try { await fileSystem.CopyAsync(source, staged, false, progress, cancellationToken); }
            catch
            {
                await TryAsync(() => Exists(staged) ? DeleteStagedCopyAsync(fileSystem, staged) : Task.CompletedTask);
                throw;
            }
        }
        // A failed move across volumes can leave the only complete copy here, so it is never deleted.
        else await fileSystem.MoveAsync(source, staged, progress, cancellationToken);

        string? trashed = null;
        try
        {
            trashed = await fileSystem.MoveToTrashAsync(target);
            await FolderProtection.RelocateAsync(staged, FolderProtection.Capture(staged), async () =>
            {
                await fileSystem.MoveAsync(staged, target);
                return target;
            });
            return trashed;
        }
        catch
        {
            if (trashed is not null && !Exists(target)) await TryAsync(() => fileSystem.MoveAsync(trashed, target));
            await TryAsync(() => copy ? DeleteStagedCopyAsync(fileSystem, staged) : fileSystem.MoveAsync(staged, source));
            throw;
        }
    }

    private static async Task DeleteStagedCopyAsync(IFileSystemService fileSystem, string staged)
    {
        await TryAsync(() => Task.Run(() => FolderProtection.MakeTreeRemovable(staged)));
        await fileSystem.DeleteAsync(staged, permanently: true);
    }

    private static async Task TryAsync(Func<Task> cleanup)
    {
        try { await cleanup(); }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Unable to clean up after a failed replace"); }
    }

    private static bool HasCopiedItems(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return false;
            if (Directory.EnumerateFileSystemEntries(folder).Any()) return true;
            Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Serilog.Log.Warning(ex, "Unable to check the cancelled copy {Folder}", folder);
        }
        return false;
    }

    private static bool Exists(string path) => Path.Exists(path) || File.Exists(path) || Directory.Exists(path);

    public static string UniquePath(string parent, string name, bool directory)
    {
        var candidate = Path.Combine(parent, name);
        var stem = directory ? name : Path.GetFileNameWithoutExtension(name);
        var extension = directory ? string.Empty : Path.GetExtension(name);
        for (var i = 1; Exists(candidate); i++)
            candidate = Path.Combine(parent, $"{stem} {i}{extension}");
        return candidate;
    }

    /// <summary>The undoable steps for one transferred item, in the order they happened.</summary>
    public static UndoableOperation[] UndoSteps(string source, FileTransferResult result, bool copy)
    {
        if (result.DestinationPath is null) return Array.Empty<UndoableOperation>();
        var now = DateTime.UtcNow;
        var transfer = new UndoableOperation
        {
            OperationType = copy ? "copy" : "move", SourcePath = source, DestinationPath = result.DestinationPath, Timestamp = now,
            OwnFolder = result.OwnCopy
        };
        return result.ReplacedTrashPath is null ? new[] { transfer } : new[]
        {
            new UndoableOperation
            {
                OperationType = "trash", SourcePath = result.DestinationPath, DestinationPath = result.ReplacedTrashPath, Timestamp = now
            },
            transfer
        };
    }
}
