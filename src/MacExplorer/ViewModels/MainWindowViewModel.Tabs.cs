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

/// <summary>The tabs of the window: opening, closing, moving to another window and restoring them.</summary>
public partial class MainWindowViewModel
{
    public async Task InitializeAsync()
    {
        if (_initialized) return;
        _initialized = true;
        try
        {
            if (string.IsNullOrWhiteSpace(LeftBrowser.CurrentPath))
            {
                _restoringSession = true;
                try { await RestoreTabsAsync(); }
                finally { _restoringSession = false; }
            }
            if (string.IsNullOrWhiteSpace(LeftBrowser.CurrentPath))
                await LeftBrowser.NavigateToAsync(_initialPathOverride ?? _locations.InitialLeftPath);
            if (IsDualPaneVisible) await InitializeRightAsync();
        }
        catch (Exception ex) { LeftBrowser.StatusMessage = ex.Message; _initialized = false; }
        SynchronizeChrome();
        _ready.TrySetResult();
    }

    private async Task RestoreTabsAsync()
    {
        if (!_canRestoreSession || !_locations.RestoreSession || _initialPathOverride is not null) return;
        // A disconnected network folder can take minutes to answer; launching must not wait for it.
        static async Task<bool> ExistsAsync(string path)
        {
            try { return await Task.Run(() => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path)).WaitAsync(FolderCheckTimeout); }
            catch (TimeoutException) { return false; }
        }
        var saved = _locations.SessionTabs.ToArray();
        ExplorerTabViewModel? active = null;
        var first = true;
        // Checked together, so several unreachable folders cost one timeout rather than one each.
        var exists = await Task.WhenAll(saved.SelectMany(tab => new[] { tab.LeftPath, tab.RightPath }).Select(ExistsAsync));
        for (var index = 0; index < saved.Length; index++)
        {
            var (hasLeft, hasRight) = (exists[index * 2], exists[index * 2 + 1]);
            // Losing one side of a dual-pane tab should not lose the other.
            if (!hasLeft && !(hasRight && IsDualPaneVisible)) continue;
            var tab = first ? ActiveTab : AddTab();
            if (tab is null) break;
            await tab.LeftBrowser.NavigateToAsync(hasLeft ? saved[index].LeftPath : _locations.InitialLeftPath);
            if (hasRight) await tab.RightBrowser.NavigateToAsync(saved[index].RightPath);
            if (string.IsNullOrWhiteSpace(tab.LeftBrowser.CurrentPath))
            {
                if (!first) RemoveTab(tab);
                continue;
            }
            first = false;
            if (index == _locations.SessionActiveTab) active = tab;
        }
        ActivateTab(active);
    }

    /// <summary>Remember this window's tabs. When several windows close, the last one is restored.</summary>
    public void SaveSession()
    {
        // Closing during a restore would replace the saved tabs with the few opened so far.
        if (_restoringSession) return;
        var tabs = Tabs.Where(tab => !string.IsNullOrWhiteSpace(tab.LeftBrowser.CurrentPath)).ToList();
        if (tabs.Count == 0) return;
        _locations.SessionTabs = tabs.Select(tab => new SessionTab
        {
            LeftPath = tab.LeftBrowser.CurrentPath, RightPath = tab.RightBrowser.CurrentPath
        }).ToList();
        _locations.SessionActiveTab = Math.Max(0, tabs.IndexOf(ActiveTab));
        PersistUiSettings();
        _settingsService?.Flush();
    }

    private async Task InitializeRightAsync()
    {
        if (string.IsNullOrWhiteSpace(RightBrowser.CurrentPath))
            await RightBrowser.NavigateToAsync(_initialRightPathOverride ?? _locations.InitialRightPath);
    }

    public void SetInitialPath(string path)
    {
        if (_initialized) throw new InvalidOperationException("The initial path cannot be changed after initialization.");
        _initialPathOverride = PathSafety.FullPath(path);
    }

    public void SetInitialPaths(string leftPath, string? rightPath = null, bool? dualPane = null)
    {
        if (_initialized) throw new InvalidOperationException("Initial paths cannot be changed after initialization.");
        if (!string.IsNullOrWhiteSpace(leftPath))
            _initialPathOverride = PathSafety.FullPath(leftPath);
        if (!string.IsNullOrWhiteSpace(rightPath))
            _initialRightPathOverride = PathSafety.FullPath(rightPath);
        if (dualPane is { } visible)
        {
            _suppressUiPersist = true;
            try { IsDualPaneVisible = visible; }
            finally { _suppressUiPersist = false; }
        }
    }

    public void ActivateTab(ExplorerTabViewModel? tab)
    {
        if (tab is null || !Tabs.Contains(tab) || ReferenceEquals(tab, _activeTab)) return;
        _activeTab.IsActive = false;
        _activeTab = tab;
        _activeTab.IsActive = true;
        OnPropertyChanged(nameof(ActiveTab));
        OnPropertyChanged(nameof(LeftBrowser));
        OnPropertyChanged(nameof(RightBrowser));
        OnPropertyChanged(nameof(ActiveBrowser));
        OnPropertyChanged(nameof(IsLeftActive));
        OnPropertyChanged(nameof(IsRightActive));
        OnPropertyChanged(nameof(SelectedFiles));
        SynchronizeChrome();
    }

    [RelayCommand]
    private void SelectTab(ExplorerTabViewModel? tab) => ActivateTab(tab);

    [RelayCommand(CanExecute = nameof(CanCreateTab))]
    private Task NewTabAsync() => OpenTabAsync(null);

    private async Task<ExplorerTabViewModel?> OpenTabAsync(string? folder)
    {
        if (_browserFactory is null) return null;
        var sourceTab = ActiveTab;
        var leftPath = folder ?? (string.IsNullOrWhiteSpace(ActiveBrowser.CurrentPath)
            ? _locations.HomePath : ActiveBrowser.CurrentPath);
        var rightPath = string.IsNullOrWhiteSpace(sourceTab.RightBrowser.CurrentPath)
            ? leftPath : sourceTab.RightBrowser.CurrentPath;
        var tab = AddTab()!;
        var (left, right) = (tab.LeftBrowser, tab.RightBrowser);
        try
        {
            await left.NavigateToAsync(leftPath);
            await right.NavigateToAsync(rightPath);
            if (string.IsNullOrWhiteSpace(left.CurrentPath))
            {
                RemoveTab(tab);
                ActiveBrowser.StatusMessage = left.StatusMessage;
                return null;
            }
            ActivateTab(tab);
            return tab;
        }
        catch (Exception ex)
        {
            RemoveTab(tab);
            ActiveBrowser.StatusMessage = $"Could not open new tab: {ex.Message}";
            return null;
        }
    }

    private void RemoveTab(ExplorerTabViewModel tab)
    {
        Tabs.Remove(tab);
        DetachBrowser(tab.LeftBrowser);
        DetachBrowser(tab.RightBrowser);
    }

    /// <summary>Adds an empty tab with this window's settings, without activating it.</summary>
    private ExplorerTabViewModel? AddTab()
    {
        if (_browserFactory is null) return null;
        var left = _browserFactory();
        var right = _browserFactory();
        left.ShowDotFiles = _locations.ShowDotFiles;
        right.ShowDotFiles = _locations.ShowDotFiles;
        left.ShowStatusMessages = _locations.ShowStatusMessages;
        right.ShowStatusMessages = _locations.ShowStatusMessages;
        left.LiveRefreshEnabled = _locations.LiveRefreshEnabled;
        right.LiveRefreshEnabled = _locations.LiveRefreshEnabled;
        if (_dialogs is not null)
        {
            left.ConfigureDialogs(_dialogs);
            right.ConfigureDialogs(_dialogs);
        }

        var tab = new ExplorerTabViewModel(left, right);
        Tabs.Add(tab);
        AttachBrowser(left);
        AttachBrowser(right);
        return tab;
    }

    private bool CanCreateTab() => _browserFactory is not null;

    [RelayCommand(CanExecute = nameof(CanCloseTab))]
    private Task CloseTabAsync(ExplorerTabViewModel? tab)
    {
        if (CanCloseTab(tab)) CloseTab(tab!);
        return Task.CompletedTask;
    }

    private void CloseTab(ExplorerTabViewModel tab)
    {
        if (!Tabs.Contains(tab)) return;
        if (Tabs.Count == 1)
        {
            CloseWindowRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        var index = Tabs.IndexOf(tab);
        var wasActive = ReferenceEquals(tab, ActiveTab);
        Tabs.Remove(tab);
        DetachBrowser(tab.LeftBrowser);
        DetachBrowser(tab.RightBrowser);
        if (wasActive) ActivateTab(Tabs[Math.Min(index, Tabs.Count - 1)]);
    }

    private bool CanCloseTab(ExplorerTabViewModel? tab) =>
        tab is not null && !tab.LeftBrowser.IsBusy && !tab.RightBrowser.IsBusy;

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        CloseTabCommand.NotifyCanExecuteChanged();
        NewTabCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanMoveActiveTabToNewWindow));
        OnPropertyChanged(nameof(HasBusyTab));
    }

    public IReadOnlyList<ExplorerTabViewModel> DetachAllTabs()
    {
        var detached = Tabs.ToList();
        foreach (var tab in detached)
        {
            DetachBrowser(tab.LeftBrowser, dispose: false);
            DetachBrowser(tab.RightBrowser, dispose: false);
        }
        Tabs.Clear();
        return detached;
    }

    public void AdoptTabs(IEnumerable<ExplorerTabViewModel> incomingTabs)
    {
        foreach (var tab in incomingTabs)
        {
            tab.IsActive = false;
            if (_dialogs is not null)
            {
                tab.LeftBrowser.ConfigureDialogs(_dialogs);
                tab.RightBrowser.ConfigureDialogs(_dialogs);
            }
            Tabs.Add(tab);
            AttachBrowser(tab.LeftBrowser);
            AttachBrowser(tab.RightBrowser);
        }
        OnPropertyChanged(nameof(CanMoveActiveTabToNewWindow));
        OnPropertyChanged(nameof(HasBusyTab));
    }

    public bool CloseActiveTab()
    {
        if (Tabs.Count <= 1) return false;
        var closingTab = ActiveTab;
        if (closingTab.LeftBrowser.IsBusy || closingTab.RightBrowser.IsBusy) return false;
        CloseTab(closingTab);
        return !Tabs.Contains(closingTab);
    }

    public void ActivateAdjacentTab(int offset)
    {
        if (Tabs.Count < 2) return;
        var index = Tabs.IndexOf(ActiveTab);
        var target = (index + offset + Tabs.Count) % Tabs.Count;
        ActivateTab(Tabs[target]);
    }

    public MainWindowViewModel CreateNewWindowViewModel()
    {
        if (_browserFactory is null)
            throw new InvalidOperationException("Creating a new window is unavailable without a folder-browser factory.");

        var left = _browserFactory();
        var right = _browserFactory();
        left.ShowDotFiles = _locations.ShowDotFiles;
        right.ShowDotFiles = _locations.ShowDotFiles;
        left.ShowStatusMessages = _locations.ShowStatusMessages;
        right.ShowStatusMessages = _locations.ShowStatusMessages;
        left.LiveRefreshEnabled = _locations.LiveRefreshEnabled;
        right.LiveRefreshEnabled = _locations.LiveRefreshEnabled;
        var viewModel = new MainWindowViewModel(left, new SidebarViewModel(_locations, _sidebarViewModel.Volumes),
            new DualPaneService(_locations), left, right, _shellOpen, locations: _locations, browserFactory: _browserFactory,
            settingsService: _settingsService, archiveService: _archiveService, externalApps: _externalApps, driveEjector: _driveEjector);
        if (!string.IsNullOrWhiteSpace(ActiveBrowser.CurrentPath))
            viewModel.SetInitialPath(ActiveBrowser.CurrentPath);
        viewModel._canRestoreSession = false;
        return viewModel;
    }

    public MainWindowViewModel CreateViewModelForActiveTab()
    {
        if (_browserFactory is null)
            throw new InvalidOperationException("Creating a new window is unavailable without a folder-browser factory.");

        var left = _browserFactory();
        var right = _browserFactory();
        left.ShowDotFiles = ActiveTab.LeftBrowser.ShowDotFiles;
        right.ShowDotFiles = ActiveTab.RightBrowser.ShowDotFiles;
        left.ShowStatusMessages = ActiveTab.LeftBrowser.ShowStatusMessages;
        right.ShowStatusMessages = ActiveTab.RightBrowser.ShowStatusMessages;
        left.LiveRefreshEnabled = ActiveTab.LeftBrowser.LiveRefreshEnabled;
        right.LiveRefreshEnabled = ActiveTab.RightBrowser.LiveRefreshEnabled;
        var viewModel = new MainWindowViewModel(left, new SidebarViewModel(_locations, _sidebarViewModel.Volumes),
            new DualPaneService(_locations), left, right, _shellOpen, locations: _locations, browserFactory: _browserFactory,
            settingsService: _settingsService, archiveService: _archiveService, externalApps: _externalApps, driveEjector: _driveEjector);
        viewModel._canRestoreSession = false;
        viewModel.SetInitialPaths(ActiveTab.LeftBrowser.CurrentPath, ActiveTab.RightBrowser.CurrentPath, IsDualPaneVisible);
        return viewModel;
    }
}
