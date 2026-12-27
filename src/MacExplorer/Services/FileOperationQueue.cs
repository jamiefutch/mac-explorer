using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Dialogs;
using MacExplorer.ViewModels;

namespace MacExplorer.Services;

/// <summary>One change to files. No paths means that they are unknown, so it may touch anything.</summary>
public sealed class FileOperation(IReadOnlyCollection<string> paths, bool isCopy = false)
{
    private readonly CancellationTokenSource _cancellation = new();
    internal TaskCompletionSource Turn { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal HashSet<string>? Drives { get; set; }
    internal bool IsReleased { get; set; }

    public IReadOnlyCollection<string> Paths { get; } = paths;
    public bool IsCopy { get; } = isCopy;
    /// <summary>Set when much data is read or written. Only one such operation runs on a drive at a time.</summary>
    public IReadOnlyCollection<string> DrivePaths { get; init; } = [];
    /// <summary>A quick change is refused instead of waiting for another operation on the same items.</summary>
    public bool MayWait { get; init; }
    public FileOperationActivityViewModel? Activity { get; init; }
    public bool HasFailed { get; set; }
    public CancellationToken CancellationToken => _cancellation.Token;
    public void Cancel()
    {
        _cancellation.Cancel();
        if (Activity is not { IsActive: true, CanCancel: true } activity) return;
        activity.Status = "Cancelling";
        activity.Details = "Finishing the current step.";
        activity.CanCancel = false;
    }
}

public interface IFileOperationQueue
{
    /// <summary>Operations of all windows, newest first.</summary>
    ObservableCollection<FileOperationActivityViewModel> History { get; }
    bool HasActive { get; }
    bool IsOnlyCopying { get; }
    event EventHandler? Changed;
    /// <summary>Folders were changed by the pane given as sender.</summary>
    event EventHandler<FileOperationCompletedEventArgs>? FoldersChanged;
    Task RunAsync(FileOperation operation, Func<Task> work, Func<Task> followUp);
    void Show(FileOperationActivityViewModel activity);
    void NotifyChanged();
    void NotifyFoldersChanged(object sender, FileOperationCompletedEventArgs args);
    bool IsOperatingOn(string root);
    /// <summary>All of the items are being moved or deleted, or will be.</summary>
    bool IsRemoving(IReadOnlyCollection<string> paths);
    Task<bool> StopAllAsync();
    Task<IDisposable> EnterQuestionAsync(CancellationToken cancellationToken);
    /// <summary>A window that can ask questions for a pane whose own window was closed.</summary>
    Func<IExplorerDialogService?>? OpenDialogs { get; set; }
}

/// <summary>Runs file operations independently of the pane that started them.</summary>
public sealed class FileOperationQueue(IVolumeLocator? volumes = null) : IFileOperationQueue
{
    private const int MaxHistory = 10;
    private readonly IVolumeLocator _volumes = volumes ?? new VolumeLocator();
    private readonly object _gate = new();
    private readonly List<FileOperation> _active = [];
    private readonly SemaphoreSlim _question = new(1, 1);

    public ObservableCollection<FileOperationActivityViewModel> History { get; } = [];
    public Func<IExplorerDialogService?>? OpenDialogs { get; set; }
    public event EventHandler? Changed;
    public event EventHandler<FileOperationCompletedEventArgs>? FoldersChanged;
    public bool HasActive { get { lock (_gate) return _active.Count > 0; } }
    public bool IsOnlyCopying { get { lock (_gate) return _active.All(operation => operation.IsCopy); } }

    public async Task RunAsync(FileOperation operation, Func<Task> work, Func<Task> followUp)
    {
        FileOperation? blocker;
        lock (_gate)
        {
            blocker = Blocker(operation, _active);
            if (blocker is not null && !operation.MayWait)
                throw new InvalidOperationException($"{Describe(blocker)} is still using these items. Try again when it finishes.");
            _active.Add(operation);
        }
        if (operation.Activity is { } activity)
        {
            if (blocker is not null) (activity.Status, activity.Details) = ("Waiting", $"Starts after {Describe(blocker)}.");
            Show(activity);
        }
        NotifyChanged();
        try
        {
            if (blocker is not null)
            {
                await operation.Turn.Task.WaitAsync(operation.CancellationToken);
                if (operation.Activity is { } waiting) (waiting.Status, waiting.Details) = ("Starting", string.Empty);
            }
            await work();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            operation.HasFailed = true;
            throw;
        }
        finally
        {
            Release(operation);
            try { await followUp(); }
            finally
            {
                lock (_gate) _active.Remove(operation);
                operation.Finished.TrySetResult();
                NotifyChanged();
            }
        }
    }

    public void Show(FileOperationActivityViewModel activity)
    {
        History.Insert(0, activity);
        while (History.Count > MaxHistory && History.LastOrDefault(item => !item.IsActive) is { } oldest) History.Remove(oldest);
    }

    public void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);
    public void NotifyFoldersChanged(object sender, FileOperationCompletedEventArgs args) => FoldersChanged?.Invoke(sender, args);

    public bool IsOperatingOn(string root)
    {
        lock (_gate) return _active.Any(operation => !operation.IsReleased && Overlap(operation.Paths, [root]));
    }

    public bool IsRemoving(IReadOnlyCollection<string> paths)
    {
        lock (_gate)
            return paths.Count > 0 && _active.Any(operation => !operation.IsReleased && !operation.IsCopy
                && paths.All(path => operation.Paths.Contains(path, PathSafety.Comparer)));
    }

    public async Task<bool> StopAllAsync()
    {
        FileOperation[] active;
        lock (_gate) active = _active.ToArray();
        foreach (var operation in active) operation.Cancel();
        await Task.WhenAll(active.Select(operation => operation.Finished.Task));
        return !active.Any(operation => operation.HasFailed);
    }

    public async Task<IDisposable> EnterQuestionAsync(CancellationToken cancellationToken)
    {
        await _question.WaitAsync(cancellationToken);
        return new Question(_question);
    }

    private void Release(FileOperation operation)
    {
        lock (_gate)
        {
            operation.IsReleased = true;
            for (var index = 0; index < _active.Count; index++)
                if (!_active[index].IsReleased && Blocker(_active[index], _active.Take(index)) is null) _active[index].Turn.TrySetResult();
        }
    }

    private FileOperation? Blocker(FileOperation operation, IEnumerable<FileOperation> earlier) =>
        earlier.FirstOrDefault(other => !other.IsReleased && (Overlap(operation.Paths, other.Paths) || SharesDrive(operation, other)));

    private bool SharesDrive(FileOperation first, FileOperation second) =>
        first.DrivePaths.Count > 0 && second.DrivePaths.Count > 0 && DrivesOf(first).Overlaps(DrivesOf(second));

    private HashSet<string> DrivesOf(FileOperation operation) =>
        operation.Drives ??= operation.DrivePaths.Select(path => _volumes.VolumeOf(path) ?? string.Empty).ToHashSet(PathSafety.Comparer);

    internal static bool Overlap(IReadOnlyCollection<string> first, IReadOnlyCollection<string> second)
    {
        if (first.Count == 0 || second.Count == 0) return true;
        return Contains(first, second) || Contains(second, first);

        static bool Contains(IReadOnlyCollection<string> parents, IReadOnlyCollection<string> paths)
        {
            var folders = parents.Select(PathSafety.FullPath).ToHashSet(PathSafety.Comparer);
            foreach (var path in paths)
                for (var current = PathSafety.FullPath(path); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
                    if (folders.Contains(current)) return true;
            return false;
        }
    }

    private static string Describe(FileOperation operation) =>
        operation.Activity is { } activity ? $"“{activity.Title}”" : "Another operation";

    private sealed class Question(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
