using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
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
    private ExplorerTabViewModel _activeTab;
    private string? _initialPathOverride;
    private string? _initialRightPathOverride;
    private bool _suppressUiPersist;

    [ObservableProperty] private string _title = "Mac Explorer";
    [ObservableProperty] private int _viewModeIndex;
    [ObservableProperty] private string _addressText = string.Empty;
    [ObservableProperty] private bool _isAddressEditing;
    [ObservableProperty] private bool _isDualPaneVisible;
    [ObservableProperty] private SidebarItem? _selectedSidebarItem;
    [ObservableProperty] private bool _showStatusMessages = true;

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
    public string SelectionSummary => ActiveBrowser.SelectedItemCount == 0
        ? string.Empty : $"{ActiveBrowser.SelectedItemCount} selected";
    public bool IsEmpty => ActiveBrowser.Files.Count == 0;
    public bool CanCreateNewWindow => _browserFactory is not null;
    public bool CanMoveActiveTabToNewWindow =>
        Tabs.Count > 1 && CanCreateNewWindow && !ActiveTab.LeftBrowser.IsBusy && !ActiveTab.RightBrowser.IsBusy;
    public bool HasBusyTab => Tabs.Any(tab => tab.LeftBrowser.IsBusy || tab.RightBrowser.IsBusy);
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
        IArchiveService? archiveService = null, IDriveEjector? driveEjector = null)
    {
        _sidebarViewModel = sidebarViewModel;
        _dualPaneService = dualPaneService;
        _shellOpen = shellOpen ?? new ShellOpenService();
        _archiveService = archiveService ?? new ArchiveService();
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
                await LeftBrowser.NavigateToAsync(_initialPathOverride ?? _locations.InitialLeftPath);
            if (IsDualPaneVisible) await InitializeRightAsync();
        }
        catch (Exception ex) { LeftBrowser.StatusMessage = ex.Message; _initialized = false; }
        SynchronizeChrome();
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
    private async Task NewTabAsync()
    {
        if (_browserFactory is null) return;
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
        var sourceTab = ActiveTab;
        var leftPath = string.IsNullOrWhiteSpace(ActiveBrowser.CurrentPath)
            ? _locations.HomePath : ActiveBrowser.CurrentPath;
        var rightPath = string.IsNullOrWhiteSpace(sourceTab.RightBrowser.CurrentPath)
            ? leftPath : sourceTab.RightBrowser.CurrentPath;
        try
        {
            await left.NavigateToAsync(leftPath);
            await right.NavigateToAsync(rightPath);
            if (string.IsNullOrWhiteSpace(left.CurrentPath))
            {
                Tabs.Remove(tab);
                DetachBrowser(left);
                DetachBrowser(right);
                ActiveBrowser.StatusMessage = left.StatusMessage;
                return;
            }
            ActivateTab(tab);
        }
        catch (Exception ex)
        {
            Tabs.Remove(tab);
            DetachBrowser(left);
            DetachBrowser(right);
            ActiveBrowser.StatusMessage = $"Could not open new tab: {ex.Message}";
        }
    }

    private bool CanCreateTab() => _browserFactory is not null;

    [RelayCommand(CanExecute = nameof(CanCloseTab))]
    private void CloseTab(ExplorerTabViewModel? tab)
    {
        if (tab is null || tab.LeftBrowser.IsBusy || tab.RightBrowser.IsBusy) return;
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
            settingsService: _settingsService, driveEjector: _driveEjector);
        if (!string.IsNullOrWhiteSpace(ActiveBrowser.CurrentPath))
            viewModel.SetInitialPath(ActiveBrowser.CurrentPath);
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
            settingsService: _settingsService, driveEjector: _driveEjector);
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
            if (browser != ActiveBrowser) return;
            if (args.PropertyName == nameof(FileBrowserViewModel.CurrentPath)) SynchronizeChrome();
            if (args.PropertyName == nameof(FileBrowserViewModel.SelectedItems)) OnPropertyChanged(nameof(SelectedFiles));
            OnPropertyChanged(nameof(SelectionSummary));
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
            if (browser != ActiveBrowser) return;
            OnPropertyChanged(nameof(SelectionSummary));
            UpdateCommands();
        };
        EventHandler<FileOperationCompletedEventArgs> operationCompleted = async (_, args) =>
        {
            try
            {
                foreach (var peer in Tabs.SelectMany(tab => new[] { tab.LeftBrowser, tab.RightBrowser })
                             .Where(peer => peer != browser))
                    await peer.RefreshIfAffectedAsync(args.AffectedDirectories);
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
            item.ItemType is (SidebarItemType.Folder or SidebarItemType.Cloud or SidebarItemType.Drive) && !string.IsNullOrWhiteSpace(item.Path)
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
        if (item is not { ItemType: SidebarItemType.Folder or SidebarItemType.Cloud or SidebarItemType.Drive, Path.Length: > 0 }) return;
        var browser = ActiveBrowser;
        try { await browser.NavigateToAsync(item.Path); }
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
        if (item is not { IsUserAdded: true } || !_locations.RemoveQuickAccessPath(item.Path)) return;
        SynchronizeSidebarSelection();
        PersistUiSettings();
    }

    partial void OnIsDualPaneVisibleChanged(bool value)
    {
        _dualPaneService.IsDualPaneEnabled = value;
        if (!value) ActivateBrowser(LeftBrowser);
        OnPropertyChanged(nameof(FolderColumns));
        OnPropertyChanged(nameof(IsRightActive));
        OnPropertyChanged(nameof(IsLeftActive));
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
    private bool CanNewFolder() => _dialogs is not null && !_dialogBusy && !ActiveBrowser.IsBusy && !string.IsNullOrWhiteSpace(ActiveBrowser.CurrentPath);
    private bool CanRename() => _dialogs is not null && !_dialogBusy && ActiveBrowser.CanRename;
    private bool CanDelete() => _dialogs is not null && !_dialogBusy && ActiveBrowser.CanOperateOnSelection;
    private bool CanProperties() => _dialogs is not null && !_dialogBusy && !ActiveBrowser.IsBusy && ActiveBrowser.SelectedItems.Count == 1;
    private void UpdateCommands()
    {
        OpenCommand.NotifyCanExecuteChanged();
        NewFolderCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        PermanentlyDeleteCommand.NotifyCanExecuteChanged();
        PropertiesCommand.NotifyCanExecuteChanged();
    }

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
        var isFolder = item.IsFolder;
        try
        {
            if (isFolder) await browser.NavigateToAsync(path);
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
        var destination = await _dialogs.PromptArchiveDestinationAsync(selected.Path[..^selected.Extension.Length]);
        if (string.IsNullOrWhiteSpace(destination)) return;
        await WithDialogAsync(browser, () => _dialogs.ShowOperationProgressAsync<bool>("Extracting archive", async (progress, cancellation) =>
        {
            var archiveProgress = new Progress<ArchiveProgress>(value =>
                progress.Report(new PasteProgressEventArgs(ClipboardOperation.Copy, selected.Path, value.Completed, value.Total)));
            await _archiveService.ExtractAsync(selected.Path, null, destination, false, archiveProgress, cancellation);
            await browser.RefreshAsync(cancellation);
            return true;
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

    public static bool IsSupportedArchive(string path)
    {
        var lower = path.ToLowerInvariant();
        return lower.EndsWith(".7z", StringComparison.Ordinal)
            || lower.EndsWith(".zip", StringComparison.Ordinal)
            || lower.EndsWith(".rar", StringComparison.Ordinal)
            || lower.EndsWith(".tar", StringComparison.Ordinal)
            || lower.EndsWith(".tar.gz", StringComparison.Ordinal)
            || lower.EndsWith(".tgz", StringComparison.Ordinal);
    }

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
        var selected = browser.SelectedItems.SingleOrDefault();
        if (selected is null) return;
        var path = selected.Path;
        var name = selected.Name;
        await WithDialogAsync(browser, () => _dialogs!.EditNameAsync("Rename", name, "Rename",
            newName => browser.RenameItemAsync(path, newName)));
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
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
        var selected = browser.SelectedItems.SingleOrDefault();
        if (selected is not null)
            await WithDialogAsync(browser, () => _dialogs!.ShowPropertiesAsync(selected.Path));
    }

    private async Task WithDialogAsync(FileBrowserViewModel browser, Func<Task> action, params string[] paths)
    {
        if (_dialogs is null || _dialogBusy) return;
        _dialogBusy = true;
        _dialogPaths = paths;
        UpdateCommands();
        try { await action(); }
        catch (Exception ex)
        {
            _dialogPaths = null;
            browser.StatusMessage = ex.Message;
            try { await _dialogs.ShowMessageAsync("Operation failed", ex.Message); }
            catch (Exception dialogError) { browser.StatusMessage = $"{ex.Message} ({dialogError.Message})"; }
        }
        finally { _dialogBusy = false; _dialogPaths = null; UpdateCommands(); }
    }
}
