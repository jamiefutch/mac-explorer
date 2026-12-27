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
    private readonly ArchiveActions _archives;
    private readonly DriveActions _drives;
    private readonly IExternalAppService _externalApps;
    private readonly ExplorerLocations _locations;
    private readonly Func<FileBrowserViewModel>? _browserFactory;
    private readonly SettingsService? _settingsService;
    private readonly IDriveEjector? _driveEjector;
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
    public bool HasRunningOperation => HasRunningArchive || Queues.Any(queue => queue.HasActive);
    private IEnumerable<IFileOperationQueue> Queues => AllBrowsers().Select(browser => browser.Queue).Distinct();
    public bool HasRunningArchive => _dialogPaths is { Length: > 0 } || _dialogs?.IsArchiveBusy == true;
    public bool IsDetailsView => ViewModeIndex == 0;
    public bool IsListView => ViewModeIndex == 1;
    public bool IsIconView => ViewModeIndex == 2;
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
        _archives = new ArchiveActions(_archiveService, () => _dialogs, WithDialogAsync);
        _externalApps = externalApps ?? new ExternalAppService();
        _dialogs = dialogs;
        _locations = locations ?? ExplorerLocations.CreateDefault();
        _locations.VisibleColumns ??= new List<string>(ExplorerColumnCatalog.Defaults);
        _locations.ViewsChanged += OnViewsChanged;
        _locations.SettingChanged += OnSettingChanged;
        _sidebarViewModel.DrivesChanged += OnDrivesChanged;
        _browserFactory = browserFactory;
        _settingsService = settingsService;
        if (settingsService is not null) settingsService.SaveFailed += OnSaveFailed;
        _driveEjector = driveEjector;
        _drives = new DriveActions(driveEjector, sidebarViewModel, AllBrowsers, () => ActiveBrowser, IsWorkingOn, () => _dialogs);
        _drives.Attach();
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
        _settingsService?.Flush();
        if (_settingsService is not null) _settingsService.SaveFailed -= OnSaveFailed;
        _locations.ViewsChanged -= OnViewsChanged;
        _locations.SettingChanged -= OnSettingChanged;
        _sidebarViewModel.DrivesChanged -= OnDrivesChanged;
        _drives.Detach();
        _sidebarViewModel.Dispose();
        Preview.Dispose();
        Tabs.CollectionChanged -= OnTabsChanged;
        foreach (var tab in Tabs)
        {
            DetachBrowser(tab.LeftBrowser);
            DetachBrowser(tab.RightBrowser);
        }
    }

    public void ToggleRestoreSession()
    {
        _locations.RestoreSession = !_locations.RestoreSession;
        PersistSetting(nameof(RestoreSession));
    }

    [RelayCommand]
    private void TogglePreview() => IsPreviewVisible = !IsPreviewVisible;
    partial void OnIsPreviewVisibleChanged(bool value)
    {
        UpdatePreview();
        if (_suppressUiPersist) return;
        _locations.IsPreviewVisible = value;
        PersistSetting(nameof(IsPreviewVisible));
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

    public Task<bool>? PendingStop => _confirmations.Values.FirstOrDefault();

    public bool IsOnlyCopying => !HasRunningArchive && Queues.All(queue => queue.IsOnlyCopying);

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

    public Task<bool> StopOperationsAsync() => StopOperationsAsync(false);
    public Task<bool> StopArchiveAsync() => StopOperationsAsync(true);

    private async Task<bool> StopOperationsAsync(bool onlyArchive)
    {
        var archive = _dialogPaths is { Length: > 0 } ? _dialogWork : Task.CompletedTask;
        _stopping = true;
        try
        {
            _dialogs?.CancelOperations();
            var queues = Task.WhenAll(onlyArchive ? [] : Queues.Select(queue => queue.StopAllAsync()).ToArray());
            var archiveFailed = _dialogs is not null && await _dialogs.StopArchiveAsync();
            var succeeded = (await queues).All(result => result) && !archiveFailed;
            await archive.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            return succeeded && !archive.IsFaulted;
        }
        finally { _stopping = false; }
    }

    private void AttachBrowser(FileBrowserViewModel browser)
    {
        if (_browserSubscriptions.ContainsKey(browser)) return;
        _drives.Release(browser);
        browser.ViewFor = _locations.ViewFor;
        browser.ApplyView(browser.CurrentPath);
        PropertyChangedEventHandler propertyChanged = (_, args) =>
        {
            if (args.PropertyName == nameof(FileBrowserViewModel.IsBusy))
                OnPropertyChanged(nameof(HasBusyTab));
            if (args.PropertyName == nameof(FileBrowserViewModel.Queue)) NotifyRunningOperation();
            if (args.PropertyName == nameof(FileBrowserViewModel.IsBusy))
                CloseTabCommand.NotifyCanExecuteChanged();
            if (browser == OtherBrowser && args.PropertyName is nameof(FileBrowserViewModel.IsBusy) or nameof(FileBrowserViewModel.CurrentPath))
                UpdateCommands();
            if (args.PropertyName == nameof(FileBrowserViewModel.CurrentPath)) _locations.AddRecentFolder(browser.CurrentPath);
            OnBrowserViewChanged(browser, args);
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
        browser.PropertyChanged += propertyChanged;
        browser.Files.CollectionChanged += filesChanged;
        browser.SelectedItems.CollectionChanged += selectionChanged;
        _browserSubscriptions.Add(browser,
            new BrowserSubscriptions(propertyChanged, filesChanged, selectionChanged));
    }

    private void DetachBrowser(FileBrowserViewModel browser, bool dispose = true)
    {
        if (!_browserSubscriptions.Remove(browser, out var handlers)) return;
        browser.PropertyChanged -= handlers.PropertyChanged;
        browser.Files.CollectionChanged -= handlers.FilesChanged;
        browser.SelectedItems.CollectionChanged -= handlers.SelectionChanged;
        if (dispose) browser.Dispose();
    }

    private sealed record BrowserSubscriptions(PropertyChangedEventHandler PropertyChanged,
        NotifyCollectionChangedEventHandler FilesChanged, NotifyCollectionChangedEventHandler SelectionChanged);

    private void SynchronizeChrome()
    {
        var path = ActiveBrowser.CurrentPath;
        AddressText = path;
        IsAddressEditing = false;
        NotifyView();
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
        _drives.Leave(removedPaths);
    }

    private FileBrowserViewModel[] AllBrowsers() =>
        Tabs.SelectMany(tab => new[] { tab.LeftBrowser, tab.RightBrowser }).ToArray();

    private bool IsWorkingOn(string path) => (_dialogPaths is { } busy && FileBrowserViewModel.Overlaps(busy, path))
        || Queues.Any(queue => queue.IsOperatingOn(path));
    public bool CanEject(SidebarItem? item) => _drives.CanEject(item);
    public Task EjectDriveAsync(SidebarItem? item) => _drives.EjectAsync(item);

    // Selection is chrome state, not an activation event: the same item can be
    // activated repeatedly, and programmatic synchronization never navigates.
    [RelayCommand]
    private async Task ActivateSidebarItemAsync(SidebarItem? item)
    {
        if (item is not { ItemType: SidebarItemType.Folder or SidebarItemType.Cloud or SidebarItemType.Drive or SidebarItemType.Search or SidebarItemType.Trash, Path.Length: > 0 }) return;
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
        PersistSetting(nameof(ShowGitStatus));
        return _annotations;
    }
    public Task ToggleFolderSizesAsync()
    {
        _locations.ShowFolderSizes = !_locations.ShowFolderSizes;
        PersistSetting(nameof(ShowFolderSizes));
        return _annotations;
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
        if (_suppressUiPersist) return;
        _locations.IsDualPaneVisible = value;
        PersistSetting(nameof(IsDualPaneVisible));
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
        _locations.ShowDotFiles = newValue;
        PersistSetting(nameof(ShowDotFiles));
    }

    [RelayCommand]
    public void ToggleLiveRefresh()
    {
        _locations.LiveRefreshEnabled = !_locations.LiveRefreshEnabled;
        PersistSetting(nameof(LiveRefreshEnabled));
    }

    partial void OnShowStatusMessagesChanged(bool value)
    {
        foreach (var tab in Tabs)
        {
            tab.LeftBrowser.ShowStatusMessages = value;
            tab.RightBrowser.ShowStatusMessages = value;
        }
        if (_locations.ShowStatusMessages == value) return;
        _locations.ShowStatusMessages = value;
        PersistSetting(nameof(ShowStatusMessages));
    }

    [RelayCommand]
    public void ToggleShowStatusMessages()
    {
        ShowStatusMessages = !ShowStatusMessages;
    }

    private async Task RunOperationAsync(FileBrowserViewModel browser, Func<Task> operation)
    {
        try { await operation(); }
        catch (Exception ex)
        {
            browser.StatusMessage = ex.Message;
            if (_dialogs is { IsClosed: false }) await _dialogs.ShowMessageAsync("Operation failed", ex.Message);
        }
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
