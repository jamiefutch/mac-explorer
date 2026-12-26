using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using MacExplorer.Dialogs;

namespace MacExplorer.ViewModels;

public partial class MainWindowViewModel
{
    private bool CanEmptyTrash => _dialogs is not null && !_dialogBusy && !ActiveBrowser.IsBusy;

    private async Task OpenTrashAsync(FileBrowserViewModel browser, string path)
    {
        try
        {
            // Navigation keeps the current folder and only reports a message, which is easy to miss.
            await browser.ListTrashAsync();
        }
        catch (UnauthorizedAccessException) when (_dialogs is not null)
        {
            await WithDialogAsync(browser, async () =>
            {
                switch (await _dialogs.ExplainTrashAccessAsync())
                {
                    case TrashAccessChoice.OpenSettings: RunExternal(_externalApps.OpenFullDiskAccessSettings); break;
                    case TrashAccessChoice.OpenInFinder: RunExternal(() => _externalApps.OpenInFinder(path)); break;
                }
            });
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        await browser.NavigateToAsync(path);
    }

    public void OpenTrashInFinder(SidebarItem? item)
    {
        if (item is { ItemType: SidebarItemType.Trash }) RunExternal(() => _externalApps.OpenInFinder(item.Path));
    }

    [RelayCommand]
    private async Task PutBackAsync()
    {
        var browser = ActiveBrowser;
        if (browser.CanPutBack) await browser.PutBackAsync(browser.SelectedItems.Select(item => item.Path).ToArray());
    }

    [RelayCommand(CanExecute = nameof(CanEmptyTrash))]
    private Task EmptyTrashAsync()
    {
        var browser = ActiveBrowser;
        return WithDialogAsync(browser, async () =>
        {
            var paths = await browser.ListTrashAsync();
            if (paths.Count == 0) browser.StatusMessage = "The Trash is already empty";
            else if (await _dialogs!.ConfirmEmptyTrashAsync(paths.Count)) await browser.EmptyTrashAsync(paths);
        });
    }
}
