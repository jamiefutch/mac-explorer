using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Services;

namespace MacExplorer.Dialogs;

public enum StopOperationScope { Tab, Window, Application }
public sealed record ArchiveCreationOptions(string ArchivePath, ArchiveFormat Format);
public enum TrashAccessChoice { None, OpenSettings, OpenInFinder }
/// <summary>A window-scoped service. Implementations keep validation failures in the dialog.</summary>
public interface IExplorerDialogService
{
    Task EditNameAsync(string title, string initialName, string acceptLabel, Func<string, Task> apply);
    Task BatchRenameAsync(IReadOnlyList<string> paths, Func<IReadOnlyList<BatchRenameItem>, Task> apply);
    Task<string?> PickApplicationAsync();
    /// <summary>Choose from known folders by typing part of a path.</summary>
    Task<string?> PickFolderAsync(IReadOnlyList<string> folders, Action clearRecent);
    /// <summary>Returns a folder the user chose to open, if any.</summary>
    Task<string?> ShowDiskUsageAsync(string folder);
    Task<bool> ConfirmPermanentDeleteAsync(IReadOnlyList<string> paths);
    Task<bool> ConfirmEmptyTrashAsync(int count) => Task.FromResult(false);
    Task<TrashAccessChoice> ExplainTrashAccessAsync() => Task.FromResult(TrashAccessChoice.None);
    Task ConfirmStopOperationsAsync(StopOperationScope scope, bool copying, Action onStop);
    void CancelOperations() { }
    bool IsArchiveBusy => false;
    Task<bool> StopArchiveAsync() => Task.FromResult(false);
    /// <summary>Ask what to do with an item that already exists. Null keeps both.</summary>
    Task<PasteConflictDecision?> ResolveConflictAsync(PasteConflict conflict, CancellationToken cancellationToken);
    Task<PasteConflictAction> ResolveArchiveConflictsAsync(IReadOnlyList<string> existing, CancellationToken cancellationToken);
    Task ShowPropertiesAsync(IReadOnlyList<string> paths);
    Task ShowMessageAsync(string title, string message);
    Task<TResult> ShowOperationProgressAsync<TResult>(
        string title,
        Func<IProgress<PasteProgressEventArgs>, CancellationToken, Task<TResult>> workAsync)
        => workAsync(new Progress<PasteProgressEventArgs>(), CancellationToken.None);
    Task ShowArchiveAsync(string archivePath, IArchiveService archive);
    Task<string?> PromptArchiveDestinationAsync(string initialPath);
    Task<ArchiveCreationOptions?> PromptArchiveCreationAsync(string initialName);
}
