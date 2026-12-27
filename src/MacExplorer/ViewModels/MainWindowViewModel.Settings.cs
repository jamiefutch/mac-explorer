using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

public partial class MainWindowViewModel
{
    private Task _annotations = Task.CompletedTask;

    private void PersistUiSettings()
    {
        if (_suppressUiPersist) return;
        _settingsService?.SaveSoon(_locations);
    }

    private void PersistSetting(string name)
    {
        PersistUiSettings();
        _locations.NotifySettingChanged(this, name);
    }

    private void OnSaveFailed(Exception error)
    {
        Serilog.Log.Error(error, "Unable to save explorer settings");
        Dispatcher.UIThread.Post(() => ActiveBrowser.StatusMessage = $"Could not save explorer settings: {error.Message}");
    }

    private void OnSettingChanged(object sender, string name)
    {
        switch (name)
        {
            case nameof(ExplorerLocations.ShowDotFiles):
                foreach (var browser in AllBrowsers()) browser.ShowDotFiles = _locations.ShowDotFiles;
                break;
            case nameof(ExplorerLocations.LiveRefreshEnabled):
                foreach (var browser in AllBrowsers()) browser.LiveRefreshEnabled = _locations.LiveRefreshEnabled;
                break;
            case nameof(ExplorerLocations.ShowStatusMessages):
                ShowStatusMessages = _locations.ShowStatusMessages;
                return;
            case nameof(ExplorerLocations.ShowGitStatus) or nameof(ExplorerLocations.ShowFolderSizes):
                _annotations = Task.WhenAll(AllBrowsers().Select(browser => browser.AnnotateAsync()));
                break;
            case nameof(ExplorerLocations.IsDualPaneVisible):
                if (sender is SettingsViewModel) _ = ShowDualPaneAsync(_locations.IsDualPaneVisible);
                return;
            case nameof(ExplorerLocations.IsPreviewVisible):
                if (sender is SettingsViewModel) IsPreviewVisible = _locations.IsPreviewVisible;
                return;
            case nameof(ExplorerLocations.RestoreSession):
                break;
            default:
                _sidebarViewModel.Reload();
                SynchronizeSidebarSelection();
                return;
        }
        OnPropertyChanged(name);
    }

    private async Task ShowDualPaneAsync(bool visible)
    {
        try
        {
            IsDualPaneVisible = visible;
            if (visible) await InitializeRightAsync();
        }
        catch (Exception ex) { ActiveBrowser.StatusMessage = ex.Message; }
    }
}
