using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using MacExplorer.Models;

namespace MacExplorer.Services;

/// <summary>
/// Implementation of search service
/// </summary>
public sealed class SearchResults : List<object>
{
    public IReadOnlyList<string> Warnings { get; }
    public SearchResults(IEnumerable<object> items, IEnumerable<string> warnings) : base(items)
        => Warnings = Array.AsReadOnly(warnings.ToArray());
}

public class SearchService : ISearchService
{
    public const int MaxResults = 10_000;
    public const int MaxIndexEntries = 4_000_000;
    private const int MaxCachedRoots = 4;
    private static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan IndexLifetime = TimeSpan.FromSeconds(15);
    private readonly IFileSystemService _fileSystemService;
    private readonly object _gate = new();
    private readonly Dictionary<string, SearchIndex> _indexes = new(PathSafety.Comparer);

    public SearchService(IFileSystemService fileSystemService)
    {
        _fileSystemService = fileSystemService;
    }

    public Task<IEnumerable<object>> SearchAsync(string query, string searchPath, CancellationToken cancellationToken = default,
        IProgress<IReadOnlyList<object>>? found = null)
    {
        if (string.IsNullOrWhiteSpace(query)) return Task.FromResult<IEnumerable<object>>(Array.Empty<object>());
        return Task.Run<IEnumerable<object>>(() => SearchCoreAsync(query, searchPath, found, cancellationToken), cancellationToken);
    }

    private async Task<IEnumerable<object>> SearchCoreAsync(string query, string searchPath,
        IProgress<IReadOnlyList<object>>? found, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var root = PathSafety.FullPath(searchPath);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        var parsed = SearchQuery.Parse(query);
        var index = GetIndex(root);
        var results = new List<object>();
        var warnings = new List<string>();
        var cursor = 0;
        var truncated = false;
        var reported = 0;
        var sinceReport = Stopwatch.StartNew();
        void ReportFound()
        {
            if (found is null || reported == results.Count || reported > 0 && sinceReport.Elapsed < ReportInterval) return;
            found.Report(results.GetRange(reported, results.Count - reported));
            reported = results.Count;
            sinceReport.Restart();
        }
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var matches = new List<(string Path, bool IsDirectory)>();
            Task changed;
            bool completed, drained;
            Exception? error;
            lock (index.Gate)
            {
                var entries = index.Entries;
                // Filters that read files run outside the lock, so take their candidates in small groups.
                var limit = parsed.NeedsFile ? 200 : MaxResults - results.Count;
                while (cursor < entries.Count && matches.Count < limit)
                {
                    var entry = entries[cursor++];
                    if (!parsed.MatchesName(entry.Name, entry.IsDirectory)) continue;
                    matches.Add((Path.Combine(index.Directories[entry.DirectoryIndex], entry.Name), entry.IsDirectory));
                }
                drained = cursor >= entries.Count;
                completed = index.Completed;
                error = index.Error;
                if (index.Changed.IsCompleted) index.ResetChanged();
                changed = index.Changed;
            }
            foreach (var match in matches)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (parsed.MatchesFile(match.Path, match.IsDirectory, cancellationToken))
                    results.Add(CreateObject(match.Path, match.IsDirectory));
                ReportFound();
                if (results.Count < MaxResults) continue;
                truncated = true;
                break;
            }
            if (truncated)
            {
                warnings.AddRange(index.WarningsSnapshot());
                break;
            }
            if (!drained) continue;
            if (completed)
            {
                if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
                warnings.AddRange(index.WarningsSnapshot());
                break;
            }
            while (found is not null && reported < results.Count && !changed.IsCompleted)
            {
                var wait = ReportInterval - sinceReport.Elapsed;
                if (wait > TimeSpan.Zero) await Task.WhenAny(changed, Task.Delay(wait, cancellationToken)).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                ReportFound();
            }
            await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        if (truncated) warnings.Add($"Showing the first {MaxResults} results; refine the search to narrow it down.");
        return new SearchResults(results, warnings);
    }

    public void ClearCache(string searchPath)
    {
        if (string.IsNullOrWhiteSpace(searchPath)) return;
        var root = PathSafety.FullPath(searchPath);
        lock (_gate)
        {
            if (_indexes.Remove(root, out var index)) index.Cancel();
        }
    }

    private SearchIndex GetIndex(string root)
    {
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            if (_indexes.TryGetValue(root, out var existing) && existing.IsReusable(now))
            {
                existing.Touch(now);
                return existing;
            }
            if (existing is not null)
            {
                existing.Cancel();
                _indexes.Remove(root);
            }
            var index = new SearchIndex(root, _fileSystemService, RemoveIndex);
            _indexes[root] = index;
            index.Start();
            TrimIndexes();
            return index;
        }
    }

    private void RemoveIndex(SearchIndex index)
    {
        lock (_gate)
        {
            if (_indexes.TryGetValue(index.Root, out var current) && ReferenceEquals(current, index)) _indexes.Remove(index.Root);
        }
    }

    private void TrimIndexes()
    {
        if (_indexes.Count <= MaxCachedRoots) return;
        foreach (var pair in _indexes.OrderBy(pair => pair.Value.LastUsedUtc).ToArray())
        {
            if (_indexes.Count <= MaxCachedRoots) break;
            pair.Value.Cancel();
            _indexes.Remove(pair.Key);
        }
    }

    private static FileSystemObject CreateObject(string path, bool isDirectory)
        => isDirectory ? new DirectoryItem(path) : new FileItem(path);

    private readonly record struct IndexEntry(int DirectoryIndex, string Name, bool IsDirectory);

    private sealed class SearchIndex
    {
        private readonly IFileSystemService _fileSystemService;
        private readonly Action<SearchIndex> _onExpired;
        private readonly CancellationTokenSource _cancellation = new();
        private TaskCompletionSource<bool> _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _completed;
        private Exception? _error;
        private DateTime _completedAtUtc;
        private Timer? _expiry;

        public SearchIndex(string root, IFileSystemService fileSystemService, Action<SearchIndex> onExpired)
        {
            Root = root;
            _fileSystemService = fileSystemService;
            _onExpired = onExpired;
            LastUsedUtc = DateTime.UtcNow;
        }

        public string Root { get; }
        public DateTime LastUsedUtc { get; set; }
        public object Gate { get; } = new();
        public List<IndexEntry> Entries { get; } = new();
        public List<string> Directories { get; } = new();
        public List<string> Warnings { get; } = new();
        public bool Completed => _completed;
        public Exception? Error => _error;
        public Task Changed => _changed.Task;

        public void ResetChanged() => _changed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Touch(DateTime now)
        {
            LastUsedUtc = now;
            lock (Gate)
            {
                if (_completed && _error is null && !_cancellation.IsCancellationRequested)
                    _expiry?.Change(IndexLifetime, Timeout.InfiniteTimeSpan);
            }
        }

        public bool IsReusable(DateTime now)
        {
            lock (Gate)
            {
                if (!_completed) return true;
                return _error is null && Entries.Count <= MaxIndexEntries && now - LastUsedUtc <= IndexLifetime;
            }
        }

        public IReadOnlyList<string> WarningsSnapshot()
        {
            lock (Gate) return Warnings.ToArray();
        }

        public void Cancel()
        {
            _cancellation.Cancel();
            lock (Gate)
            {
                _expiry?.Dispose();
                _expiry = null;
            }
        }

        public void Start() => _ = Task.Run(BuildAsync);

        private async Task BuildAsync()
        {
            var token = _cancellation.Token;
            var channel = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = false, SingleWriter = false });
            var outstanding = 1;
            channel.Writer.TryWrite(Root);
            Exception? rootError = null;
            var workerCount = Math.Clamp(Environment.ProcessorCount, 2, 8);
            var workers = new Task[workerCount];
            for (var i = 0; i < workerCount; i++)
            {
                workers[i] = Task.Run(async () =>
                {
                    try
                    {
                        await foreach (var path in channel.Reader.ReadAllAsync(token).ConfigureAwait(false))
                        {
                            try
                            {
                                var batch = new List<FileSystemEntry>();
                                foreach (var entry in _fileSystemService.EnumerateEntries(path, token))
                                {
                                    batch.Add(entry);
                                    if (entry.IsDirectory && !entry.IsReparsePoint)
                                    {
                                        Interlocked.Increment(ref outstanding);
                                        channel.Writer.TryWrite(entry.Path);
                                    }
                                }
                                AddEntries(path, batch);
                            }
                            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                            {
                                if (PathSafety.Comparer.Equals(path, Root))
                                {
                                    lock (Gate) rootError ??= ex;
                                }
                                else
                                {
                                    AddWarning($"{path}: {ex.Message}");
                                }
                            }
                            catch (Exception ex) when (ex is not OperationCanceledException)
                            {
                                channel.Writer.TryComplete(ex);
                                throw;
                            }
                            finally
                            {
                                if (Interlocked.Decrement(ref outstanding) == 0) channel.Writer.TryComplete();
                            }
                        }
                    }
                    catch (OperationCanceledException) { }
                });
            }
            try
            {
                await Task.WhenAll(workers).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                rootError ??= ex;
            }
            finally
            {
                Complete(token.IsCancellationRequested ? new OperationCanceledException(token) : rootError);
            }
        }

        private void AddEntries(string directoryPath, List<FileSystemEntry> batch)
        {
            if (batch.Count == 0) return;
            lock (Gate)
            {
                var directoryIndex = Directories.Count;
                Directories.Add(directoryPath);
                foreach (var entry in batch) Entries.Add(new IndexEntry(directoryIndex, entry.Name, entry.IsDirectory));
                _changed.TrySetResult(true);
            }
        }

        private void AddWarning(string warning)
        {
            lock (Gate) Warnings.Add(warning);
        }

        private void Complete(Exception? error)
        {
            lock (Gate)
            {
                _completed = true;
                _error = error;
                _completedAtUtc = DateTime.UtcNow;
                LastUsedUtc = _completedAtUtc;
                Entries.TrimExcess();
                Directories.TrimExcess();
                _changed.TrySetResult(true);
                if (error is null && !_cancellation.IsCancellationRequested)
                    _expiry = new Timer(_ => _onExpired(this), null, IndexLifetime, Timeout.InfiniteTimeSpan);
            }
        }
    }
}
