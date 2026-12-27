using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Models;

namespace MacExplorer.Services;

/// <summary>How far a transfer is. The totals are unknown until everything has been counted.</summary>
public sealed record ByteProgress(long Bytes, long? TotalBytes, int Files, int? TotalFiles)
{
    public double? Fraction => TotalBytes is { } total ? total == 0 ? 1 : Math.Clamp((double)Bytes / total, 0, 1) : null;
    public string Percent => Fraction is { } fraction ? $"{Math.Floor(fraction * 100):0}%" : string.Empty;
    public string Text => TotalBytes is { } bytes && TotalFiles is { } files
        ? $"{FileSystemObject.FormatBytes(Bytes)} of {FileSystemObject.FormatBytes(bytes)}, {Files:N0} of {files:N0} files"
        : $"{FileSystemObject.FormatBytes(Bytes)}, {Files:N0} files. Counting the rest…";
}

/// <summary>Adds up the progress of several items, counts their total in the background, and reports about ten times a second.</summary>
internal sealed class TransferMeter(IReadOnlyList<string> sources, CancellationToken cancellationToken) : IProgress<TransferProgress>, IDisposable
{
    private static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan CountDelay = TimeSpan.FromMilliseconds(250);
    private readonly CancellationTokenSource _counting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    private readonly Stopwatch _sinceReport = Stopwatch.StartNew();
    private readonly object _gate = new();
    private Action<int>? _report;
    private (long Bytes, int Files)[]? _measured;
    private readonly HashSet<int> _omitted = [];
    private (long Bytes, int Files) _finished;
    private (long Bytes, int Files) _current;
    private int _index;

    /// <summary>Null while a transfer has only just begun.</summary>
    public ByteProgress? Current { get; private set; }

    public void Start(Action<int> report)
    {
        _report = report;
        _ = CountAsync(_counting.Token);
    }

    public void Begin(int index)
    {
        lock (_gate) (_index, _current) = (index, default);
    }

    public void End(int index, bool transferred)
    {
        lock (_gate)
        {
            if (!transferred) _omitted.Add(index);
            else
            {
                var size = _measured?[index] ?? _current;
                _finished = (_finished.Bytes + size.Bytes, _finished.Files + size.Files);
            }
            _current = default;
            if (Current is not null) Current = Snapshot();
        }
    }

    public void Report(TransferProgress value)
    {
        int index;
        lock (_gate)
        {
            _current = (_current.Bytes + value.Bytes, _current.Files + value.Files);
            if (_sinceReport.Elapsed < ReportInterval) return;
            _sinceReport.Restart();
            Current = Snapshot();
            index = _index;
        }
        _report?.Invoke(index);
    }

    private ByteProgress Snapshot()
    {
        var (bytes, files) = (_finished.Bytes + _current.Bytes, _finished.Files + _current.Files);
        if (_measured is null) return new ByteProgress(bytes, null, files, null);
        var counted = _measured.Where((_, index) => !_omitted.Contains(index)).ToArray();
        return new ByteProgress(bytes, Math.Max(bytes, counted.Sum(size => size.Bytes)), files, Math.Max(files, counted.Sum(size => size.Files)));
    }

    private async Task CountAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(CountDelay, token).ConfigureAwait(false);
            var measured = await Task.Run(() => sources.Select(source => Measure(source, token)).ToArray(), token).ConfigureAwait(false);
            lock (_gate) _measured = measured;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Serilog.Log.Debug(ex, "Unable to count the items of a transfer");
        }
    }

    private static (long Bytes, int Files) Measure(string source, CancellationToken token)
    {
        if (!Directory.Exists(source))
        {
            var file = new FileInfo(source);
            return file.Exists && file.LinkTarget is null ? (file.Length, 1) : default;
        }
        if (new DirectoryInfo(source).LinkTarget is not null) return default;
        var size = FolderSizeService.Measure(source, token);
        return (size.Bytes, size.Files);
    }

    public void Dispose()
    {
        _counting.Cancel();
        _counting.Dispose();
    }
}
