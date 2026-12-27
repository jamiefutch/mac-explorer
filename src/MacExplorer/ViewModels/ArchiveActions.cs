using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MacExplorer.Dialogs;
using MacExplorer.Input;
using MacExplorer.Models;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

/// <summary>Extracts and creates archives from the selection of a pane.</summary>
internal sealed class ArchiveActions(IArchiveService archives, Func<IExplorerDialogService?> getDialogs,
    Func<FileBrowserViewModel, Func<Task>, string[], Task> withDialog)
{
    public async Task ExtractAsync(FileBrowserViewModel browser)
    {
        var dialogs = getDialogs();
        var selected = browser.SelectedFile;
        if (selected is null || !ArchiveFormats.IsSupported(selected.Path) || dialogs is null) return;
        var destination = await dialogs.PromptArchiveDestinationAsync(ArchiveFormats.WithoutExtension(selected.Path));
        if (string.IsNullOrWhiteSpace(destination)) return;
        await withDialog(browser, () => dialogs.ShowOperationProgressAsync<bool>("Extracting archive", async (progress, cancellation) =>
        {
            try
            {
                var extraction = await archives.ExtractAsync(selected.Path, null, destination,
                    dialogs.ResolveArchiveConflictsAsync, progress, cancellation,
                    new ArchivePassword((wasWrong, token) => dialogs.PromptArchivePasswordAsync(selected.Path, wasWrong, token)));
                await browser.RefreshAsync(cancellation);
                browser.StatusMessage = extraction.Message;
                return true;
            }
            catch (OperationCanceledException)
            {
                browser.StatusMessage = "Extraction cancelled";
                return false;
            }
        }), [selected.Path, destination]);
    }

    public async Task CreateAsync(FileBrowserViewModel browser)
    {
        var dialogs = getDialogs();
        if (dialogs is null || browser.SelectedItems.Count == 0) return;
        var parent = browser.CurrentPath;
        var initialName = browser.SelectedItems.Count == 1
            ? browser.SelectedItems[0].Name
            : "Archive";
        var zipOnly = !archives.IsAvailable;
        var options = await dialogs.PromptArchiveCreationAsync(Path.Combine(parent, initialName + (zipOnly ? ".zip" : ".7z")), zipOnly);
        if (options is null) return;
        var sources = browser.SelectedItems.Select(item => item.Path).ToArray();
        await withDialog(browser, () => dialogs.ShowOperationProgressAsync<bool>("Creating archive", async (progress, cancellation) =>
        {
            try
            {
                await archives.CreateAsync(options.ArchivePath, sources, options.Format, progress, cancellation);
                await browser.RefreshAsync(cancellation);
                return true;
            }
            catch (OperationCanceledException)
            {
                browser.StatusMessage = "Creating the archive was cancelled";
                return false;
            }
        }), [.. sources, options.ArchivePath]);
    }
}
