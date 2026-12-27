using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MacExplorer.Dialogs;
using MacExplorer.Models;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

/// <summary>A folder pane. Selection is authoritative; shell opening and confirmation belong to the window.</summary>
public partial class FileBrowserViewModel : ViewModelBase, IDisposable
{
    private readonly IFileSystemService _fileSystemService;
    private readonly IClipboardService _clipboardService;
    private readonly ISearchService _searchService;
    private readonly IUndoRedoService _undoRedoService;
    private readonly NavigationHistoryService _history = new();
    private IExplorerDialogService? _dialogs;
    private readonly FolderWatcher _watcher;
    private bool _listingIsStale;
    private bool _liveRefreshEnabled;
    private bool _disposed;
    private const int FileBatchSize = 500;
    private bool _suppressSelection;
    private bool _refreshPending;
    private bool _isRefreshing;
    private CancellationTokenSource? _backgroundRefresh;
    private Task _backgroundRefreshFinished = Task.CompletedTask;
    private List<FileSystemObject> _listing = new();
    private string[]? _preferredSelection;

    [ObservableProperty] private string _currentPath = string.Empty;
    /// <summary>Narrows the items already shown; unlike search it never looks in subfolders.</summary>
    [ObservableProperty] private string _filterText = string.Empty;
    [ObservableProperty] private bool _isFilterVisible;
    /// <summary>An <see cref="ExplorerColumnCatalog"/> column. The view does the sorting.</summary>
    [ObservableProperty] private string _sortColumn = ExplorerColumnCatalog.Name;
    [ObservableProperty] private bool _sortDescending;
    private IReadOnlyCollection<FileSystemObject> _unfiltered = Array.Empty<FileSystemObject>();
    [ObservableProperty] private string _addressText = string.Empty;
    [ObservableProperty] private ObservableCollection<FileSystemObject> _files = new();
    [ObservableProperty] private ObservableCollection<DirectoryItem> _directories = new();
    [ObservableProperty] private ObservableCollection<FileSystemObject> _selectedItems = new();
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private bool _isSearching;
    [ObservableProperty] private bool _isShowingSearchResults;
    private (string Column, bool Descending) _listingSort = (ExplorerColumnCatalog.Name, false);
    [ObservableProperty] private bool _isWorking;
    [ObservableProperty] private bool _showDotFiles;
    [ObservableProperty] private bool _showStatusMessages = true;
    [ObservableProperty] private string _statusMessage = string.Empty;

    /// <summary>When enabled, refresh the pane after debounced filesystem changes in the current folder.</summary>
    public bool LiveRefreshEnabled
    {
        get => _liveRefreshEnabled;
        set
        {
            if (_liveRefreshEnabled == value) return;
            _liveRefreshEnabled = value;
            UpdateWatcher();
        }
    }

    public ObservableCollection<FileOperationActivityViewModel> OperationHistory => _queue.History;
    public IEnumerable<FileOperationActivityViewModel> VisibleOperations => ShowStatusMessages
        ? OperationHistory
        : OperationHistory.Where(op => op.IsActive);
    public bool HasVisibleOperations => VisibleOperations.Any();
    public bool HasOperationHistory => HasVisibleOperations;
    public bool HasCompletedOperations => ShowStatusMessages && OperationHistory.Any(op => !op.IsActive);
    public bool HasStatusMessage => ShowStatusMessages && !string.IsNullOrWhiteSpace(StatusMessage);
    public bool HasDismissibleMessages => HasStatusMessage || HasCompletedOperations;
    public FileSystemObject? SelectedFile => SelectedItems.Count == 1 ? SelectedItems[0] : null;
    public DirectoryItem? SelectedDirectory => SelectedFile as DirectoryItem;
    public int SelectedItemCount => SelectedItems.Count;
    public bool IsEmpty => Files.Count == 0;
    public bool ShowEmptyState => !IsWorking && !IsSearching && IsEmpty && AccessProblem is null;
    /// <summary>Set while <see cref="CurrentPath"/> is a folder that may not be listed.</summary>
    public AccessProblem? AccessProblem
    {
        get;
        private set { if (SetProperty(ref field, value)) OnPropertyChanged(nameof(ShowEmptyState)); }
    }
    internal Func<string, AccessProblem> DescribeAccess { get; set; } = FolderAccess.Describe;
    public string EmptyStateMessage => string.IsNullOrWhiteSpace(CurrentPath)
        ? "Choose a folder to get started."
        : FilterText.Length > 0 && _unfiltered.Count > 0
            ? "No items match the filter."
        : !string.IsNullOrWhiteSpace(SearchQuery)
            ? "No matching items. Try another search."
        : IsTrash
            ? "The Trash is empty."
            : "This folder is empty.";
    public string BusyMessage => IsSearching ? "Searching this folder…" : "Loading folder…";
    public bool ShowBusyMessage => (IsSearching && !HasPartialResults) || (IsWorking && !_isRefreshing);
    /// <summary>The running search has already shown matches.</summary>
    public bool HasPartialResults
    {
        get;
        private set { if (SetProperty(ref field, value)) OnPropertyChanged(nameof(ShowBusyMessage)); }
    }
    public bool IsBusy => (IsWorking && !_isRefreshing) || IsSearching;
    public bool CanGoBack => !IsBusy && _history.CanGoBack;
    public bool CanGoForward => !IsBusy && _history.CanGoForward;
    public bool CanGoUp => !IsBusy && !string.IsNullOrWhiteSpace(CurrentPath) && _fileSystemService.GetParentPath(CurrentPath) != null;
    public bool CanOperateOnSelection => !IsBusy && SelectedItems.Count > 0;
    public bool CanRename => HasSingleSelection && !IsInTrash;
    public bool CanPaste => !IsBusy && _hasClipboard && !IsInTrash && !string.IsNullOrWhiteSpace(CurrentPath);
    public bool CanCancelSearch => IsSearching || !string.IsNullOrWhiteSpace(SearchQuery);
    public bool CanUndo => !IsBusy && _undoRedoService.CanUndo;
    public bool CanRedo => !IsBusy && _undoRedoService.CanRedo;
    private bool CanNavigate => !IsBusy;
    public bool CanCreate => CanUseFolder && !IsInTrash;
    private bool CanUseFolder => !IsBusy && !string.IsNullOrWhiteSpace(CurrentPath);
    public event EventHandler<FileOperationCompletedEventArgs>? FileOperationCompleted;

    public FileBrowserViewModel(IFileSystemService fileSystemService, IClipboardService clipboardService,
        ISearchService searchService, IUndoRedoService undoRedoService, ItemAnnotationService? annotations = null, TrashService? trash = null,
        IFileOperationQueue? queue = null)
    {
        _watcher = new FolderWatcher(OnFolderChanged);
        _queue = queue ?? new FileOperationQueue();
        _queue.Changed += OnQueueChanged;
        _queue.FoldersChanged += OnFoldersChanged;
        _trash = trash;
        _annotations = annotations;
        _fileSystemService = fileSystemService;
        _clipboardService = clipboardService;
        _searchService = searchService;
        _undoRedoService = undoRedoService ?? throw new ArgumentNullException(nameof(undoRedoService));
        SelectedItems.CollectionChanged += OnSelectionChanged;
        OperationHistory.CollectionChanged += OnOperationHistoryChanged;
        _clipboardService.ClipboardChanged += OnClipboardChanged;
        _undoRedoService.OperationApplied += OnUndoRedoOperationApplied;
        RunInBackground(UpdateClipboardAsync, "Clipboard refresh");
    }

    public void ConfigureDialogs(IExplorerDialogService dialogs) =>
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

    public void Dispose()
    {
        _disposed = true;
        _annotationCts?.Cancel();
        _watcher.Dispose();
        StopSearch();
        _queue.Changed -= OnQueueChanged;
        _queue.FoldersChanged -= OnFoldersChanged;
        OperationHistory.CollectionChanged -= OnOperationHistoryChanged;
        _clipboardService.ClipboardChanged -= OnClipboardChanged;
        _undoRedoService.OperationApplied -= OnUndoRedoOperationApplied;
    }

    partial void OnSelectedItemsChanging(ObservableCollection<FileSystemObject> value) => SelectedItems.CollectionChanged -= OnSelectionChanged;
    partial void OnSelectedItemsChanged(ObservableCollection<FileSystemObject> value)
    {
        value.CollectionChanged += OnSelectionChanged;
        NotifySelection();
    }
    partial void OnFilesChanged(ObservableCollection<FileSystemObject> value)
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(EmptyStateMessage));
        InvalidateSummary();
    }
    partial void OnIsShowingSearchResultsChanged(bool value)
    {
        if (value) _listingSort = (SortColumn, SortDescending);
        else LeaveLocationSort();
        OnPropertyChanged(nameof(ShowsLocation));
    }
    private void LeaveLocationSort()
    {
        if (!ShowsLocation && SortColumn == ExplorerColumnCatalog.Location) Apply(() => SetSort(_listingSort.Column, _listingSort.Descending));
    }
    partial void OnIsSearchingChanged(bool value) => NotifyAvailability();
    partial void OnIsWorkingChanged(bool value)
    {
        NotifyAvailability();
        if (value || _disposed || _removedVolumes.Count == 0) return;
        // Yield so the operation that just finished can complete its own follow-up first.
        RunInBackground(async () => { await Task.Yield(); await LeaveRemovedVolumesAsync(); }, "Leaving removed drive");
    }
    partial void OnShowDotFilesChanged(bool value) => ReplaceFiles(_unfiltered);
    partial void OnFilterTextChanged(string value) => ReplaceFiles(_unfiltered);
    partial void OnIsFilterVisibleChanged(bool value) { if (!value) FilterText = string.Empty; }
    partial void OnShowStatusMessagesChanged(bool value)
    {
        OnPropertyChanged(nameof(VisibleOperations));
        OnPropertyChanged(nameof(HasVisibleOperations));
        OnPropertyChanged(nameof(HasOperationHistory));
        OnPropertyChanged(nameof(HasCompletedOperations));
        OnPropertyChanged(nameof(HasStatusMessage));
        ClearCompletedOperationsCommand.NotifyCanExecuteChanged();
        ClearStatusCommand.NotifyCanExecuteChanged();
        ClearMessagesCommand.NotifyCanExecuteChanged();
    }
    partial void OnCurrentPathChanged(string value)
    {
        AddressText = value;
        LeaveLocationSort();
        OnPropertyChanged(nameof(ShowsLocation));
        GitBranch = string.Empty;
        InvalidateSummary();
        RunInBackground(RefreshFreeSpaceAsync, "Free space");
        UpdateWatcher();
        NotifyAvailability();
    }
    partial void OnStatusMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasStatusMessage));
        ClearStatusCommand.NotifyCanExecuteChanged();
        ClearMessagesCommand.NotifyCanExecuteChanged();
    }
    public void SetSelectedItems(IEnumerable<FileSystemObject> items)
    {
        var snapshot = items.Distinct().ToArray();
        _suppressSelection = true;
        try
        {
            SelectedItems.Clear();
            foreach (var item in snapshot) SelectedItems.Add(item);
        }
        finally { _suppressSelection = false; }
        NotifySelection();
    }
    private void OnSelectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (!_suppressSelection) NotifySelection();
    }
    private void NotifySelection()
    {
        OnPropertyChanged(nameof(SelectedFile));
        OnPropertyChanged(nameof(SelectedDirectory));
        OnPropertyChanged(nameof(SelectedItemCount));
        InvalidateSummary();
        NotifyAvailability();
    }
    private void NotifyAvailability()
    {
        foreach (var property in new[] { nameof(IsBusy), nameof(CanGoBack), nameof(CanGoForward), nameof(CanGoUp),
            nameof(CanOperateOnSelection), nameof(CanRename), nameof(HasSingleSelection), nameof(CanPutBack), nameof(CanEmptyTrash), nameof(CanCreate), nameof(CanPaste), nameof(CanCancelSearch), nameof(CanUndo),
            nameof(CanRedo), nameof(ShowEmptyState), nameof(EmptyStateMessage), nameof(BusyMessage), nameof(ShowBusyMessage), nameof(CanCancelOperation) })
            OnPropertyChanged(property);
        NavigateToCommand.NotifyCanExecuteChanged();
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();
        UpCommand.NotifyCanExecuteChanged();
        RefreshCommand.NotifyCanExecuteChanged();
        CopyCommand.NotifyCanExecuteChanged();
        CutCommand.NotifyCanExecuteChanged();
        PasteCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        CreateFolderCommand.NotifyCanExecuteChanged();
        CancelSearchCommand.NotifyCanExecuteChanged();
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        CancelOperationCommand.NotifyCanExecuteChanged();
        ClearCompletedOperationsCommand.NotifyCanExecuteChanged();
        ClearStatusCommand.NotifyCanExecuteChanged();
        ClearMessagesCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    public Task NavigateToAsync(string path) => NavigateCoreAsync(path, 0, CancellationToken.None);
    public Task NavigateToAsync(string path, CancellationToken cancellationToken) =>
        NavigateCoreAsync(path, 0, cancellationToken);
    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private Task GoBackAsync() => NavigateCoreAsync(_history.PeekBack(), -1, CancellationToken.None);
    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private Task GoForwardAsync() => NavigateCoreAsync(_history.PeekForward(), 1, CancellationToken.None);
    [RelayCommand(CanExecute = nameof(CanGoUp))]
    private Task UpAsync() => NavigateCoreAsync(_fileSystemService.GetParentPath(CurrentPath), 0, CancellationToken.None);

    private async Task NavigateCoreAsync(string? path, int historyDirection, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var interrupted = _isRefreshing;
        if (interrupted) await StopBackgroundRefreshAsync();
        if (IsWorking) return;
        StopSearch();
        _searchService.ClearCache(CurrentPath);
        // Clear the previous folder's query before loading, never after an await:
        // text entered while loading belongs to the new search request.
        SetQuerySilently(string.Empty);
        IsWorking = true;
        try
        {
            var target = PathSafety.FullPath(path);
            AccessProblem? problem = null;
            List<FileSystemObject> loaded;
            try { loaded = await FetchAsync(target, cancellationToken); }
            catch (UnauthorizedAccessException ex)
            {
                Serilog.Log.Warning(ex, "No access to folder {Path}", target);
                problem = await Task.Run(() => DescribeAccess(target), cancellationToken);
                loaded = [];
            }
            var same = PathSafety.Comparer.Equals(target, CurrentPath);
            if (!same)
            {
                _unfiltered = Array.Empty<FileSystemObject>();
                _preferredSelection = null;
                IsFilterVisible = false;
            }
            IsShowingSearchResults = false;
            if (!same) ApplyView(target);
            await ReplaceFilesBatchedAsync(loaded, same ? null : Array.Empty<string>(), cancellationToken);
            // Commit history only after a successful load. Failed Back/Forward does not lose its entry.
            if (historyDirection < 0) _history.GoBack();
            else if (historyDirection > 0) _history.GoForward();
            else _history.NavigateTo(target);
            CurrentPath = target;
            AccessProblem = problem;
            _listing = loaded;
            _listingIsStale = false;
            _ = AnnotateAsync();
            StatusMessage = string.Empty;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            IsShowingSearchResults = false;
            ApplyView(CurrentPath);
            ReplaceFiles(_listing);
            return;
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Unable to open folder {Path}", path);
            _refreshPending |= interrupted;
            IsShowingSearchResults = false;
            ReplaceFiles(_listing);
            StatusMessage = $"Unable to open folder: {ex.Message}";
        }
        finally { IsWorking = false; NotifyAvailability(); }
        if (_refreshPending) await RefreshAsync();
        else await ResumeDeferredSearchAsync();
    }

    [RelayCommand(CanExecute = nameof(CanUseFolder))]
    private Task RefreshAsync() => RefreshCoreAsync(CancellationToken.None);

    public Task RefreshAsync(CancellationToken cancellationToken) => RefreshCoreAsync(cancellationToken);

    private async Task RefreshCoreAsync(CancellationToken cancellationToken)
    {
        if (_disposed || IsWorking || string.IsNullOrWhiteSpace(CurrentPath)) return;
        _refreshPending = false;
        _listingIsStale = false;
        StopSearch();
        _searchService.ClearCache(CurrentPath);
        if (!string.IsNullOrWhiteSpace(SearchQuery)) _deferredSearchGeneration = _searchGeneration;
        IsWorking = true;
        try
        {
            _listing = await FetchAsync(CurrentPath, cancellationToken);
            AccessProblem = null;
            IsShowingSearchResults = false;
            await ReplaceFilesBatchedAsync(_listing, _preferredSelection, cancellationToken);
            _preferredSelection = null;
            _ = AnnotateAsync();
            StatusMessage = string.Empty;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (UnauthorizedAccessException) when (AccessProblem is not null)
        {
            var path = CurrentPath;
            // Set again so that a screen reader hears the answer to Try Again.
            AccessProblem = null;
            AccessProblem = await Task.Run(() => DescribeAccess(path), cancellationToken);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Unable to refresh folder {Path}", CurrentPath);
            // A deleted/renamed/unreadable current directory must not leave stale
            // rows actionable. Probe parents by enumerating, not Directory.Exists:
            // existence does not imply the user can actually browse the folder.
            var recovered = await OpenNearestParentAsync(CurrentPath, cancellationToken);
            StatusMessage = $"Unable to refresh folder: {ex.Message}"
                + (recovered ? ". Opened the nearest accessible parent." : ". No accessible parent folder.");
        }
        finally { IsWorking = false; }
        if (_refreshPending) { await RefreshCoreAsync(cancellationToken); return; }
        RunInBackground(ResumeDeferredSearchAsync, "Resumed search");
    }

    /// <summary>Clears the pane, then opens the closest listable ancestor of <paramref name="path"/>.</summary>
    private async Task<bool> OpenNearestParentAsync(string path, CancellationToken cancellationToken)
    {
        IsShowingSearchResults = false;
        _listing.Clear();
        _preferredSelection = null;
        ReplaceFiles(_listing, Array.Empty<string>());
        var parent = _fileSystemService.GetParentPath(path);
        while (!string.IsNullOrWhiteSpace(parent))
        {
            try
            {
                var loaded = await FetchAsync(parent, cancellationToken);
                CurrentPath = parent;
                AccessProblem = null;
                _history.NavigateTo(parent);
                _listing = loaded;
                ApplyView(parent);
                ReplaceFiles(loaded, Array.Empty<string>());
                _ = AnnotateAsync();
                return true;
            }
            catch (Exception parentError) when (parentError is IOException or UnauthorizedAccessException)
            {
                parent = _fileSystemService.GetParentPath(parent);
            }
        }
        CurrentPath = string.Empty;
        AccessProblem = null;
        return false;
    }

    private static bool IsLexicalDescendant(string path, string parent) => PathSafety.FullPath(path).StartsWith(
        Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar,
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>Set by the pane that shows this folder. Returns false when it cannot edit the name in place.</summary>
    public Func<FileSystemObject, bool>? InlineRename { get; set; }

    /// <summary>The selection as the view orders it. The order it was selected in is arbitrary.</summary>
    public IReadOnlyList<FileSystemObject> SelectionInDisplayOrder()
    {
        var selected = SelectedItems.ToHashSet();
        return Files.Where(selected.Contains).OrderBy(item => item, new FoldersFirstComparer(SortColumn, SortDescending)).ToArray();
    }

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task CreateFolderAsync(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) { StatusMessage = "Enter a folder name using New Folder."; return; }
        var parent = CurrentPath;
        try { await CreateFolderInAsync(parent, name); StatusMessage = $"Created {name}"; }
        catch (Exception ex) { StatusMessage = $"Could not create folder: {ex.Message}"; }
    }
    [RelayCommand(CanExecute = nameof(CanRename))]
    private async Task RenameAsync(string? name)
    {
        var source = SelectedFile?.Path;
        if (source == null || string.IsNullOrWhiteSpace(name)) { StatusMessage = "Enter a new name using Rename."; return; }
        try { await RenameItemAsync(source, name); StatusMessage = $"Renamed to {name}"; }
        catch (Exception ex) { StatusMessage = $"Rename failed: {ex.Message}"; }
    }
    /// <summary>Raised when an item was selected by the program and should be scrolled into view.</summary>
    public event EventHandler<FileSystemObject>? ItemRevealed;

    /// <summary>Opens the folder that contains <paramref name="path"/> and selects the item.</summary>
    public async Task<bool> ShowInEnclosingFolderAsync(string path)
    {
        var target = PathSafety.FullPath(path);
        if (Path.GetDirectoryName(target) is not { } folder) return false;
        await NavigateToAsync(folder);
        if (!PathSafety.Comparer.Equals(CurrentPath, folder)) return false;
        IsFilterVisible = false;
        if (Files.FirstOrDefault(file => PathSafety.Comparer.Equals(file.Path, target)) is not { } item)
        {
            if (StatusMessage.Length == 0) StatusMessage = $"“{Path.GetFileName(target)}” is no longer in this folder or is hidden.";
            return false;
        }
        SetSelectedItems([item]);
        ItemRevealed?.Invoke(this, item);
        return true;
    }

    private async Task<List<FileSystemObject>> FetchAsync(string path, CancellationToken cancellationToken)
    {
        if (_trash?.IsTrash(path) == true) return await FetchTrashAsync(cancellationToken);
        var items = await FetchFolderAsync(path, cancellationToken);
        return _trash?.IsInTrash(path) == true ? ShowOriginalLocations(items) : items;
    }
    private async Task<List<FileSystemObject>> FetchFolderAsync(string path, CancellationToken cancellationToken)
        => (await _fileSystemService.GetFileSystemObjectsAsync(path, cancellationToken))
            .OfType<FileSystemObject>().ToList();
    [RelayCommand]
    public void ToggleShowDotFiles() => ShowDotFiles = !ShowDotFiles;

    private bool IsShown(FileSystemObject item) => (ShowDotFiles || (!item.IsHidden && !item.Name.StartsWith('.')))
        && MatchesFilter(item);

    private void ReplaceFiles(IEnumerable<FileSystemObject> items, IEnumerable<string>? selectedPaths = null)
    {
        var keep = new HashSet<string>(selectedPaths ?? SelectedItems.Select(x => x.Path), PathSafety.Comparer);
        SetUnfiltered(items as IReadOnlyCollection<FileSystemObject> ?? items.ToList());
        var visible = _unfiltered.Where(IsShown);
        Files = new ObservableCollection<FileSystemObject>(visible);
        SetSelectedItems(Files.Where(x => keep.Contains(x.Path)));
        RunInBackground(UpdateClipboardAsync, "Clipboard refresh");
    }

    /// <summary>Populate the pane in bounded batches so very large folders stay responsive.</summary>
    private async Task ReplaceFilesBatchedAsync(IEnumerable<FileSystemObject> items,
        IEnumerable<string>? selectedPaths = null, CancellationToken cancellationToken = default)
    {
        var source = items as ICollection<FileSystemObject> ?? items.ToList();
        if (source.Count <= FileBatchSize || Avalonia.Application.Current is null || !Dispatcher.UIThread.CheckAccess())
        {
            ReplaceFiles(source, selectedPaths);
            return;
        }

        var keep = new HashSet<string>(selectedPaths ?? SelectedItems.Select(x => x.Path), PathSafety.Comparer);
        SetUnfiltered(source.ToList());
        var visible = _unfiltered.Where(IsShown).ToList();
        var collection = new ObservableCollection<FileSystemObject>();
        Files = collection;
        for (var i = 0; i < visible.Count; i += FileBatchSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var end = Math.Min(i + FileBatchSize, visible.Count);
            for (var j = i; j < end; j++) collection.Add(visible[j]);
            await Task.Yield();
            // Typing in the filter while the rest loads has already replaced this list with a complete one.
            if (!ReferenceEquals(Files, collection)) return;
        }
        SetSelectedItems(collection.Where(x => keep.Contains(x.Path)));
        RunInBackground(UpdateClipboardAsync, "Clipboard refresh");
    }

    private void RunInBackground(Func<Task> action, string context)
    {
        _ = ObserveAsync();
        async Task ObserveAsync()
        {
            try { await action(); }
            catch (Exception ex) { Serilog.Log.Error(ex, "{Context} failed", context); }
        }
    }
}
