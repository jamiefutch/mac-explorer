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

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly SidebarViewModel _sidebarViewModel;
    private readonly IDualPaneService _dualPaneService;
    private readonly IShellOpenService _shellOpen;
    private readonly IArchiveService _archiveService;
    private readonly IExternalAppService _externalApps;
    private readonly ExplorerLocations _locations;
    private readonly Func<FileBrowserViewModel>? _browserFactory;
    private readonly SettingsService? _settingsService;
    private readonly IDriveEjector? _driveEjector;
    private readonly HashSet<string> _ejecting = new(PathSafety.Comparer);
    private readonly Dictionary<FileBrowserViewModel, BrowserSubscriptions> _browserSubscriptions = new();
    private IExplorerDialogService? _dialogs;
    private bool _initialized;
    private bool _dialogBusy;
    private string[]? _dialogPaths;
    private Task _dialogWork = Task.CompletedTask;
    private readonly Dictionary<object, Task<bool>> _confirmations = new();
    private bool _questionOpen;
    private bool _stopping;
    private ExplorerTabViewModel _activeTab;
    private string? _initialPathOverride;
    private string? _initialRightPathOverride;
    private bool _suppressUiPersist;
    private bool _canRestoreSession = true;
    private bool _restoringSession;
    private static readonly TimeSpan FolderCheckTimeout = TimeSpan.FromSeconds(3);

    [ObservableProperty] private string _title = "Mac Explorer";
    [ObservableProperty] private int _viewModeIndex;
    [ObservableProperty] private string _addressText = string.Empty;
    [ObservableProperty] private bool _isAddressEditing;
    [ObservableProperty] private bool _isDualPaneVisible;
    [ObservableProperty] private SidebarItem? _selectedSidebarItem;
    [ObservableProperty] private bool _showStatusMessages = true;
    [ObservableProperty] private bool _isPreviewVisible;
    public PreviewViewModel Preview { get; } = new();
    public bool RestoreSession => _locations.RestoreSession;

    public SidebarViewModel SidebarViewModel => _sidebarViewModel;
    public ObservableCollection<ExplorerTabViewModel> Tabs { get; } = new();
    public ExplorerTabViewModel ActiveTab => _activeTab;
    public FileBrowserViewModel LeftBrowser => ActiveTab.LeftBrowser;
    public FileBrowserViewModel RightBrowser => ActiveTab.RightBrowser;
    public FileBrowserViewModel ActiveBrowser => ActiveTab.ActiveBrowser;
    public bool IsLeftActive => ActiveTab.IsLeftActive;
    public bool IsRightActive => ActiveTab.IsRightActive;
    public ColumnDefinitions FolderColumns => new(IsDualPaneVisible ? "*,5,*" : "*,0,0");
    public ObservableCollection<FileSystemObject> SelectedFiles => ActiveBrowser.SelectedItems;
    public ObservableCollection<BreadcrumbItem> Breadcrumbs { get; } = new();
    public IReadOnlyDictionary<string, string> ShortcutHints => ExplorerShortcuts.Hints;
    public string SelectionSummary => ActiveBrowser.SelectionSummary;
    public string FreeSpaceText => ActiveBrowser.FreeSpaceText;
    public bool IsEmpty => ActiveBrowser.Files.Count == 0;
    public bool CanCreateNewWindow => _browserFactory is not null;
    public bool CanMoveActiveTabToNewWindow =>
        Tabs.Count > 1 && CanCreateNewWindow && !ActiveTab.LeftBrowser.IsBusy && !ActiveTab.RightBrowser.IsBusy;
    public bool HasBusyTab => Tabs.Any(tab => tab.LeftBrowser.IsBusy || tab.RightBrowser.IsBusy);
    public bool HasRunningOperation => HasRunningArchive || Tabs.Any(tab => tab.HasRunningOperation);
    private bool HasRunningArchive => _dialogPaths is { Length: > 0 } || _dialogs?.IsArchiveBusy == true;
    public bool IsDetailsView => ViewModeIndex == 0;
    public bool IsListView => ViewModeIndex == 1;
    public bool IsIconView => ViewModeIndex == 2;
    public IReadOnlyList<string> VisibleColumns => ExplorerColumnCatalog.Normalize(_locations.VisibleColumns ?? ExplorerColumnCatalog.Defaults);
    public bool ShowDotFiles => ActiveBrowser.ShowDotFiles;
    public bool LiveRefreshEnabled => _locations.LiveRefreshEnabled;
    public event EventHandler? CloseWindowRequested;

    // Retain the existing constructor contract; no navigation or asynchronous work here.
    public MainWindowViewModel(FileBrowserViewModel fileBrowserViewModel, SidebarViewModel sidebarViewModel,
        IDualPaneService dualPaneService, FileBrowserViewModel leftBrowser, FileBrowserViewModel rightBrowser,
        IShellOpenService? shellOpen = null, IExplorerDialogService? dialogs = null, ExplorerLocations? locations = null,
        Func<FileBrowserViewModel>? browserFactory = null, SettingsService? settingsService = null,
        IArchiveService? archiveService = null, IExternalAppService? externalApps = null, IDriveEjector? driveEjector = null)
    {
        _sidebarViewModel = sidebarViewModel;
        _dualPaneService = dualPaneService;
        _shellOpen = shellOpen ?? new ShellOpenService();
        _archiveService = archiveService ?? new ArchiveService();
        _externalApps = externalApps ?? new ExternalAppService();
        _dialogs = dialogs;
        _locations = locations ?? ExplorerLocations.CreateDefault();
        _locations.VisibleColumns ??= new List<string>(ExplorerColumnCatalog.Defaults);
        _locations.VisibleColumnsChanged += OnVisibleColumnsChanged;
        _sidebarViewModel.DrivesChanged += OnDrivesChanged;
        _browserFactory = browserFactory;
        _settingsService = settingsService;
        _driveEjector = driveEjector;
        if (driveEjector is not null)
        {
            driveEjector.Ejecting += OnEjecting;
            driveEjector.Finished += OnEjectFinished;
        }
        _activeTab = new ExplorerTabViewModel(leftBrowser, rightBrowser) { IsActive = true };
        Tabs.Add(_activeTab);
        Tabs.CollectionChanged += OnTabsChanged;
        AttachBrowser(leftBrowser);
        AttachBrowser(rightBrowser);
        LeftBrowser.ShowDotFiles = _locations.ShowDotFiles;
        RightBrowser.ShowDotFiles = _locations.ShowDotFiles;
        LeftBrowser.ShowStatusMessages = _locations.ShowStatusMessages;
        RightBrowser.ShowStatusMessages = _locations.ShowStatusMessages;
        LeftBrowser.LiveRefreshEnabled = _locations.LiveRefreshEnabled;
        RightBrowser.LiveRefreshEnabled = _locations.LiveRefreshEnabled;
        ViewModeIndex = Math.Clamp(_locations.ViewModeIndex, 0, 2);
        ApplySort(leftBrowser);
        ApplySort(rightBrowser);
        _isPreviewVisible = _locations.IsPreviewVisible;
        IsDualPaneVisible = _locations.IsDualPaneVisible;
        _showStatusMessages = _locations.ShowStatusMessages;
        SynchronizeChrome();
    }

    public void ConfigureDialogs(IExplorerDialogService dialogs)
    {
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        LeftBrowser.ConfigureDialogs(dialogs);
        RightBrowser.ConfigureDialogs(dialogs);
        UpdateCommands();
    }

    public void Dispose()
    {
        _locations.VisibleColumnsChanged -= OnVisibleColumnsChanged;
        _sidebarViewModel.DrivesChanged -= OnDrivesChanged;
        if (_driveEjector is not null)
        {
            _driveEjector.Ejecting -= OnEjecting;
            _driveEjector.Finished -= OnEjectFinished;
        }
        _sidebarViewModel.Dispose();
        Preview.Dispose();
        Tabs.CollectionChanged -= OnTabsChanged;
        foreach (var tab in Tabs)
        {
            DetachBrowser(tab.LeftBrowser);
            DetachBrowser(tab.RightBrowser);
        }
    }

    public void ToggleColumn(string columnId)
    {
        if (!ExplorerColumnCatalog.All.Any(column => column.Id == columnId) || columnId == ExplorerColumnCatalog.Name) return;
        var columns = VisibleColumns.ToList();
        if (!columns.Remove(columnId)) columns.Add(columnId);
        _locations.SetVisibleColumns(columns);
        PersistUiSettings();
    }

    public void ResetColumns()
    {
        _locations.SetVisibleColumns(ExplorerColumnCatalog.Defaults);
        PersistUiSettings();
    }

    private void OnVisibleColumnsChanged(object? sender, EventArgs e) => OnPropertyChanged(nameof(VisibleColumns));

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
    }

    public void ToggleRestoreSession()
    {
        _locations.RestoreSession = !_locations.RestoreSession;
        PersistUiSettings();
        OnPropertyChanged(nameof(RestoreSession));
    }

    private void ApplySort(FileBrowserViewModel browser) =>
        (browser.SortColumn, browser.SortDescending) = (_locations.SortColumn, _locations.SortDescending);

    [RelayCommand]
    private void TogglePreview() => IsPreviewVisible = !IsPreviewVisible;
    partial void OnIsPreviewVisibleChanged(bool value)
    {
        UpdatePreview();
        PersistUiSettings();
    }
    private void UpdatePreview() => _ = Preview.Show(IsPreviewVisible ? ActiveBrowser.SelectedFile : null);

    [RelayCommand]
    private async Task QuickJumpAsync()
    {
        var browser = ActiveBrowser;
        var folders = _locations.RecentFolders.Concat(_sidebarViewModel.Items.Select(item => item.Path))
            .Where(path => !string.IsNullOrWhiteSpace(path) && !PathSafety.Comparer.Equals(path, browser.CurrentPath))
            .Distinct(PathSafety.Comparer).ToArray();
        await WithDialogAsync(browser, async () =>
        {
            var folder = await _dialogs!.PickFolderAsync(folders, () =>
            {
                _locations.RecentFolders.Clear();
                PersistUiSettings();
            });
            if (folder is not null) await browser.NavigateToAsync(folder);
        });
    }

    public void ActivateBrowser(FileBrowserViewModel browser)
    {
        if (browser != LeftBrowser && (browser != RightBrowser || !IsDualPaneVisible)) return;
        if (!ActiveTab.ActivateBrowser(browser)) return;
        OnPropertyChanged(nameof(ActiveBrowser));
        OnPropertyChanged(nameof(IsLeftActive));
        OnPropertyChanged(nameof(IsRightActive));
        OnPropertyChanged(nameof(SelectedFiles));
        SynchronizeChrome();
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

    private async Task OpenTabAsync(string? folder)
    {
        if (_browserFactory is null) return;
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
                return;
            }
            ActivateTab(tab);
        }
        catch (Exception ex)
        {
            RemoveTab(tab);
            ActiveBrowser.StatusMessage = $"Could not open new tab: {ex.Message}";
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
        ApplySort(left);
        ApplySort(right);
        return tab;
    }

    private bool CanCreateTab() => _browserFactory is not null;

    [RelayCommand(CanExecute = nameof(CanCloseTab), AllowConcurrentExecutions = true)]
    private async Task CloseTabAsync(ExplorerTabViewModel? tab)
    {
        if (!CanCloseTab(tab)) return;
        while (Tabs.Count > 1 && tab!.HasRunningOperation)
            if (!await ConfirmStopAsync(tab, StopOperationScope.Tab, IsCopying([tab]), tab.StopOperationsAsync)) return;
        CloseTab(tab!);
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
        tab is not null && (tab.HasRunningOperation || (!tab.LeftBrowser.IsBusy && !tab.RightBrowser.IsBusy));

    public Task<bool>? PendingStop => _confirmations.Values.FirstOrDefault();

    public bool IsOnlyCopying => IsCopying(Tabs);

    public Task<bool> ConfirmStopAsync(StopOperationScope scope, bool? copying = null, Func<Task<bool>>? stop = null) =>
        ConfirmStopAsync(this, scope, copying ?? IsOnlyCopying, stop ?? StopOperationsAsync);

    private async Task<bool> ConfirmStopAsync(object target, StopOperationScope scope, bool copying, Func<Task<bool>> stop)
    {
        if (_dialogs is null || _questionOpen || _confirmations.ContainsKey(target) || _confirmations.ContainsKey(this)) return false;
        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _confirmations.Add(target, pending.Task);
        var stopped = false;
        try
        {
            Task<bool>? stopping = null;
            _questionOpen = true;
            try { await _dialogs.ConfirmStopOperationsAsync(scope, copying, () => stopping = stop()); }
            finally { _questionOpen = false; }
            return stopped = stopping is not null && await stopping;
        }
        finally
        {
            _confirmations.Remove(target);
            pending.SetResult(stopped);
        }
    }

    public void NotifyRunningOperation() => OnPropertyChanged(nameof(HasRunningOperation));

    public async Task<bool> StopOperationsAsync()
    {
        var archive = _dialogPaths is { Length: > 0 } ? _dialogWork : Task.CompletedTask;
        _stopping = true;
        try
        {
            _dialogs?.CancelOperations();
            var tabs = Task.WhenAll(Tabs.Select(tab => tab.StopOperationsAsync()).ToArray());
            var archiveFailed = _dialogs is not null && await _dialogs.StopArchiveAsync();
            var succeeded = (await tabs).All(result => result) && !archiveFailed;
            await archive.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            return succeeded && !archive.IsFaulted;
        }
        finally { _stopping = false; }
    }

    private bool IsCopying(IEnumerable<ExplorerTabViewModel> tabs) => !HasRunningArchive
        && tabs.SelectMany(tab => new[] { tab.LeftBrowser, tab.RightBrowser })
            .Where(browser => browser.HasRunningOperation).All(browser => browser.IsCopying);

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

    private void AttachBrowser(FileBrowserViewModel browser)
    {
        if (_browserSubscriptions.ContainsKey(browser)) return;
        foreach (var path in _ejecting) browser.ReleaseVolume(path);
        PropertyChangedEventHandler propertyChanged = (_, args) =>
        {
            if (args.PropertyName == nameof(FileBrowserViewModel.IsBusy))
                OnPropertyChanged(nameof(HasBusyTab));
            if (args.PropertyName == nameof(FileBrowserViewModel.HasRunningOperation)) NotifyRunningOperation();
            if (args.PropertyName is nameof(FileBrowserViewModel.IsBusy) or nameof(FileBrowserViewModel.HasRunningOperation))
                CloseTabCommand.NotifyCanExecuteChanged();
            if (browser == OtherBrowser && args.PropertyName is nameof(FileBrowserViewModel.IsBusy) or nameof(FileBrowserViewModel.CurrentPath))
                UpdateCommands();
            if (args.PropertyName == nameof(FileBrowserViewModel.CurrentPath)) _locations.AddRecentFolder(browser.CurrentPath);
            if (args.PropertyName is nameof(FileBrowserViewModel.SortColumn) or nameof(FileBrowserViewModel.SortDescending)
                && browser.SortColumn != ExplorerColumnCatalog.Location
                && (_locations.SortColumn, _locations.SortDescending) != (browser.SortColumn, browser.SortDescending))
            {
                (_locations.SortColumn, _locations.SortDescending) = (browser.SortColumn, browser.SortDescending);
                PersistUiSettings();
            }
            if (browser != ActiveBrowser) return;
            if (args.PropertyName == nameof(FileBrowserViewModel.SelectedFile)) UpdatePreview();
            if (args.PropertyName == nameof(FileBrowserViewModel.CurrentPath)) SynchronizeChrome();
            if (args.PropertyName == nameof(FileBrowserViewModel.SelectedItems)) OnPropertyChanged(nameof(SelectedFiles));
            if (args.PropertyName == nameof(FileBrowserViewModel.FreeSpaceText)) { OnPropertyChanged(nameof(FreeSpaceText)); return; }
            OnPropertyChanged(nameof(SelectionSummary));
            if (args.PropertyName == nameof(FileBrowserViewModel.SelectionSummary)) return;
            OnPropertyChanged(nameof(IsEmpty));
            UpdateCommands();
        };
        NotifyCollectionChangedEventHandler filesChanged = (_, _) =>
        {
            if (browser != ActiveBrowser) return;
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(SelectionSummary));
        };
        NotifyCollectionChangedEventHandler selectionChanged = (_, _) =>
        {
            if (browser != ActiveBrowser || browser.IsChangingSelection) return;
            OnPropertyChanged(nameof(SelectionSummary));
            UpdateCommands();
        };
        EventHandler<FileOperationCompletedEventArgs> operationCompleted = async (_, args) =>
        {
            try
            {
                foreach (var peer in Tabs.SelectMany(tab => new[] { tab.LeftBrowser, tab.RightBrowser })
                             .Where(peer => peer != browser).ToArray())
                    await peer.RefreshIfAffectedAsync(args.AffectedDirectories);
                await Task.WhenAll(AllBrowsers().Select(peer => peer.RefreshFreeSpaceAsync()));
            }
            catch (Exception ex) { browser.StatusMessage = $"Could not refresh folders: {ex.Message}"; }
        };
        browser.PropertyChanged += propertyChanged;
        browser.Files.CollectionChanged += filesChanged;
        browser.SelectedItems.CollectionChanged += selectionChanged;
        browser.FileOperationCompleted += operationCompleted;
        _browserSubscriptions.Add(browser,
            new BrowserSubscriptions(propertyChanged, filesChanged, selectionChanged, operationCompleted));
    }

    private void DetachBrowser(FileBrowserViewModel browser, bool dispose = true)
    {
        if (!_browserSubscriptions.Remove(browser, out var handlers)) return;
        browser.PropertyChanged -= handlers.PropertyChanged;
        browser.Files.CollectionChanged -= handlers.FilesChanged;
        browser.SelectedItems.CollectionChanged -= handlers.SelectionChanged;
        browser.FileOperationCompleted -= handlers.OperationCompleted;
        if (dispose) browser.Dispose();
    }

    private sealed record BrowserSubscriptions(PropertyChangedEventHandler PropertyChanged,
        NotifyCollectionChangedEventHandler FilesChanged, NotifyCollectionChangedEventHandler SelectionChanged,
        EventHandler<FileOperationCompletedEventArgs> OperationCompleted);

    private void SynchronizeChrome()
    {
        var path = ActiveBrowser.CurrentPath;
        AddressText = path;
        IsAddressEditing = false;
        SynchronizeSidebarSelection();
        UpdatePreview();
        Title = string.IsNullOrWhiteSpace(path) ? "Mac Explorer" : $"{new DirectoryInfo(path).Name} — Mac Explorer";
        Breadcrumbs.Clear();
        if (!string.IsNullOrWhiteSpace(path))
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full) ?? string.Empty;
            Breadcrumbs.Add(new BreadcrumbItem(root, root) { ShowSeparator = false });
            var current = root;
            foreach (var name in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, name);
                Breadcrumbs.Add(new BreadcrumbItem(name, current));
            }
        }
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(FreeSpaceText));
        OnPropertyChanged(nameof(IsEmpty));
        UpdateCommands();
    }

    [RelayCommand]
    private void EditAddress() => IsAddressEditing = true;

    public void RestoreAddress() => AddressText = ActiveBrowser.CurrentPath;
    public void RestoreAddress(FileBrowserViewModel browser) => browser.AddressText = browser.CurrentPath;

    private void SynchronizeSidebarSelection()
    {
        // A drive precedes a shortcut the user added for the same path, so the drive is selected.
        SelectedSidebarItem = _sidebarViewModel.Items.FirstOrDefault(item =>
            item.ItemType is (SidebarItemType.Folder or SidebarItemType.Cloud or SidebarItemType.Drive or SidebarItemType.Trash) && !string.IsNullOrWhiteSpace(item.Path)
            && !string.IsNullOrWhiteSpace(ActiveBrowser.CurrentPath)
            && PathSafety.Comparer.Equals(PathSafety.FullPath(item.Path), ActiveBrowser.CurrentPath));
    }

    private void OnDrivesChanged(IReadOnlyList<string> removedPaths)
    {
        if (SelectedSidebarItem is null || !_sidebarViewModel.Items.Contains(SelectedSidebarItem)) SynchronizeSidebarSelection();
        // Panes leave a drive that is being ejected once the outcome is known.
        foreach (var path in removedPaths.Where(path => !_ejecting.Contains(path)))
            foreach (var browser in AllBrowsers()) _ = LeaveDriveAsync(browser, path);
    }

    private FileBrowserViewModel[] AllBrowsers() =>
        Tabs.SelectMany(tab => new[] { tab.LeftBrowser, tab.RightBrowser }).ToArray();

    private static async Task LeaveDriveAsync(FileBrowserViewModel browser, string path, string? message = null)
    {
        try { await browser.LeaveRemovedVolumeAsync(path, message); }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Unable to leave removed drive {Path}", path);
            browser.StatusMessage = $"Unable to leave removed drive: {ex.Message}";
        }
    }

    private void OnEjecting(object? sender, DriveEjectEventArgs e)
    {
        var paths = e.Volumes.Select(volume => volume.Path).ToArray();
        e.IsBusy |= paths.Any(path => (_dialogPaths is { } busy && FileBrowserViewModel.Overlaps(busy, path))
            || AllBrowsers().Any(browser => browser.IsOperatingOn(path)));
        if (e.IsBusy) return;
        foreach (var path in paths)
        {
            _ejecting.Add(path);
            foreach (var browser in AllBrowsers()) browser.ReleaseVolume(path);
        }
    }

    private void OnEjectFinished(object? sender, DriveEjectEventArgs e)
    {
        _sidebarViewModel.RefreshDrives();
        foreach (var volume in e.Volumes)
        {
            _ejecting.Remove(volume.Path);
            var mounted = FindVolume(volume.Path) is not null;
            foreach (var browser in AllBrowsers())
            {
                browser.ResumeWatching(volume.Path);
                if (!mounted) _ = LeaveDriveAsync(browser, volume.Path, e.Succeeded ? EjectedMessage(volume) : null);
            }
        }
    }

    private VolumeInfo? FindVolume(string path) =>
        _sidebarViewModel.Volumes?.Volumes.FirstOrDefault(volume => volume.Path == path);

    private static string EjectedMessage(VolumeInfo volume) => volume.Ejection == DriveEjection.DiskutilEject
        ? $"\"{volume.Name}\" was ejected and is safe to remove." : $"\"{volume.Name}\" was unmounted.";

    public bool CanEject(SidebarItem? item) => item is { ItemType: SidebarItemType.Drive }
        && _driveEjector?.IsEjecting(item.Path) == false && FindVolume(item.Path) is { Ejection: not DriveEjection.None };

    public async Task EjectDriveAsync(SidebarItem? item)
    {
        if (_driveEjector is null || item is null || FindVolume(item.Path) is not { } volume) return;
        var browser = ActiveBrowser;
        browser.StatusMessage = $"Ejecting \"{volume.Name}\"…";
        var result = await _driveEjector.EjectAsync(volume);
        browser.StatusMessage = result.Outcome switch
        {
            EjectOutcome.Succeeded => EjectedMessage(volume),
            EjectOutcome.InUse => $"\"{volume.Name}\" is in use by {result.Detail ?? "another app"}. Close anything open on it and try again.",
            EjectOutcome.BusyHere => $"Mac Explorer is still working with files on \"{volume.Name}\". Wait for that to finish, or cancel it, and try again.",
            EjectOutcome.AlreadyEjecting => $"\"{volume.Name}\" is already being ejected.",
            EjectOutcome.NotRemovable => $"\"{volume.Name}\" is an internal drive and cannot be ejected.",
            EjectOutcome.TimedOut => $"\"{volume.Name}\" has not finished ejecting. Do not unplug it until it disappears from the sidebar.",
            _ => $"\"{volume.Name}\" could not be ejected: {result.Detail}"
        };
        if (_dialogs is not null && result.Outcome is not (EjectOutcome.Succeeded or EjectOutcome.AlreadyEjecting))
            await _dialogs.ShowMessageAsync($"Could not eject \"{volume.Name}\"", browser.StatusMessage);
    }

    // Selection is chrome state, not an activation event: the same item can be
    // activated repeatedly, and programmatic synchronization never navigates.
    [RelayCommand]
    private async Task ActivateSidebarItemAsync(SidebarItem? item)
    {
        if (item is { ItemType: SidebarItemType.Trash })
        {
            try { await OpenTrashAsync(ActiveBrowser, item.Path); }
            finally { SynchronizeSidebarSelection(); }
            return;
        }
        if (item is not { ItemType: SidebarItemType.Folder or SidebarItemType.Cloud or SidebarItemType.Drive or SidebarItemType.Search, Path.Length: > 0 }) return;
        var browser = ActiveBrowser;
        try
        {
            await browser.NavigateToAsync(item.Path);
            if (item.ItemType == SidebarItemType.Search && PathSafety.Comparer.Equals(browser.CurrentPath, PathSafety.FullPath(item.Path)))
                browser.SearchQuery = item.Query;
        }
        catch (Exception ex) { browser.StatusMessage = ex.Message; }
        finally { SynchronizeSidebarSelection(); }
    }

    public void AddQuickAccessPaths(IEnumerable<string> paths)
    {
        var changed = false;
        foreach (var path in paths) changed |= _locations.AddQuickAccessPath(path);
        if (changed) PersistUiSettings();
    }

    public void RemoveQuickAccessItem(SidebarItem? item)
    {
        if (item is not { IsUserAdded: true } || !(item.ItemType == SidebarItemType.Search
            ? _locations.RemoveSavedSearch(item.Name) : _locations.RemoveQuickAccessPath(item.Path))) return;
        SynchronizeSidebarSelection();
        PersistUiSettings();
    }

    /// <summary>Keep the current search in the sidebar.</summary>
    [RelayCommand]
    private Task SaveSearchAsync()
    {
        var browser = ActiveBrowser;
        var (folder, query) = (browser.CurrentPath, browser.SearchQuery.Trim());
        if (query.Length == 0 || string.IsNullOrWhiteSpace(folder)) return Task.CompletedTask;
        return WithDialogAsync(browser, () => _dialogs!.EditNameAsync("Save search", query.Replace(':', ' ').Replace('/', ' '), "Save", name =>
        {
            _locations.SaveSearch(new SavedSearch { Name = name, Folder = folder, Query = query });
            PersistUiSettings();
            return Task.CompletedTask;
        }));
    }

    public bool ShowGitStatus => _locations.ShowGitStatus;
    public bool ShowFolderSizes => _locations.ShowFolderSizes;
    public Task ToggleGitStatusAsync()
    {
        _locations.ShowGitStatus = !_locations.ShowGitStatus;
        return ReloadAnnotationsAsync();
    }
    public Task ToggleFolderSizesAsync()
    {
        _locations.ShowFolderSizes = !_locations.ShowFolderSizes;
        return ReloadAnnotationsAsync();
    }
    private Task ReloadAnnotationsAsync()
    {
        PersistUiSettings();
        return Task.WhenAll(Tabs.SelectMany(tab => new[] { tab.LeftBrowser, tab.RightBrowser }).Select(browser => browser.AnnotateAsync()));
    }

    /// <summary>Called when the window regains focus: commits, checkouts and Finder tags change nothing the folder watcher sees.</summary>
    public Task RefreshMarksAsync() => Task.WhenAll(LeftBrowser.RefreshMarksAsync(),
        IsDualPaneVisible ? RightBrowser.RefreshMarksAsync() : Task.CompletedTask);

    /// <summary>Ranks what is inside the selected folder, or the current folder.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenTerminal))]
    private Task DiskUsageAsync()
    {
        var browser = ActiveBrowser;
        var folder = browser.SelectedFile is { IsFolder: true } selected ? selected.Path : browser.CurrentPath;
        return WithDialogAsync(browser, async () =>
        {
            if (await _dialogs!.ShowDiskUsageAsync(folder) is { } target) await browser.NavigateToAsync(target);
        });
    }

    partial void OnIsDualPaneVisibleChanged(bool value)
    {
        _dualPaneService.IsDualPaneEnabled = value;
        if (!value) ActivateBrowser(LeftBrowser);
        OnPropertyChanged(nameof(FolderColumns));
        OnPropertyChanged(nameof(IsRightActive));
        OnPropertyChanged(nameof(IsLeftActive));
        UpdateCommands();
        PersistUiSettings();
    }

    partial void OnViewModeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsDetailsView));
        OnPropertyChanged(nameof(IsListView));
        OnPropertyChanged(nameof(IsIconView));
        PersistUiSettings();
    }

    private void PersistUiSettings()
    {
        if (_settingsService is null || _suppressUiPersist) return;
        _locations.ViewModeIndex = Math.Clamp(ViewModeIndex, 0, 2);
        _locations.IsDualPaneVisible = IsDualPaneVisible;
        _locations.IsPreviewVisible = IsPreviewVisible;
        _locations.ShowStatusMessages = ShowStatusMessages;
        _locations.LiveRefreshEnabled = _locations.LiveRefreshEnabled;
        _locations.VisibleColumns = ExplorerColumnCatalog.Normalize(_locations.VisibleColumns);
        try { _settingsService.Save(_locations); }
        catch (Exception ex)
        {
            ActiveBrowser.StatusMessage = $"Could not save explorer settings: {ex.Message}";
            Serilog.Log.Error(ex, "Unable to save explorer settings");
        }
    }

    public async Task NavigateAddressAsync(FileBrowserViewModel browser)
    {
        var path = browser.AddressText.Trim();
        try
        {
            if (path == "~") path = _locations.HomePath;
            else if (path.StartsWith("~/", StringComparison.Ordinal)) path = Path.Combine(_locations.HomePath, path[2..]);
            await browser.NavigateToAsync(path);
            RestoreAddress(browser);
        }
        catch (Exception ex) { browser.StatusMessage = ex.Message; }
    }

    [RelayCommand]
    private async Task NavigateAddressAsync()
    {
        var browser = ActiveBrowser;
        browser.AddressText = AddressText;
        await NavigateAddressAsync(browser);
        AddressText = browser.AddressText;
    }

    [RelayCommand]
    private async Task NavigateBreadcrumbAsync(BreadcrumbItem? breadcrumb)
    {
        if (breadcrumb is null) return;
        var browser = ActiveBrowser;
        try { await browser.NavigateToAsync(breadcrumb.Path); }
        catch (Exception ex) { browser.StatusMessage = ex.Message; }
    }

    private async Task InitializeRightAsync()
    {
        if (string.IsNullOrWhiteSpace(RightBrowser.CurrentPath))
            await RightBrowser.NavigateToAsync(_initialRightPathOverride ?? _locations.InitialRightPath);
    }

    [RelayCommand]
    private async Task ToggleDualPaneAsync()
    {
        try
        {
            IsDualPaneVisible = !IsDualPaneVisible;
            if (IsDualPaneVisible) await InitializeRightAsync();
        }
        catch (Exception ex) { ActiveBrowser.StatusMessage = ex.Message; }
    }

    [RelayCommand]
    public void ToggleShowDotFiles()
    {
        var newValue = !ActiveBrowser.ShowDotFiles;
        foreach (var tab in Tabs)
        {
            tab.LeftBrowser.ShowDotFiles = newValue;
            tab.RightBrowser.ShowDotFiles = newValue;
        }
        _locations.ShowDotFiles = newValue;
        PersistUiSettings();
        OnPropertyChanged(nameof(ShowDotFiles));
    }

    [RelayCommand]
    public void ToggleLiveRefresh()
    {
        var newValue = !_locations.LiveRefreshEnabled;
        _locations.LiveRefreshEnabled = newValue;
        foreach (var tab in Tabs)
        {
            tab.LeftBrowser.LiveRefreshEnabled = newValue;
            tab.RightBrowser.LiveRefreshEnabled = newValue;
        }
        PersistUiSettings();
        OnPropertyChanged(nameof(LiveRefreshEnabled));
    }

    partial void OnShowStatusMessagesChanged(bool value)
    {
        foreach (var tab in Tabs)
        {
            tab.LeftBrowser.ShowStatusMessages = value;
            tab.RightBrowser.ShowStatusMessages = value;
        }
        _locations.ShowStatusMessages = value;
        PersistUiSettings();
    }

    [RelayCommand]
    public void ToggleShowStatusMessages()
    {
        ShowStatusMessages = !ShowStatusMessages;
    }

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

    [RelayCommand(CanExecute = nameof(CanDuplicate))]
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
        && !OtherBrowser.IsBusy && !OtherBrowser.IsInTrash && !string.IsNullOrWhiteSpace(OtherBrowser.CurrentPath)
        && !PathSafety.Comparer.Equals(OtherBrowser.CurrentPath, ActiveBrowser.CurrentPath);

    [RelayCommand(CanExecute = nameof(CanTransferToOtherPane))]
    private Task CopyToOtherPaneAsync() => TransferToOtherPaneAsync(copy: true);

    [RelayCommand(CanExecute = nameof(CanTransferToOtherPane))]
    private Task MoveToOtherPaneAsync() => TransferToOtherPaneAsync(copy: false);

    // The other pane refreshes through FileOperationCompleted, like after any transfer.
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

    public async Task ExtractArchiveAsync(FileBrowserViewModel browser)
    {
        var selected = browser.SelectedFile;
        if (selected is null || !IsSupportedArchive(selected.Path) || _dialogs is null) return;
        var destination = await _dialogs.PromptArchiveDestinationAsync(ArchiveFormats.WithoutExtension(selected.Path));
        if (string.IsNullOrWhiteSpace(destination)) return;
        await WithDialogAsync(browser, () => _dialogs.ShowOperationProgressAsync<bool>("Extracting archive", async (progress, cancellation) =>
        {
            var archiveProgress = new Progress<ArchiveProgress>(value =>
                progress.Report(new PasteProgressEventArgs(ClipboardOperation.Copy, selected.Path, value.Completed, value.Total)));
            try
            {
                var extraction = await _archiveService.ExtractAsync(selected.Path, null, destination,
                    _dialogs.ResolveArchiveConflictsAsync, archiveProgress, cancellation);
                await browser.RefreshAsync(cancellation);
                browser.StatusMessage = extraction.Message;
                return true;
            }
            catch (OperationCanceledException)
            {
                browser.StatusMessage = "Extraction cancelled";
                return false;
            }
        }), selected.Path, destination);
    }

    public async Task CreateArchiveAsync(FileBrowserViewModel browser)
    {
        if (_dialogs is null || browser.SelectedItems.Count == 0) return;
        var parent = browser.CurrentPath;
        var initialName = browser.SelectedItems.Count == 1
            ? $"{browser.SelectedItems[0].Name}.7z"
            : "Archive.7z";
        var options = await _dialogs.PromptArchiveCreationAsync(Path.Combine(parent, initialName));
        if (options is null) return;
        var sources = browser.SelectedItems.Select(item => item.Path).ToArray();
        await WithDialogAsync(browser, () => _dialogs.ShowOperationProgressAsync<bool>("Creating archive", async (progress, cancellation) =>
        {
            var archiveProgress = new Progress<ArchiveProgress>(value =>
                progress.Report(new PasteProgressEventArgs(ClipboardOperation.Copy, options.ArchivePath, value.Completed, value.Total)));
            await _archiveService.CreateAsync(options.ArchivePath,
                sources, options.Format, archiveProgress, cancellation);
            await browser.RefreshAsync(cancellation);
            return true;
        }), [.. sources, options.ArchivePath]);
    }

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

    [RelayCommand(CanExecute = nameof(CanRename))]
    private async Task DeleteAsync()
    {
        var browser = ActiveBrowser;
        var paths = browser.SelectedItems.Select(item => item.Path).Distinct(StringComparer.Ordinal).ToArray();
        if (paths.Length == 0) return;
        await WithDialogAsync(browser, () => browser.DeleteItemsAsync(paths));
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task PermanentlyDeleteAsync()
    {
        var browser = ActiveBrowser;
        var paths = browser.SelectedItems.Select(item => item.Path).Distinct(PathSafety.Comparer).ToArray();
        if (paths.Length == 0) return;
        await WithDialogAsync(browser, async () =>
        {
            if (await _dialogs!.ConfirmPermanentDeleteAsync(paths))
                await browser.DeleteItemsPermanentlyAsync(paths);
        });
    }

    [RelayCommand(CanExecute = nameof(CanProperties))]
    private async Task PropertiesAsync()
    {
        var browser = ActiveBrowser;
        var paths = browser.SelectedItems.Select(item => item.Path).ToArray();
        if (paths.Length > 0) await WithDialogAsync(browser, () => _dialogs!.ShowPropertiesAsync(paths));
    }

    private async Task WithDialogAsync(FileBrowserViewModel browser, Func<Task> action, params string[] paths)
    {
        if (_dialogs is null || _dialogBusy) return;
        _dialogBusy = true;
        _dialogPaths = paths;
        NotifyRunningOperation();
        UpdateCommands();
        try { await (_dialogWork = action()); }
        catch (OperationCanceledException) when (_stopping) { }
        catch (Exception ex)
        {
            _dialogPaths = null;
            NotifyRunningOperation();
            browser.StatusMessage = ex.Message;
            try { await _dialogs.ShowMessageAsync("Operation failed", ex.Message); }
            catch (Exception dialogError) { browser.StatusMessage = $"{ex.Message} ({dialogError.Message})"; }
        }
        finally { _dialogBusy = false; _dialogPaths = null; NotifyRunningOperation(); UpdateCommands(); }
    }
}
