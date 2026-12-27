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

/// <summary>Commands on the selection of the active pane.</summary>
public partial class MainWindowViewModel
{
    private bool CanOpen() => !_dialogBusy && !ActiveBrowser.IsBusy && ActiveBrowser.SelectedItems.Count == 1;
    private bool CanNewFolder() => _dialogs is not null && !_dialogBusy && ActiveBrowser.CanCreate;
    private bool CanRename() => CanDelete() && !ActiveBrowser.IsInTrash;
    private bool CanDelete() => _dialogs is not null && !_dialogBusy && ActiveBrowser.CanOperateOnSelection;
    private bool CanProperties() => _dialogs is not null && !_dialogBusy && !ActiveBrowser.IsBusy && ActiveBrowser.SelectedItems.Count > 0;
    private void UpdateCommands()
    {
        OpenCommand.NotifyCanExecuteChanged();
        NewFolderCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        PermanentlyDeleteCommand.NotifyCanExecuteChanged();
        PropertiesCommand.NotifyCanExecuteChanged();
        CopyToOtherPaneCommand.NotifyCanExecuteChanged();
        MoveToOtherPaneCommand.NotifyCanExecuteChanged();
        NewFileCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        OpenInNewTabCommand.NotifyCanExecuteChanged();
        RevealCommand.NotifyCanExecuteChanged();
        OpenTerminalCommand.NotifyCanExecuteChanged();
        DiskUsageCommand.NotifyCanExecuteChanged();
        OpenWithCommand.NotifyCanExecuteChanged();
        EmptyTrashCommand.NotifyCanExecuteChanged();
    }

    public bool CanOpenWithOtherApp => _externalApps.CanOpenWith;
    private bool HasSingleSelection => !_dialogBusy && !ActiveBrowser.IsBusy && ActiveBrowser.SelectedItems.Count == 1;
    private bool CanDuplicate => !_dialogBusy && ActiveBrowser.CanOperateOnSelection && !ActiveBrowser.IsInTrash;
    private bool CanOpenInNewTab => HasSingleSelection && CanCreateTab() && ActiveBrowser.SelectedItems[0].OpensAsFolder;
    private bool CanOpenWith => HasSingleSelection && CanOpenWithOtherApp && _dialogs is not null && !ActiveBrowser.SelectedItems[0].OpensAsFolder;
    private bool CanOpenTerminal => !string.IsNullOrWhiteSpace(ActiveBrowser.CurrentPath);

    [RelayCommand(CanExecute = nameof(CanNewFolder))]
    private async Task NewFileAsync()
    {
        var browser = ActiveBrowser;
        var parent = browser.CurrentPath;
        await WithDialogAsync(browser, () => _dialogs!.EditNameAsync("New file", "New file.txt", "Create",
            name => browser.CreateFileInAsync(parent, name)));
    }

    [RelayCommand(CanExecute = nameof(CanDuplicate), AllowConcurrentExecutions = true)]
    private Task DuplicateAsync() => ActiveBrowser.DuplicateAsync(ActiveBrowser.SelectedItems.Select(item => item.Path).ToArray());

    [RelayCommand(CanExecute = nameof(CanOpenInNewTab))]
    private Task OpenInNewTabAsync() => OpenTabAsync(ActiveBrowser.SelectedItems[0].Path);

    [RelayCommand(CanExecute = nameof(HasSingleSelection))]
    private void Reveal() => RunExternal(() => _externalApps.Reveal(ActiveBrowser.SelectedItems[0].Path));

    /// <summary>Opens at the selected folder, or at the current folder when no single folder is selected.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenTerminal))]
    private void OpenTerminal() => RunExternal(() => _externalApps.OpenTerminal(
        ActiveBrowser.SelectedFile is { OpensAsFolder: true } folder ? folder.Path : ActiveBrowser.CurrentPath));

    [RelayCommand(CanExecute = nameof(CanOpenWith))]
    private async Task OpenWithAsync()
    {
        var path = ActiveBrowser.SelectedItems[0].Path;
        string? application = null;
        if (OperatingSystem.IsMacOS() && (application = await _dialogs!.PickApplicationAsync()) is null) return;
        RunExternal(() => _externalApps.OpenWith(path, application));
    }

    private void RunExternal(Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Unable to start another application");
            ActiveBrowser.StatusMessage = $"Could not open another application: {ex.Message}";
        }
    }

    private FileBrowserViewModel OtherBrowser => IsLeftActive ? RightBrowser : LeftBrowser;
    public bool CanTransferToOtherPane => IsDualPaneVisible && !_dialogBusy && ActiveBrowser.CanOperateOnSelection
        && !OtherBrowser.IsInTrash && !string.IsNullOrWhiteSpace(OtherBrowser.CurrentPath)
        && !PathSafety.Comparer.Equals(OtherBrowser.CurrentPath, ActiveBrowser.CurrentPath);

    [RelayCommand(CanExecute = nameof(CanTransferToOtherPane), AllowConcurrentExecutions = true)]
    private Task CopyToOtherPaneAsync() => TransferToOtherPaneAsync(copy: true);

    [RelayCommand(CanExecute = nameof(CanTransferToOtherPane), AllowConcurrentExecutions = true)]
    private Task MoveToOtherPaneAsync() => TransferToOtherPaneAsync(copy: false);

    private Task TransferToOtherPaneAsync(bool copy) => ActiveBrowser.TransferPathsAsync(
        ActiveBrowser.SelectedItems.Select(item => item.Path).ToArray(), OtherBrowser.CurrentPath, copy);

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task OpenAsync()
    {
        var browser = ActiveBrowser;
        var item = browser.SelectedItems.SingleOrDefault();
        if (item is not null) await OpenItemAsync(browser, item);
    }

    public async Task OpenItemAsync(FileBrowserViewModel browser, FileSystemObject item)
    {
        if (browser != LeftBrowser && (browser != RightBrowser || !IsDualPaneVisible)) return;
        ActivateBrowser(browser);
        var path = item.Path;
        var opensAsFolder = item.OpensAsFolder;
        try
        {
            if (opensAsFolder) await browser.NavigateToAsync(path);
            else if (IsSupportedArchive(path) && _dialogs is not null)
                await WithDialogAsync(browser, () => _dialogs.ShowArchiveAsync(path, _archiveService));
            else await _shellOpen.OpenAsync(path);
        }
        catch (Exception ex) { browser.StatusMessage = $"Unable to open item: {ex.Message}"; }
    }

    public Task OpenArchiveAsync(FileBrowserViewModel browser)
    {
        var selected = browser.SelectedFile;
        return selected is null ? Task.CompletedTask : OpenItemAsync(browser, selected);
    }

    public Task ExtractArchiveAsync(FileBrowserViewModel browser) => _archives.ExtractAsync(browser);
    public Task CreateArchiveAsync(FileBrowserViewModel browser) => _archives.CreateAsync(browser);

    public static bool IsSupportedArchive(string path) => ArchiveFormats.IsSupported(path);

    [RelayCommand(CanExecute = nameof(CanNewFolder))]
    private async Task NewFolderAsync()
    {
        var browser = ActiveBrowser;
        var parent = browser.CurrentPath;
        await WithDialogAsync(browser, () => _dialogs!.EditNameAsync("New folder", "New folder", "Create",
            name => browser.CreateFolderInAsync(parent, name)));
    }

    [RelayCommand(CanExecute = nameof(CanRename))]
    private async Task RenameAsync()
    {
        var browser = ActiveBrowser;
        if (browser.SelectedItems.Count > 1)
        {
            var paths = browser.SelectionInDisplayOrder().Select(item => item.Path).ToArray();
            await WithDialogAsync(browser, () => _dialogs!.BatchRenameAsync(paths, browser.RenameItemsAsync));
            return;
        }
        var selected = browser.SelectedItems.SingleOrDefault();
        if (selected is null || browser.InlineRename?.Invoke(selected) == true) return;
        var path = selected.Path;
        var name = selected.Name;
        await WithDialogAsync(browser, () => _dialogs!.EditNameAsync("Rename", name, "Rename",
            newName => browser.RenameItemAsync(path, newName)));
    }

    [RelayCommand(CanExecute = nameof(CanRename), AllowConcurrentExecutions = true)]
    private async Task DeleteAsync()
    {
        var browser = ActiveBrowser;
        var paths = browser.SelectedItems.Select(item => item.Path).Distinct(StringComparer.Ordinal).ToArray();
        if (paths.Length == 0) return;
        await RunOperationAsync(browser, () => browser.DeleteItemsAsync(paths));
    }

    [RelayCommand(CanExecute = nameof(CanDelete), AllowConcurrentExecutions = true)]
    private async Task PermanentlyDeleteAsync()
    {
        var browser = ActiveBrowser;
        var paths = browser.SelectedItems.Select(item => item.Path).Distinct(PathSafety.Comparer).ToArray();
        if (paths.Length == 0) return;
        var isConfirmed = false;
        await WithDialogAsync(browser, async () => isConfirmed = await _dialogs!.ConfirmPermanentDeleteAsync(paths));
        if (isConfirmed) await RunOperationAsync(browser, () => browser.DeleteItemsPermanentlyAsync(paths));
    }

    [RelayCommand(CanExecute = nameof(CanProperties))]
    private async Task PropertiesAsync()
    {
        var browser = ActiveBrowser;
        var paths = browser.SelectedItems.Select(item => item.Path).ToArray();
        if (paths.Length > 0) await WithDialogAsync(browser, () => _dialogs!.ShowPropertiesAsync(paths));
    }
}
