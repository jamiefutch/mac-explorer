using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MacExplorer.Services;

/// <summary>Polls the mount table in the background; a slow read never overlaps the next one.</summary>
public sealed class VolumeMonitor : IVolumeMonitor, IDisposable
{
    private readonly Func<IReadOnlyList<VolumeInfo>> _reader;
    private readonly PeriodicTimer _timer;
    private readonly object _pollGate = new();
    private volatile IReadOnlyList<VolumeInfo> _volumes = Array.Empty<VolumeInfo>();
    private volatile bool _disposed;
    private bool _readFailed;
    private int _started;

    public IReadOnlyList<VolumeInfo> Volumes => _volumes;
    public event EventHandler? Changed;

    public VolumeMonitor() : this(VolumeReader.CreateReader(), TimeSpan.FromSeconds(2)) { }

    internal VolumeMonitor(Func<IReadOnlyList<VolumeInfo>> reader, TimeSpan interval)
    {
        _reader = reader;
        _timer = new PeriodicTimer(interval);
    }

    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0) _ = Task.Run(RunAsync);
    }

    public Task RefreshAsync() => Task.Run(Poll);

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
    }

    private async Task RunAsync()
    {
        // Disposing the timer ends the wait with false.
        do Poll(); while (await _timer.WaitForNextTickAsync());
    }

    internal void Poll()
    {
        lock (_pollGate) PollCore();
    }

    private void PollCore()
    {
        if (_disposed) return;
        IReadOnlyList<VolumeInfo> volumes;
        try
        {
            volumes = Array.AsReadOnly(_reader().ToArray());
            _readFailed = false;
        }
        catch (Exception ex)
        {
            // Keep the previous snapshot: a failed read does not mean every drive was ejected.
            if (!_readFailed) Serilog.Log.Warning(ex, "Unable to read mounted volumes");
            _readFailed = true;
            return;
        }
        if (_disposed || volumes.SequenceEqual(_volumes)) return;
        _volumes = volumes;
        foreach (var handler in Changed?.GetInvocationList().Cast<EventHandler>() ?? [])
        {
            if (_disposed) return;
            try { handler(this, EventArgs.Empty); }
            catch (Exception ex) { Serilog.Log.Error(ex, "Volume change observer failed"); }
        }
    }
}
