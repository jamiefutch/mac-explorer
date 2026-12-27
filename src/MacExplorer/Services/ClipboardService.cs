using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MacExplorer.Services;

/// <summary>Internal file clipboard. Copy is retained; only successfully moved Cut entries are consumed.</summary>
public class ClipboardService : IClipboardService
{
    private readonly IFileSystemService _fileSystemService;
    private readonly IFileClipboardProvider? _systemClipboard;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _pasteGate = new(1, 1);
    private string[] _paths = Array.Empty<string>();
    private string[]? _syncedSystemPaths;
    private string[]? _staleSystemPaths;
    private ClipboardOperation _operation;
    private long _revision;
    public event EventHandler? ClipboardChanged;

    public ClipboardService(IFileSystemService fileSystemService, IFileClipboardProvider? systemClipboard = null)
    {
        _fileSystemService = fileSystemService;
        _systemClipboard = systemClipboard;
    }

    public Task CutAsync(IEnumerable<string> paths) => SetAsync(paths, ClipboardOperation.Cut);
    public Task CopyAsync(IEnumerable<string> paths) => SetAsync(paths, ClipboardOperation.Copy);
    private async Task SetAsync(IEnumerable<string> paths, ClipboardOperation operation)
    {
        if (paths == null) throw new ArgumentNullException(nameof(paths));
        var snapshot = paths.Select(PathSafety.FullPath).Distinct(PathSafety.Comparer).ToArray();
        foreach (var path in snapshot) PathSafety.EnsureNotRoot(path);
        string[]? syncedSystemPaths = null;
        if (_systemClipboard is not null)
        {
            await _systemClipboard.SetFilesAsync(snapshot);
            syncedSystemPaths = await ReadSystemClipboardPathsAsync();
        }
        lock (_gate)
        {
            _paths = snapshot;
            _operation = snapshot.Length == 0 ? ClipboardOperation.None : operation;
            _syncedSystemPaths = syncedSystemPaths;
            _staleSystemPaths = null;
            _revision++;
        }
        NotifyClipboardChanged();
    }
    public Task ClearAsync() => SetAsync(Array.Empty<string>(), ClipboardOperation.None);
    public async Task<bool> HasClipboardDataAsync()
    {
        return (await GetClipboardPathsAsync()).Any();
    }
    public async Task<IEnumerable<string>> GetClipboardPathsAsync()
    {
        if (_systemClipboard is null)
        {
            lock (_gate) return Array.AsReadOnly(_paths.ToArray());
        }

        var external = (await _systemClipboard.GetFilesAsync()).Select(PathSafety.FullPath)
            .Distinct(PathSafety.Comparer).ToArray();
        bool changed;
        string[] paths;
        lock (_gate)
        {
            if (_staleSystemPaths is not null && (PathsEqual(external, _staleSystemPaths) || CanonicalPathsEqual(external, _staleSystemPaths)))
            {
                changed = false;
            }
            else if (PathsEqual(external, _paths)
                || (_syncedSystemPaths is not null && PathsEqual(external, _syncedSystemPaths))
                || CanonicalPathsEqual(external, _paths))
            {
                _staleSystemPaths = null;
                changed = false;
            }
            else
            {
                _staleSystemPaths = null;
                _syncedSystemPaths = external;
                changed = true;
                _paths = external;
                _operation = external.Length == 0 ? ClipboardOperation.None : ClipboardOperation.Copy;
                _revision++;
            }
            paths = _paths.ToArray();
        }
        if (changed) NotifyClipboardChanged();
        return Array.AsReadOnly(paths);
    }
    public ClipboardOperation? GetClipboardOperation() { lock (_gate) return _operation == ClipboardOperation.None ? null : _operation; }
    public async Task<bool> CanPasteAsync(string destinationPath)
    {
        if (string.IsNullOrWhiteSpace(destinationPath) || !Directory.Exists(destinationPath)) return false;
        return (await GetClipboardPathsAsync()).Any();
    }

    public async Task<PasteResult> PasteAsync(string destinationPath, CancellationToken cancellationToken = default,
        IProgress<PasteProgressEventArgs>? progress = null,
        PasteConflictResolver? resolveConflict = null, PasteSnapshot? snapshot = null)
    {
        try { if (snapshot is null) await _pasteGate.WaitAsync(cancellationToken); }
        catch (OperationCanceledException) { return new PasteResult(Array.Empty<PasteItemResult>(), true); }
        try
        {
            var destination = PathSafety.FullPath(destinationPath);
            var (paths, operation) = snapshot is null ? await GetPasteSnapshotAsync() : (snapshot.Paths, snapshot.Operation);
            long revision;
            lock (_gate) revision = _revision;
            var clipboardChanged = false;
            var result = await Task.Run(async () =>
            {
                if (!Directory.Exists(destination)) throw new DirectoryNotFoundException(destination);
                var canonicalDestination = PathSafety.Canonical(destination);
                var results = new List<PasteItemResult>();
                var conflicts = new PasteConflictSession(resolveConflict);
                var stopped = false;
                using var meter = new TransferMeter(paths, cancellationToken);
                void Report(int item, int completed)
                {
                    try { progress?.Report(new PasteProgressEventArgs(operation, paths[item], completed, paths.Length) { Bytes = meter.Current }); }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Paste progress observer failed: {ex}"); }
                }
                if (progress is not null) meter.Start(item => Report(item, item));
                for (var index = 0; index < paths.Length; index++)
                {
                    var source = paths[index];
                    meter.Begin(index);
                    var actual = Path.Combine(destination, Path.GetFileName(source));
                    var status = PasteItemStatus.Failed;
                    string? error = null;
                    string? replacedTrashPath = null;
                    FileTransferResult? completed = null;
                    try
                    {
                        if (stopped) throw new OperationCanceledException();
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!Path.Exists(source) && !File.Exists(source) && !Directory.Exists(source)) throw new FileNotFoundException("Clipboard item no longer exists.", source);
                        var canonicalSource = PathSafety.Canonical(source);
                        var canonicalSourceParent = PathSafety.Canonical(Path.GetDirectoryName(source)!);
                        // A cut to the same folder (or onto itself) is a no-op, never a suffixed duplicate.
                        if (operation == ClipboardOperation.Cut &&
                            (PathSafety.Comparer.Equals(canonicalSource, canonicalDestination) ||
                             PathSafety.Comparer.Equals(canonicalSourceParent, canonicalDestination)))
                        {
                            status = PasteItemStatus.Skipped;
                        }
                        else
                        {
                            var transfer = await FileTransfer.ExecuteAsync(_fileSystemService, source, destination,
                                operation != ClipboardOperation.Cut, conflicts, paths.Length - index, cancellationToken, meter);
                            stopped = transfer.IsPartial;
                            status = transfer.DestinationPath is null ? PasteItemStatus.Skipped
                                : transfer.IsPartial ? PasteItemStatus.Cancelled : PasteItemStatus.Succeeded;
                            actual = transfer.DestinationPath ?? actual;
                            replacedTrashPath = transfer.ReplacedTrashPath;
                            completed = transfer;
                            if (operation == ClipboardOperation.Cut && status == PasteItemStatus.Succeeded)
                            {
                                lock (_gate)
                                {
                                    if (_operation == ClipboardOperation.Cut && _paths.Contains(source, PathSafety.Comparer))
                                    {
                                        _paths = _paths.Where(x => !PathSafety.Comparer.Equals(x, source)).ToArray();
                                        if (_paths.Length == 0) _operation = ClipboardOperation.None;
                                        _revision++;
                                        revision = _revision;
                                        clipboardChanged = true;
                                    }
                                }
                            }
                        }
                    }
                    catch (OperationCanceledException) { stopped = true; status = PasteItemStatus.Cancelled; }
                    catch (Exception ex) { error = ex.Message; }
                    results.Add(new PasteItemResult { SourcePath = source, DestinationPath = actual, Operation = operation, Status = status, Error = error, ReplacedTrashPath = replacedTrashPath, Transfer = completed });
                    meter.End(index, status == PasteItemStatus.Succeeded);
                    Report(index, index + 1);
                }
                return new PasteResult(results, stopped || cancellationToken.IsCancellationRequested);
            });
            string? clipboardSyncError = null;
            if (clipboardChanged)
            {
                string[]? remaining = null;
                lock (_gate)
                    if (revision == _revision) remaining = _paths.ToArray();
                if (remaining is not null && _systemClipboard is not null)
                {
                    try
                    {
                        await _systemClipboard.SetFilesAsync(remaining);
                        var synced = await ReadSystemClipboardPathsAsync();
                        lock (_gate)
                        {
                            if (revision == _revision)
                            {
                                _syncedSystemPaths = synced;
                                _staleSystemPaths = null;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        clipboardSyncError = ex.Message;
                        lock (_gate)
                        {
                            _staleSystemPaths = _syncedSystemPaths ?? paths;
                            _syncedSystemPaths = null;
                        }
                    }
                }
                NotifyClipboardChanged();
            }
            return clipboardSyncError is null
                ? result
                : new PasteResult(result.Items, result.IsCancelled, clipboardSyncError);
        }
        finally
        {
            PathSafety.ClearCanonicalCache();
            if (snapshot is null) _pasteGate.Release();
        }
    }

    private async Task<string[]?> ReadSystemClipboardPathsAsync()
    {
        if (_systemClipboard is null) return null;
        try
        {
            return (await _systemClipboard.GetFilesAsync())
                .Select(PathSafety.FullPath)
                .Distinct(PathSafety.Comparer)
                .ToArray();
        }
        catch
        {
            return null;
        }
    }

    private async Task<(string[] Paths, ClipboardOperation Operation)> GetPasteSnapshotAsync()
    {
        var paths = (await GetClipboardPathsAsync()).ToArray();
        lock (_gate) return (paths, _operation);
    }

    private void NotifyClipboardChanged()
    {
        if (ClipboardChanged is not { } handlers) return;
        foreach (EventHandler handler in handlers.GetInvocationList())
        {
            try { handler(this, EventArgs.Empty); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Clipboard observer failed: {ex}"); }
        }

    }

    private static bool PathsEqual(IReadOnlyCollection<string> left, IReadOnlyCollection<string> right) =>
        left.Count == right.Count && left.All(path => right.Contains(path, PathSafety.Comparer));

    private static bool CanonicalPathsEqual(IReadOnlyCollection<string> left, IReadOnlyCollection<string> right)
    {
        if (left.Count != right.Count) return false;
        if (left.Count == 0) return true;
        try
        {
            var leftCanonical = left.Select(PathSafety.Canonical).Distinct(PathSafety.Comparer).ToArray();
            var rightCanonical = right.Select(PathSafety.Canonical).Distinct(PathSafety.Comparer).ToArray();
            return PathsEqual(leftCanonical, rightCanonical);
        }
        catch
        {
            return false;
        }
    }
}
