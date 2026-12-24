using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace MacExplorer.Services;

/// <summary>Adds free space to volumes; an unresponsive drive never delays the caller beyond a small budget.</summary>
internal sealed class FreeSpaceReader
{
    private readonly Func<string, long?> _probe;
    private readonly TimeSpan _budget;
    private readonly Dictionary<string, (Task<long?> Probe, long? Last)> _probes = new(PathSafety.Comparer);

    public FreeSpaceReader() : this(path => new DriveInfo(path).AvailableFreeSpace, TimeSpan.FromMilliseconds(200)) { }

    internal FreeSpaceReader(Func<string, long?> probe, TimeSpan budget)
    {
        _probe = probe;
        _budget = budget;
    }

    public IReadOnlyList<VolumeInfo> Fill(IReadOnlyList<VolumeInfo> volumes)
    {
        var paths = volumes.Where(NeedsProbe).Select(volume => volume.Path).ToHashSet(PathSafety.Comparer);
        foreach (var (path, entry) in _probes.ToArray())
        {
            if (paths.Contains(path)) continue;
            // Keep a blocked probe so that a drive mounted at the same path does not start a second one.
            if (entry.Probe.IsCompleted) _probes.Remove(path);
            else _probes[path] = (entry.Probe, null);
        }
        foreach (var path in paths)
            if (!_probes.TryGetValue(path, out var entry)) _probes[path] = (Start(path), null);
            else if (entry.Probe.IsCompleted) _probes[path] = (Start(path), entry.Probe.Result);
        Task.WaitAll(paths.Select(path => (Task)_probes[path].Probe).ToArray(), _budget);
        return volumes.Select(volume => NeedsProbe(volume) ? volume with { FreeBytes = Latest(_probes[volume.Path]) } : volume).ToArray();

        static long? Latest((Task<long?> Probe, long? Last) entry) => entry.Probe.IsCompleted ? entry.Probe.Result : entry.Last;
    }

    // macOS network shares can hang and report their own cached value, if any.
    private static bool NeedsProbe(VolumeInfo volume) =>
        volume.FreeBytes is null && volume.Ejection != DriveEjection.DiskutilUnmount;

    private Task<long?> Start(string path) => Task.Run(() =>
    {
        try { return _probe(path); }
        catch (Exception) { return null; }
    });
}
