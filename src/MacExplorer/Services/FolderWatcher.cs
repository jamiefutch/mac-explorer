using System;
using System.IO;
using System.Threading;

namespace MacExplorer.Services;

/// <summary>Reports changes in one folder, a burst of them only once. The report comes on a background thread.</summary>
internal sealed class FolderWatcher(Action changed) : IDisposable
{
    private const int MaxDelay = 2000;
    private readonly object _gate = new();
    private FileSystemWatcher? _watcher;
    private Timer? _debounce;
    private string? _path;
    private long? _pendingSince;
    private bool _disposed;

    public bool IsWatching => _watcher is not null;
    /// <summary>A folder that is slow to read is reported less often.</summary>
    public long LastRefreshDuration { get; set; }

    public void Watch(string path)
    {
        if (_disposed || _watcher is not null && _path is not null && PathSafety.Comparer.Equals(_path, path)) return;
        Stop();
        try
        {
            var watcher = new FileSystemWatcher(path)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            watcher.Changed += OnEntryChanged;
            watcher.Created += OnEntryChanged;
            watcher.Deleted += OnEntryChanged;
            watcher.Renamed += OnEntryChanged;
            watcher.Error += OnError;
            _watcher = watcher;
            _path = path;
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Unable to watch {Path}", path);
            Stop();
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _debounce?.Dispose();
            _debounce = null;
            _pendingSince = null;
        }
        if (_watcher is not null)
        {
            _watcher.Changed -= OnEntryChanged;
            _watcher.Created -= OnEntryChanged;
            _watcher.Deleted -= OnEntryChanged;
            _watcher.Renamed -= OnEntryChanged;
            _watcher.Error -= OnError;
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }
        _path = null;
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
    }

    private void OnEntryChanged(object sender, FileSystemEventArgs e) => Schedule();
    private void OnError(object sender, ErrorEventArgs e) => Schedule();

    private void Schedule()
    {
        if (_disposed) return;
        lock (_gate)
        {
            _debounce ??= new Timer(_ => Report(), null, Timeout.Infinite, Timeout.Infinite);
            _pendingSince ??= Environment.TickCount64;
            var delay = Math.Clamp(LastRefreshDuration * 4, 300, 5000);
            if (Environment.TickCount64 - _pendingSince < Math.Max(MaxDelay, delay * 2)) _debounce.Change(delay, Timeout.Infinite);
        }
    }

    private void Report()
    {
        lock (_gate) _pendingSince = null;
        if (!_disposed) changed();
    }
}
