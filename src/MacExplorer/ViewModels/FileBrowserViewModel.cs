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
    private CancellationTokenSource? _searchCts;
    private long _searchGeneration;
    private long? _deferredSearchGeneration;
    private long _clipboardGeneration;
    private CancellationTokenSource? _operationCancellation;
    private FileSystemWatcher? _watcher;
    private bool _listingIsStale;
    private System.Threading.Timer? _watchDebounce;
    private readonly object _watchGate = new();
    private readonly Queue<(string Mount, string? Message)> _removedVolumes = new();
    private readonly HashSet<string> _releasedVolumes = new(PathSafety.Comparer);
    // Paths of the running file operation; empty while they are unknown, null when only loading or idle.
    private string[]? _operationPaths;
    private bool _copying;
    private bool _operationFailed;
    private string? _watchedPath;
    private bool _liveRefreshEnabled;
    private bool _disposed;
    private const int FileBatchSize = 500;
    private bool _suppressQuery;
    private bool _suppressSelection;
    private bool _hasClipboard;
    private bool _refreshPending;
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

    public ObservableCollection<FileOperationActivityViewModel> OperationHistory { get; } = new();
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
    public bool ShowEmptyState => !IsBusy && IsEmpty && AccessProblem is null;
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
    public bool ShowBusyMessage => (IsSearching && !HasPartialResults) || (IsWorking && !HasRunningOperation);
    /// <summary>The running search has already shown matches.</summary>
    public bool HasPartialResults
    {
        get;
        private set { if (SetProperty(ref field, value)) OnPropertyChanged(nameof(ShowBusyMessage)); }
    }
    public bool IsBusy => IsWorking || IsSearching;
    public bool HasRunningOperation
    {
        get;
        private set
        {
            if (value) _operationFailed = false;
            if (SetProperty(ref field, value)) OnPropertyChanged(nameof(ShowBusyMessage));
        }
    }
    public bool IsCopying => HasRunningOperation && _copying;
    public bool CanGoBack => !IsBusy && _history.CanGoBack;
    public bool CanGoForward => !IsBusy && _history.CanGoForward;
    public bool CanGoUp => !IsBusy && !string.IsNullOrWhiteSpace(CurrentPath) && _fileSystemService.GetParentPath(CurrentPath) != null;
    public bool CanOperateOnSelection => !IsBusy && SelectedItems.Count > 0;
    public bool CanRename => HasSingleSelection && !IsInTrash;
    public bool CanPaste => !IsBusy && _hasClipboard && !IsInTrash && !string.IsNullOrWhiteSpace(CurrentPath);
    public bool CanCancelSearch => IsSearching || !string.IsNullOrWhiteSpace(SearchQuery);
    public bool CanCancelOperation => _operationCancellation is { IsCancellationRequested: false };
    public bool CanUndo => !IsBusy && _undoRedoService.CanUndo;
    public bool CanRedo => !IsBusy && _undoRedoService.CanRedo;
    private bool CanNavigate => !IsBusy;
    public bool CanCreate => CanUseFolder && !IsInTrash;
    private bool CanUseFolder => !IsBusy && !string.IsNullOrWhiteSpace(CurrentPath);
    public event EventHandler<FileOperationCompletedEventArgs>? FileOperationCompleted;

    public FileBrowserViewModel(IFileSystemService fileSystemService, IClipboardService clipboardService,
        ISearchService searchService, IUndoRedoService undoRedoService, ItemAnnotationService? annotations = null, TrashService? trash = null)
    {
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
        StopWatcher();
        StopSearch();
        _operationCancellation?.Cancel();
        _operationCancellation?.Dispose();
        _operationCancellation = null;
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
        if (!value) _operationPaths = null;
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
    private void OnOperationHistoryChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(VisibleOperations));
        OnPropertyChanged(nameof(HasVisibleOperations));
        OnPropertyChanged(nameof(HasOperationHistory));
        OnPropertyChanged(nameof(HasCompletedOperations));
        ClearCompletedOperationsCommand.NotifyCanExecuteChanged();
        ClearMessagesCommand.NotifyCanExecuteChanged();
    }
    partial void OnSearchQueryChanged(string value)
    {
        if (_suppressQuery) return;
        _ = StartSearchAsync(value, true);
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

    [RelayCommand(CanExecute = nameof(CanCancelOperation))]
    private void CancelOperation()
    {
        _operationCancellation?.Cancel();
        foreach (var operation in OperationHistory.Where(item => item.IsActive))
        {
            operation.Status = "Cancelling";
            operation.Details = "Cancellation will take effect at the next safe item boundary.";
            operation.CanCancel = false;
        }
        NotifyAvailability();
    }

    public async Task<bool> StopOperationAsync()
    {
        if (!HasRunningOperation) return true;
        var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(HasRunningOperation) && !HasRunningOperation) finished.TrySetResult(!_operationFailed);
        }
        PropertyChanged += OnChanged;
        try
        {
            CancelOperation();
            return await finished.Task;
        }
        finally { PropertyChanged -= OnChanged; }
    }

    private (FileOperationActivityViewModel Activity, CancellationToken Token) BeginOperation(string title, bool copying = false)
    {
        if (_operationCancellation is not null)
            throw new InvalidOperationException("Another file operation is already active.");
        _copying = copying;
        _operationCancellation = new CancellationTokenSource();
        var activity = new FileOperationActivityViewModel
        {
            Title = title,
            Status = "Starting",
            IsActive = true,
            IsIndeterminate = true,
            CanCancel = true,
            CanDismiss = false,
            CancelCommand = CancelOperationCommand
        };
        activity.DismissCommand = new RelayCommand(() => DismissOperation(activity));
        OperationHistory.Insert(0, activity);
        while (OperationHistory.Count > 10) OperationHistory.RemoveAt(OperationHistory.Count - 1);
        OnPropertyChanged(nameof(VisibleOperations));
        OnPropertyChanged(nameof(HasVisibleOperations));
        OnPropertyChanged(nameof(HasOperationHistory));
        OnPropertyChanged(nameof(HasCompletedOperations));
        ClearCompletedOperationsCommand.NotifyCanExecuteChanged();
        NotifyAvailability();
        return (activity, _operationCancellation.Token);
    }

    private void UpdateOperation(FileOperationActivityViewModel activity, int processed, int total, string details)
    {
        activity.Progress = total == 0 ? 100 : Math.Clamp(processed * 100d / total, 0, 100);
        activity.IsIndeterminate = false;
        activity.Status = $"{processed} of {total} items";
        activity.Details = details;
    }

    private static void UpdateOperation(FileOperationActivityViewModel activity, ByteProgress bytes, string details)
    {
        activity.IsIndeterminate = bytes.Fraction is null;
        activity.Progress = (bytes.Fraction ?? 0) * 100;
        activity.Status = bytes.Percent;
        activity.Details = $"{details} {bytes.Text}";
    }

    private void FinishOperation(FileOperationActivityViewModel activity, string status, string details)
    {
        activity.Status = status;
        activity.Details = details;
        activity.IsActive = false;
        activity.IsIndeterminate = false;
        activity.CanCancel = false;
        activity.CanDismiss = true;
        _operationCancellation?.Dispose();
        _operationCancellation = null;
        OnPropertyChanged(nameof(VisibleOperations));
        OnPropertyChanged(nameof(HasVisibleOperations));
        OnPropertyChanged(nameof(HasOperationHistory));
        OnPropertyChanged(nameof(HasCompletedOperations));
        ClearCompletedOperationsCommand.NotifyCanExecuteChanged();
        NotifyAvailability();
    }

    [RelayCommand]
    public void DismissOperation(FileOperationActivityViewModel? activity)
    {
        if (activity is null || activity.IsActive) return;
        OperationHistory.Remove(activity);
        if (OperationHistory.Count == 0 || !OperationHistory.Any(op => op.IsActive))
        {
            StatusMessage = string.Empty;
        }
        OnPropertyChanged(nameof(VisibleOperations));
        OnPropertyChanged(nameof(HasVisibleOperations));
        OnPropertyChanged(nameof(HasOperationHistory));
        OnPropertyChanged(nameof(HasCompletedOperations));
        ClearCompletedOperationsCommand.NotifyCanExecuteChanged();
        NotifyAvailability();
    }

    [RelayCommand(CanExecute = nameof(HasCompletedOperations))]
    public void ClearCompletedOperations()
    {
        var completed = OperationHistory.Where(op => !op.IsActive).ToList();
        foreach (var op in completed)
        {
            OperationHistory.Remove(op);
        }
        if (OperationHistory.Count == 0 || !OperationHistory.Any(op => op.IsActive))
        {
            StatusMessage = string.Empty;
        }
        OnPropertyChanged(nameof(VisibleOperations));
        OnPropertyChanged(nameof(HasVisibleOperations));
        OnPropertyChanged(nameof(HasOperationHistory));
        OnPropertyChanged(nameof(HasCompletedOperations));
        ClearCompletedOperationsCommand.NotifyCanExecuteChanged();
        NotifyAvailability();
    }

    [RelayCommand(CanExecute = nameof(HasStatusMessage))]
    public void ClearStatus()
    {
        StatusMessage = string.Empty;
    }

    /// <summary>Dismisses the status text and all completed operation cards; active operations keep running.</summary>
    [RelayCommand(CanExecute = nameof(HasDismissibleMessages))]
    public void ClearMessages()
    {
        ClearCompletedOperations();
        StatusMessage = string.Empty;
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
        if (IsWorking || string.IsNullOrWhiteSpace(path)) return;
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

    /// <summary>Leaves an ejected volume, now or as soon as the pane finishes its current work.</summary>
    internal Task LeaveRemovedVolumeAsync(string mountPath, string? message = null)
    {
        _removedVolumes.Enqueue((PathSafety.FullPath(mountPath), message));
        return LeaveRemovedVolumesAsync();
    }

    private async Task LeaveRemovedVolumesAsync()
    {
        while (!_disposed && !IsWorking && _removedVolumes.TryDequeue(out var removed))
        {
            var (mount, message) = removed;
            if (!IsOnVolume(mount)) continue;
            _refreshPending = false;
            StopSearch();
            _searchService.ClearCache(CurrentPath);
            SetQuerySilently(string.Empty);
            IsWorking = true;
            // Start above the mount: an empty mount directory can linger and would list successfully.
            try { await OpenNearestParentAsync(mount, CancellationToken.None); }
            finally { IsWorking = false; }
            if (_refreshPending) await RefreshCoreAsync(CancellationToken.None);
            var name = Path.GetFileName(mount) is { Length: > 0 } segment ? segment : mount;
            StatusMessage = message ?? $"The drive \"{name}\" is no longer available."
                + (string.IsNullOrWhiteSpace(CurrentPath) ? " No accessible parent folder." : " Opened the nearest accessible parent.");
            await ResumeDeferredSearchAsync();
        }
    }

    private bool IsOnVolume(string root) => !string.IsNullOrWhiteSpace(CurrentPath)
        && (PathSafety.Comparer.Equals(CurrentPath, root) || IsLexicalDescendant(CurrentPath, root));

    /// <summary>Whether a file operation reads or writes below <paramref name="root"/>, or replaces one of its parents.</summary>
    internal bool IsOperatingOn(string root) => _operationPaths is { } paths && (paths.Length == 0 || Overlaps(paths, root));

    internal static bool Overlaps(IEnumerable<string> paths, string root) => paths.Any(path =>
        PathSafety.Comparer.Equals(PathSafety.FullPath(path), root) || IsLexicalDescendant(path, root) || IsLexicalDescendant(root, path));

    /// <summary>Stops this pane's own reads of a volume that is about to be ejected, until <see cref="ResumeWatching"/>.</summary>
    internal void ReleaseVolume(string root)
    {
        _releasedVolumes.Add(root);
        if (IsSearching && Overlaps([CurrentPath], root)) ClearSearch();
        if (IsShowingReleasedVolume) _annotationCts?.Cancel();
        UpdateWatcher();
    }

    internal bool IsWatching => _watcher is not null;
    internal void ResumeWatching(string root)
    {
        var wasPaused = IsShowingReleasedVolume;
        if (!_releasedVolumes.Remove(root)) return;
        UpdateWatcher();
        if (wasPaused && Directory.Exists(CurrentPath)) _ = AnnotateAsync();
    }

    private Task ResumeDeferredSearchAsync()
    {
        var generation = _deferredSearchGeneration;
        _deferredSearchGeneration = null;
        // Query edits replace this request; cancellation invalidates it. Never
        // resurrect a query captured before an asynchronous directory load.
        return generation == _searchGeneration && !string.IsNullOrWhiteSpace(SearchQuery)
            ? StartSearchAsync(SearchQuery, false) : Task.CompletedTask;
    }

    public async Task RefreshIfAffectedAsync(IReadOnlyCollection<string> dirs)
    {
        var affected = dirs.ToArray();
        if (string.IsNullOrWhiteSpace(CurrentPath)) return;
        // A mutation in an ancestor may have removed/renamed our current folder.
        // Search results can also include descendants of the current folder.
        if (affected.Any(x => PathSafety.Comparer.Equals(PathSafety.FullPath(x), CurrentPath)
            || IsLexicalDescendant(CurrentPath, PathSafety.FullPath(x))
            || (!string.IsNullOrWhiteSpace(SearchQuery) && IsLexicalDescendant(x, CurrentPath)))
            || (IsTrash && affected.Any(_trash!.IsInTrash)))
        {
            if (IsWorking) { _refreshPending = true; return; }
            await RefreshAsync();
        }
    }
    private static bool IsLexicalDescendant(string path, string parent) => PathSafety.FullPath(path).StartsWith(
        Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar,
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>Move selected items to the operating system Trash.</summary>
    public async Task DeleteItemsAsync(IReadOnlyList<string> paths)
    {
        var targets = paths.Select(PathSafety.FullPath).Distinct(PathSafety.Comparer).ToArray();
        if (targets.Length == 0) throw new ArgumentException("Select items to delete.", nameof(paths));
        foreach (var target in targets) PathSafety.EnsureNotRoot(target);
        var (activity, token) = BeginOperation("Move to Trash");
        var processed = 0;
        var undo = new List<UndoableOperation>();
        try
        {
            await MutateAsync(targets.Select(x => Path.GetDirectoryName(x)!).ToArray(), () => RecordAfterAsync(undo, async () =>
            {
                foreach (var target in targets)
                {
                    token.ThrowIfCancellationRequested();
                    var trashedPath = await _fileSystemService.MoveToTrashAsync(target);
                    if (!string.IsNullOrWhiteSpace(trashedPath))
                        undo.Add(new UndoableOperation
                        {
                            OperationType = "trash",
                            SourcePath = target,
                            DestinationPath = trashedPath,
                            Timestamp = DateTime.UtcNow
                        });
                    processed++;
                    UpdateOperation(activity, processed, targets.Length,
                        string.IsNullOrWhiteSpace(trashedPath)
                            ? "Moved to system Trash; undo is unavailable on this platform."
                            : $"Moved {Path.GetFileName(target)} to Trash.");
                }
            }));
            FinishOperation(activity, "Completed", $"{processed} item(s) moved to Trash.");
            StatusMessage = $"Moved {processed} item(s) to Trash";
        }
        catch (OperationCanceledException)
        {
            FinishOperation(activity, "Cancelled", $"{processed} item(s) were moved to Trash before cancellation.");
            StatusMessage = $"Cancelled after moving {processed} item(s) to Trash";
        }
        catch (Exception ex)
        {
            FinishOperation(activity, "Failed", $"{processed} item(s) moved before failure: {ex.Message}");
            throw;
        }
    }

    public async Task DeleteItemsPermanentlyAsync(IReadOnlyList<string> paths)
    {
        var targets = paths.Select(PathSafety.FullPath).Distinct(PathSafety.Comparer).ToArray();
        if (targets.Length == 0) throw new ArgumentException("Select items to delete.", nameof(paths));
        foreach (var target in targets) PathSafety.EnsureNotRoot(target);
        var (activity, token) = BeginOperation("Permanently delete");
        var processed = 0;
        try
        {
            await MutateAsync(targets.Select(x => Path.GetDirectoryName(x)!).ToArray(), async () =>
            {
                foreach (var target in targets)
                {
                    token.ThrowIfCancellationRequested();
                    await _fileSystemService.DeleteAsync(target, permanently: true);
                    processed++;
                    UpdateOperation(activity, processed, targets.Length, $"Deleted {Path.GetFileName(target)}.");
                }
            });
            FinishOperation(activity, "Completed", $"{processed} item(s) permanently deleted.");
            StatusMessage = $"Permanently deleted {processed} item(s)";
        }
        catch (OperationCanceledException)
        {
            FinishOperation(activity, "Cancelled", $"{processed} item(s) were permanently deleted before cancellation.");
            StatusMessage = $"Cancelled after permanently deleting {processed} item(s)";
        }
        catch (Exception ex)
        {
            FinishOperation(activity, "Failed", $"{processed} item(s) deleted before failure: {ex.Message}");
            throw;
        }
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task UndoAsync()
    {
        var succeeded = false;
        _operationPaths = [];
        IsWorking = true;
        HasRunningOperation = true;
        try { await _undoRedoService.UndoAsync(); succeeded = true; StatusMessage = "Operation undone"; }
        catch (Exception ex) { _operationPaths = null; _operationFailed = true; HasRunningOperation = false; StatusMessage = $"Undo failed: {ex.Message}"; await NotifyOperationFailureAsync("Undo failed", StatusMessage); }
        finally { IsWorking = false; }
        await RefreshAfterHistoryAsync(succeeded);
    }

    /// <summary>A failed undo or redo may still have changed some items; show them, but keep the error message.</summary>
    private async Task RefreshAfterHistoryAsync(bool succeeded)
    {
        var message = StatusMessage;
        try { if (succeeded || _refreshPending) await RefreshAsync(); }
        finally { HasRunningOperation = false; }
        if (StatusMessage.Length == 0) StatusMessage = message;
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private async Task RedoAsync()
    {
        var succeeded = false;
        _operationPaths = [];
        IsWorking = true;
        HasRunningOperation = true;
        try { await _undoRedoService.RedoAsync(); succeeded = true; StatusMessage = "Operation redone"; }
        catch (Exception ex) { _operationPaths = null; _operationFailed = true; HasRunningOperation = false; StatusMessage = $"Redo failed: {ex.Message}"; await NotifyOperationFailureAsync("Redo failed", StatusMessage); }
        finally { IsWorking = false; }
        await RefreshAfterHistoryAsync(succeeded);
    }

    private void OnUndoRedoOperationApplied(object? sender, FileOperationCompletedEventArgs args)
    {
        if (args.AffectedDirectories.Count == 0)
        {
            NotifyAvailability();
            return;
        }

        if (Avalonia.Application.Current == null || Dispatcher.UIThread.CheckAccess())
            RunInBackground(() => RefreshIfAffectedAsync(args.AffectedDirectories), "Undo/redo refresh");
        else
            Dispatcher.UIThread.Post(() => RunInBackground(() => RefreshIfAffectedAsync(args.AffectedDirectories), "Undo/redo refresh"));
    }

    /// <summary>Set by the pane that shows this folder. Returns false when it cannot edit the name in place.</summary>
    public Func<FileSystemObject, bool>? InlineRename { get; set; }

    public Task RenameItemAsync(string sourcePath, string newName, bool select = true)
    {
        var source = PathSafety.FullPath(sourcePath);
        PathSafety.EnsureNotRoot(source);
        PathSafety.ValidateName(newName);
        var parent = Path.GetDirectoryName(source)!;
        EnsureNotInTrash(parent);
        var target = Path.Combine(parent, newName);
        return MutateAsync(new[] { parent }, async () =>
        {
            await _fileSystemService.RenameAsync(source, newName);
            await _undoRedoService.RecordOperationAsync(new UndoableOperation
            {
                OperationType = "rename", SourcePath = source, DestinationPath = target, Timestamp = DateTime.UtcNow
            });
        }, select ? new[] { target } : null);
    }
    public Task CreateFolderInAsync(string parentPath, string name)
    {
        var parent = PathSafety.FullPath(parentPath);
        PathSafety.ValidateName(name);
        EnsureNotInTrash(parent);
        var target = Path.Combine(parent, name);
        return MutateAsync(new[] { parent }, async () =>
        {
            await _fileSystemService.CreateFolderAsync(parent, name);
            await _undoRedoService.RecordOperationAsync(new UndoableOperation
            {
                OperationType = "createfolder", DestinationPath = target, Timestamp = DateTime.UtcNow
            });
        }, new[] { target });
    }
    public Task CreateFileInAsync(string parentPath, string name)
    {
        var parent = PathSafety.FullPath(parentPath);
        PathSafety.ValidateName(name);
        EnsureNotInTrash(parent);
        var target = Path.Combine(parent, name);
        return MutateAsync(new[] { parent }, async () =>
        {
            await _fileSystemService.CreateFileAsync(target);
            await _undoRedoService.RecordOperationAsync(new UndoableOperation
            {
                OperationType = "createfile", DestinationPath = target, Timestamp = DateTime.UtcNow
            });
        }, new[] { target });
    }

    public Task RenameItemsAsync(IReadOnlyList<BatchRenameItem> plan)
    {
        var steps = new List<UndoableOperation>();
        return MutateAsync(plan.Select(item => Path.GetDirectoryName(item.Path)!).Distinct(PathSafety.Comparer).ToArray(),
            () => RecordAfterAsync(steps, () => BatchRename.ApplyAsync(_fileSystemService, plan, steps)),
            plan.Select(item => Path.Combine(Path.GetDirectoryName(item.Path)!, item.NewName)).ToArray());
    }

    /// <summary>Copy each item next to itself, as one step even when search results come from several folders.</summary>
    public Task DuplicateAsync(IReadOnlyList<string> paths) => TransferAsync(paths, source => Path.GetDirectoryName(source)!, copy: true);

    /// <summary>The selection as the view orders it. The order it was selected in is arbitrary.</summary>
    public IReadOnlyList<FileSystemObject> SelectionInDisplayOrder()
    {
        var selected = SelectedItems.ToHashSet();
        return Files.Where(selected.Contains).OrderBy(item => item, new FoldersFirstComparer(SortColumn, SortDescending)).ToArray();
    }

    /// <summary>Record whatever completed as one undo step, even when the work fails or is cancelled part-way.</summary>
    private async Task RecordAfterAsync(List<UndoableOperation> completed, Func<Task> work)
    {
        try { await work(); }
        finally { await _undoRedoService.RecordOperationsAsync(completed); }
    }

    private Task<PasteConflictDecision?> ResolveConflictAsync(PasteConflict conflict, CancellationToken cancellationToken)
    {
        if (_dialogs is not { } dialogs) return Task.FromResult<PasteConflictDecision?>(null);
        return Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess()
            ? dialogs.ResolveConflictAsync(conflict, cancellationToken)
            : Dispatcher.UIThread.InvokeAsync(() => dialogs.ResolveConflictAsync(conflict, cancellationToken));
    }

    private async Task MutateAsync(string[] affected, Func<Task> operation, string[]? select = null)
    {
        if (IsBusy) throw new InvalidOperationException("This pane is busy. Try again when it finishes.");
        _operationPaths = affected;
        HasRunningOperation = true;
        IsWorking = true;
        try
        {
            await operation();
            _preferredSelection = select;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _operationFailed = true;
            throw;
        }
        finally
        {
            IsWorking = false;
            // Even a failed bulk mutation may have changed some targets. Never overwrite its thrown error.
            try
            {
                await RefreshIfAffectedAsync(affected);
                AnnounceOperation(affected);
            }
            finally { HasRunningOperation = false; }
        }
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
    [RelayCommand(CanExecute = nameof(CanOperateOnSelection))]
    private async Task CopyAsync()
    {
        var paths = SelectedItems.Select(x => x.Path).ToArray();
        try { await _clipboardService.CopyAsync(paths); StatusMessage = $"Copied {paths.Length} items"; }
        catch (Exception ex)
        {
            StatusMessage = $"Copy failed: {ex.Message}";
            await NotifyOperationFailureAsync("Copy failed", StatusMessage);
        }
    }
    [RelayCommand(CanExecute = nameof(CanOperateOnSelection))]
    private async Task CutAsync()
    {
        var paths = SelectedItems.Select(x => x.Path).ToArray();
        try { await _clipboardService.CutAsync(paths); StatusMessage = $"Cut {paths.Length} items"; }
        catch (Exception ex)
        {
            StatusMessage = $"Cut failed: {ex.Message}";
            await NotifyOperationFailureAsync("Cut failed", StatusMessage);
        }
    }
    [RelayCommand(CanExecute = nameof(CanPaste))]
    private async Task PasteAsync()
    {
        var destination = CurrentPath;
        var affected = new HashSet<string>(PathSafety.Comparer);
        var (activity, token) = BeginOperation("Paste", _clipboardService.GetClipboardOperation() != ClipboardOperation.Cut);
        void EndOperation()
        {
            if (!HasRunningOperation) return;
            if (affected.Count > 0) AnnounceOperation(affected);
            HasRunningOperation = false;
        }
        _operationPaths = [];
        HasRunningOperation = true;
        IsWorking = true;
        try
        {
            var clipboardPaths = (await _clipboardService.GetClipboardPathsAsync()).ToArray();
            _operationPaths = [.. clipboardPaths, destination];
            var lastProgressTime = DateTime.MinValue;
            var progress = new Progress<PasteProgressEventArgs>(args =>
            {
                var now = DateTime.UtcNow;
                var isFinal = args.CompletedCount >= args.TotalCount;
                if (!isFinal && (now - lastProgressTime).TotalMilliseconds < 40) return;
                lastProgressTime = now;

                void Update()
                {
                    if (!activity.IsActive) return;
                    var operation = args.Operation == ClipboardOperation.Cut ? "Moving" : "Copying";
                    var details = $"{operation} {Path.GetFileName(args.SourcePath)}.";
                    if (args.Bytes is { } bytes) UpdateOperation(activity, bytes, details);
                    else UpdateOperation(activity, args.CompletedCount, args.TotalCount, details);
                }
                if (Dispatcher.UIThread.CheckAccess()) Update();
                else Dispatcher.UIThread.Post(Update);
            });
            PasteResult result;
            if (_dialogs is not null)
            {
                var op = _clipboardService.GetClipboardOperation();
                var opVerb = op == ClipboardOperation.Cut ? "Moving" : "Copying";
                var title = clipboardPaths.Length switch
                {
                    1 => $"{opVerb} “{Path.GetFileName(clipboardPaths[0])}”…",
                    > 1 => $"{opVerb} {clipboardPaths.Length} items…",
                    _ => $"{opVerb} items…"
                };
                result = await _dialogs.ShowOperationProgressAsync(title, async (dlgProgress, dlgToken) =>
                {
                    using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(token, dlgToken);
                    var combinedProgress = new Progress<PasteProgressEventArgs>(args =>
                    {
                        ((IProgress<PasteProgressEventArgs>)progress).Report(args);
                        dlgProgress.Report(args);
                    });
                    // Await here: disposing the linked source early would disconnect the dialog's Cancel button.
                    return await _clipboardService.PasteAsync(destination, linkedCts.Token, combinedProgress, ResolveConflictAsync);
                });
            }
            else
            {
                result = await _clipboardService.PasteAsync(destination, token, progress);
            }
            var successes = result.Items.Where(x => x.Status == PasteItemStatus.Succeeded).ToArray();
            var partial = result.Items.FirstOrDefault(x => x.IsPartial);
            var created = partial is null ? successes : [.. successes, partial];
            foreach (var item in created)
            {
                affected.Add(Path.GetDirectoryName(item.DestinationPath)!);
                if (item.Operation == ClipboardOperation.Cut) affected.Add(Path.GetDirectoryName(item.SourcePath)!);
            }
            await _undoRedoService.RecordOperationsAsync(created.SelectMany(item => FileTransfer.UndoSteps(item.SourcePath,
                item.Transfer ?? new FileTransferResult(item.DestinationPath, ReplacedTrashPath: item.ReplacedTrashPath),
                item.Operation != ClipboardOperation.Cut)).ToArray());
            // A failed directory copy may leave a partial target. A failed source
            // removal after a cross-volume copy may also have changed the source.
            foreach (var item in result.Items.Where(x => x.Status == PasteItemStatus.Failed))
            {
                affected.Add(destination);
                if (item.Operation == ClipboardOperation.Cut) affected.Add(Path.GetDirectoryName(item.SourcePath)!);
            }
            _preferredSelection = created.Select(x => x.DestinationPath).ToArray();
            IsWorking = false;
            await RefreshIfAffectedAsync(affected);
            var failures = result.Items.Where(x => x.Status == PasteItemStatus.Failed).ToArray();
            var skipped = result.Items.Count(x => x.Status == PasteItemStatus.Skipped);
            var completed = result.Items.Count;
            var operationDetails = $"{successes.Length} succeeded; {skipped} skipped; {failures.Length} failed.";
            var partialNote = partial is null ? "" : $" “{Path.GetFileName(partial.DestinationPath)}” was copied in part.";
            operationDetails += partialNote;
            if (failures.Length > 0) operationDetails += $" {failures[0].Error}";
            if (result.ClipboardSyncError is not null) operationDetails += $" Clipboard update failed: {result.ClipboardSyncError}";
            UpdateOperation(activity, completed, completed, operationDetails);
            FinishOperation(activity,
                result.IsCancelled ? "Cancelled" : failures.Length > 0 ? "Completed with errors" : "Completed",
                operationDetails);
            var collision = successes.FirstOrDefault(item =>
                !PathSafety.Comparer.Equals(Path.GetFileName(item.SourcePath), Path.GetFileName(item.DestinationPath)));
            StatusMessage = $"Pasted {successes.Length}; skipped {skipped}; failed {failures.Length}"
                + (collision is null ? "" : $"; kept existing items and created {Path.GetFileName(collision.DestinationPath)}")
                + (result.ClipboardSyncError is null ? "" : $"; clipboard update failed: {result.ClipboardSyncError}")
                + (result.IsCancelled ? "; cancelled" + (partial is null ? "" : "." + partialNote) : "") + (failures.Length > 0 ? $". {failures[0].Error}" : "");
            _operationFailed = failures.Length > 0;
            EndOperation();
            if (failures.Length > 0)
                await NotifyOperationFailureAsync("Paste failed",
                    $"{failures.Length} item(s) could not be pasted. {failures[0].Error}");
        }
        catch (Exception ex)
        {
            _operationPaths = null;
            FinishOperation(activity, "Failed", ex.Message);
            StatusMessage = $"Paste failed: {ex.Message}";
            _operationFailed = true;
            EndOperation();
            await NotifyOperationFailureAsync("Paste failed", StatusMessage);
        }
        finally
        {
            IsWorking = false;
            EndOperation();
            await UpdateClipboardAsync();
        }
    }

    private void AnnounceOperation(IEnumerable<string> affected)
    {
        if (FileOperationCompleted is not { } handlers) return;
        var args = new FileOperationCompletedEventArgs(affected);
        foreach (EventHandler<FileOperationCompletedEventArgs> handler in handlers.GetInvocationList())
        {
            try { handler(this, args); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"File operation observer failed: {ex}"); }
        }
    }

    private async Task NotifyOperationFailureAsync(string title, string message)
    {
        if (_dialogs is null) return;
        try { await _dialogs.ShowMessageAsync(title, message); }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Unable to show file operation error dialog");
            StatusMessage = $"{message} (Unable to show error dialog: {ex.Message})";
        }
    }

    private void OnClipboardChanged(object? sender, EventArgs args)
    {
        if (Avalonia.Application.Current == null || Dispatcher.UIThread.CheckAccess()) RunInBackground(UpdateClipboardAsync, "Clipboard refresh");
        else Dispatcher.UIThread.Post(() => RunInBackground(UpdateClipboardAsync, "Clipboard refresh"));
    }
    private async Task UpdateClipboardAsync()
    {
        var generation = ++_clipboardGeneration;
        try
        {
            var paths = (await _clipboardService.GetClipboardPathsAsync()).ToArray();
            var cut = _clipboardService.GetClipboardOperation() == ClipboardOperation.Cut;
            if (generation != _clipboardGeneration) return;
            _hasClipboard = paths.Length > 0;
            var selected = new HashSet<string>(paths, PathSafety.Comparer);
            foreach (var item in Files.Concat(_listing).Distinct()) item.IsCut = cut && selected.Contains(item.Path);
            NotifyAvailability();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Clipboard unavailable");
            _hasClipboard = false;
            NotifyAvailability();
            StatusMessage = $"Clipboard unavailable: {ex.Message}";
        }
    }

    public Task RefreshClipboardAvailabilityAsync() => UpdateClipboardAsync();

    [RelayCommand]
    private Task SearchAsync() => StartSearchAsync(SearchQuery, false);
    [RelayCommand(CanExecute = nameof(CanCancelSearch))]
    private void CancelSearch()
    {
        if (!IsSearching || !HasPartialResults) { ClearSearch(); return; }
        StopSearch();
        _searchService.ClearCache(CurrentPath);
        _ = AnnotateAsync();
        RunInBackground(UpdateClipboardAsync, "Clipboard refresh");
        StatusMessage = $"Search stopped. {_unfiltered.Count} found so far; the results are incomplete.";
        NotifyAvailability();
    }
    private void ClearSearch()
    {
        StopSearch();
        _searchService.ClearCache(CurrentPath);
        SetQuerySilently(string.Empty);
        ShowListing();
    }
    private void ShowListing()
    {
        IsShowingSearchResults = false;
        ReplaceFiles(_listing);
        _ = AnnotateAsync();
        StatusMessage = string.Empty;
        if (_listingIsStale) RunInBackground(() => RefreshIfAffectedAsync(new[] { CurrentPath }), "Live refresh");
    }
    private void StopSearch()
    {
        ++_searchGeneration;
        _deferredSearchGeneration = null;
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;
        HasPartialResults = false;
        IsSearching = false;
    }
    private void SetQuerySilently(string query)
    {
        _suppressQuery = true;
        try { SearchQuery = query; }
        finally { _suppressQuery = false; }
        NotifyAvailability();
    }
    private async Task StartSearchAsync(string query, bool debounce)
    {
        StopSearch();
        if (_disposed) return;
        if (IsWorking)
        {
            if (!string.IsNullOrWhiteSpace(query)) _deferredSearchGeneration = _searchGeneration;
            NotifyAvailability();
            return;
        }
        if (string.IsNullOrWhiteSpace(query))
        {
            _searchService.ClearCache(CurrentPath);
            ShowListing();
            return;
        }
        if (string.IsNullOrWhiteSpace(CurrentPath)) return;
        var path = CurrentPath;
        var generation = _searchGeneration;
        var cts = new CancellationTokenSource();
        _searchCts = cts;
        var token = cts.Token;
        IsSearching = true;
        const string searching = "Searching…";
        var followsOperation = HasRunningOperation;
        StatusMessage = searching;
        bool MayReport() => !followsOperation || StatusMessage.Length == 0 || StatusMessage.StartsWith(searching, StringComparison.Ordinal);
        var shown = new List<FileSystemObject>();
        var finished = false;
        void Show(IReadOnlyList<object> batch)
        {
            if (finished || generation != _searchGeneration || !IsSearching || !PathSafety.Comparer.Equals(path, CurrentPath) || query != SearchQuery) return;
            var first = shown.Count == 0;
            var items = batch.OfType<FileSystemObject>().ToList();
            foreach (var item in items) item.Location = RelativeLocation(path, item.Path);
            shown.AddRange(items);
            if (first)
            {
                IsShowingSearchResults = true;
                HasPartialResults = true;
                ReplaceFiles(shown);
            }
            else
            {
                foreach (var item in items.Where(IsShown)) Files.Add(item);
                InvalidateSummary();
            }
            if (MayReport()) StatusMessage = $"{searching} {shown.Count} found";
        }
        var progress = Avalonia.Application.Current is null ? null : new SearchBatches(batch => Dispatcher.UIThread.Post(() => Show(batch)));
        try
        {
            if (debounce) await Task.Delay(300, token);
            var results = await _searchService.SearchAsync(query, path, token, progress);
            token.ThrowIfCancellationRequested();
            if (generation != _searchGeneration || !PathSafety.Comparer.Equals(path, CurrentPath) || query != SearchQuery) return;
            var items = results.OfType<FileSystemObject>().ToList();
            if (shown.Count > 0)
            {
                Show(items.GetRange(shown.Count, items.Count - shown.Count));
                RunInBackground(UpdateClipboardAsync, "Clipboard refresh");
            }
            else
            {
                foreach (var item in items) item.Location = RelativeLocation(path, item.Path);
                IsShowingSearchResults = true;
                await ReplaceFilesBatchedAsync(items, null, token);
            }
            finished = true;
            _ = AnnotateAsync();
            var warnings = (results as SearchResults)?.Warnings.Count ?? 0;
            if (MayReport()) StatusMessage = $"Found {Files.Count} items" + (warnings > 0 ? $"; {warnings} folders could not be read. {(results as SearchResults)!.Warnings[0]}" : "");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Search failed for query {Query}", query);
            if (generation == _searchGeneration && MayReport()) StatusMessage = $"Search failed: {ex.Message}";
        }
        finally
        {
            if (generation == _searchGeneration) { IsSearching = false; HasPartialResults = false; _searchCts = null; }
            cts.Dispose();
        }
    }
    private sealed class SearchBatches(Action<IReadOnlyList<object>> show) : IProgress<IReadOnlyList<object>>
    {
        public void Report(IReadOnlyList<object> value) => show(value);
    }

    private static string RelativeLocation(string root, string path) =>
        Path.GetDirectoryName(path) is { } folder && Path.GetRelativePath(root, folder) is var relative && relative != "." ? relative : string.Empty;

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

    /// <summary>Move or copy external/internal drop paths into a destination folder.</summary>
    public Task TransferPathsAsync(IReadOnlyList<string> sources, string destination, bool copy)
    {
        var folder = PathSafety.FullPath(destination);
        return TransferAsync(sources, _ => folder, copy);
    }

    private async Task TransferAsync(IReadOnlyList<string> sources, Func<string, string> destinationFor, bool copy)
    {
        if (IsBusy)
        {
            StatusMessage = "This pane is busy. Try again when it finishes.";
            return;
        }
        var snapshot = sources.Select(PathSafety.FullPath).Distinct(PathSafety.Comparer).ToArray();
        if (snapshot.Length == 0) return;
        foreach (var source in snapshot) PathSafety.EnsureNotRoot(source);
        var destinations = snapshot.Select(destinationFor).Distinct(PathSafety.Comparer).ToArray();
        foreach (var folder in destinations) EnsureNotInTrash(folder);
        var place = destinations.Length == 1 ? Path.GetFileName(destinations[0]) : $"{destinations.Length} folders";
        var (activity, token) = BeginOperation(copy ? "Copy" : "Move", copy);
        var processed = 0;
        var created = new List<string>();
        var failures = new List<string>();
        var skipped = 0;
        var undo = new List<UndoableOperation>();
        var conflicts = new PasteConflictSession(ResolveConflictAsync);
        string? partial = null;
        using var meter = new TransferMeter(snapshot, token);
        IProgress<int> report = new Progress<int>(index =>
        {
            if (activity.IsActive && meter.Current is { } bytes)
                UpdateOperation(activity, bytes, $"{(copy ? "Copying" : "Moving")} {Path.GetFileName(snapshot[index])}.");
        });
        meter.Start(report.Report);
        try
        {
            var affected = snapshot.Select(Path.GetDirectoryName).OfType<string>()
                .Concat(destinations).Distinct(PathSafety.Comparer).ToArray();
            await MutateAsync(affected, () => RecordAfterAsync(undo, async () =>
            {
                for (var index = 0; index < snapshot.Length; index++)
                {
                    token.ThrowIfCancellationRequested();
                    var source = snapshot[index];
                    var dest = destinationFor(source);
                    var transferred = false;
                    meter.Begin(index);
                    try
                    {
                        var sourceParent = Path.GetDirectoryName(source)!;
                        if (!copy && PathSafety.Comparer.Equals(PathSafety.FullPath(sourceParent), dest))
                        {
                            processed++;
                            continue;
                        }
                        var result = await FileTransfer.ExecuteAsync(_fileSystemService, source, dest, copy, conflicts,
                            snapshot.Length - processed, token, meter);
                        processed++;
                        if (result.DestinationPath is null)
                        {
                            skipped++;
                            UpdateOperation(activity, processed, snapshot.Length, $"Skipped {Path.GetFileName(source)}.");
                            continue;
                        }
                        undo.AddRange(FileTransfer.UndoSteps(source, result, copy));
                        if (result.IsPartial)
                        {
                            partial = Path.GetFileName(result.DestinationPath);
                            throw new OperationCanceledException(token);
                        }
                        created.Add(result.DestinationPath);
                        transferred = true;
                        UpdateOperation(activity, processed, snapshot.Length,
                            $"{(copy ? "Copied" : "Moved")} {Path.GetFileName(source)}.");
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Serilog.Log.Warning(ex, "Unable to transfer {SourcePath} to {Destination}", source, dest);
                        processed++;
                        failures.Add($"{Path.GetFileName(source)}: {ex.Message}");
                    }
                    finally { meter.End(index, transferred); }
                }
            }));
            var status = failures.Count == 0 ? "Completed" : "Completed with errors";
            var details = $"{created.Count} succeeded; {skipped} skipped; {failures.Count} failed."
                + (failures.Count > 0 ? $" {failures[0]}" : string.Empty);
            FinishOperation(activity, status, details);
            StatusMessage = $"{(copy ? "Copied" : "Moved")} {created.Count} item(s) to {place}"
                + (skipped > 0 ? $"; skipped {skipped}" : string.Empty)
                + (failures.Count > 0 ? $"; {failures.Count} failed. {failures[0]}" : string.Empty);
        }
        catch (OperationCanceledException)
        {
            var partialNote = partial is null ? string.Empty : $" “{partial}” was copied in part.";
            FinishOperation(activity, "Cancelled", $"{created.Count} item(s) transferred before cancellation.{partialNote}");
            StatusMessage = $"Cancelled after transferring {created.Count} item(s)" + (partial is null ? string.Empty : $".{partialNote}");
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Transfer to {Destination} failed", place);
            FinishOperation(activity, "Failed", ex.Message);
            StatusMessage = $"Transfer failed: {ex.Message}";
        }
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

    private void UpdateWatcher()
    {
        if (_disposed) return;
        var path = _liveRefreshEnabled ? CurrentPath : null;
        if (string.IsNullOrWhiteSpace(path) || _releasedVolumes.Any(IsOnVolume) || !Directory.Exists(path))
        {
            StopWatcher();
            return;
        }
        if (_watcher is not null && _watchedPath is not null && PathSafety.Comparer.Equals(_watchedPath, path))
            return;
        StopWatcher();
        try
        {
            var watcher = new FileSystemWatcher(path)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            watcher.Changed += OnWatchedEntryChanged;
            watcher.Created += OnWatchedEntryChanged;
            watcher.Deleted += OnWatchedEntryChanged;
            watcher.Renamed += OnWatchedEntryChanged;
            watcher.Error += OnWatcherError;
            _watcher = watcher;
            _watchedPath = path;
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Unable to watch {Path}", path);
            StopWatcher();
        }
    }

    private void StopWatcher()
    {
        lock (_watchGate)
        {
            _watchDebounce?.Dispose();
            _watchDebounce = null;
        }
        if (_watcher is not null)
        {
            _watcher.Changed -= OnWatchedEntryChanged;
            _watcher.Created -= OnWatchedEntryChanged;
            _watcher.Deleted -= OnWatchedEntryChanged;
            _watcher.Renamed -= OnWatchedEntryChanged;
            _watcher.Error -= OnWatcherError;
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }
        _watchedPath = null;
    }

    private void OnWatchedEntryChanged(object sender, FileSystemEventArgs e) => ScheduleWatchRefresh();
    private void OnWatcherError(object sender, ErrorEventArgs e) => ScheduleWatchRefresh();

    private void ScheduleWatchRefresh()
    {
        if (_disposed) return;
        lock (_watchGate)
        {
            _watchDebounce ??= new System.Threading.Timer(_ => OnWatchDebounceElapsed(), null, Timeout.Infinite, Timeout.Infinite);
            _watchDebounce.Change(300, Timeout.Infinite);
        }
    }

    private void OnWatchDebounceElapsed()
    {
        if (_disposed || !_liveRefreshEnabled) return;
        void Trigger()
        {
            if (_disposed || !_liveRefreshEnabled || string.IsNullOrWhiteSpace(CurrentPath) || _releasedVolumes.Any(IsOnVolume)) return;
            if (!string.IsNullOrWhiteSpace(SearchQuery) && Directory.Exists(CurrentPath))
            {
                _listingIsStale = true;
                return;
            }
            RunInBackground(() => RefreshIfAffectedAsync(new[] { CurrentPath }), "Live refresh");
        }
        if (Avalonia.Application.Current == null) Trigger();
        else Dispatcher.UIThread.Post(Trigger);
    }
}
