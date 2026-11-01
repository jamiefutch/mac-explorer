using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Services;

namespace MacExplorer.Dialogs;

/// <summary>A window-scoped service. Implementations keep validation failures in the dialog.</summary>
public interface IExplorerDialogService
{
    Task EditNameAsync(string title, string initialName, string acceptLabel, Func<string, Task> apply);
    Task<bool> ConfirmPermanentDeleteAsync(IReadOnlyList<string> paths);
    Task ShowPropertiesAsync(string path);
    Task ShowMessageAsync(string title, string message);
    Task<TResult> ShowOperationProgressAsync<TResult>(
        string title,
        Func<IProgress<PasteProgressEventArgs>, CancellationToken, Task<TResult>> workAsync)
        => workAsync(new Progress<PasteProgressEventArgs>(), CancellationToken.None);
}
