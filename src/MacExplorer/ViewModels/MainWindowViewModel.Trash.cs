using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;

namespace MacExplorer.ViewModels;

public partial class MainWindowViewModel
{
    private bool CanEmptyTrash => _dialogs is not null && !_dialogBusy && !ActiveBrowser.IsBusy;

    public void OpenPrivacySettings() => RunExternal(_externalApps.OpenFullDiskAccessSettings);

    public void OpenTrashInFinder(SidebarItem? item)
    {
        if (item is { ItemType: SidebarItemType.Trash }) RunExternal(() => _externalApps.OpenInFinder(item.Path));
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task PutBackAsync()
    {
        var browser = ActiveBrowser;
        if (browser.CanPutBack) await browser.PutBackAsync(browser.SelectedItems.Select(item => item.Path).ToArray());
    }

    [RelayCommand(CanExecute = nameof(CanEmptyTrash), AllowConcurrentExecutions = true)]
    private async Task EmptyTrashAsync()
    {
        var browser = ActiveBrowser;
        System.Collections.Generic.IReadOnlyList<string> confirmed = [];
        await WithDialogAsync(browser, async () =>
        {
            var paths = await browser.ListTrashAsync();
            if (paths.Count == 0) browser.StatusMessage = "The Trash is already empty";
            else if (await _dialogs!.ConfirmEmptyTrashAsync(paths.Count)) confirmed = paths;
        });
        if (confirmed.Count > 0) await RunOperationAsync(browser, () => browser.EmptyTrashAsync(confirmed));
    }
}
