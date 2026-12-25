using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MacExplorer.Services;

internal sealed class DragVolumeCache
{
    private readonly IVolumeLocator _locator;
    private readonly Dictionary<string, string?> _sources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _destinations = new(StringComparer.Ordinal);

    public DragVolumeCache(IVolumeLocator locator) => _locator = locator;

    public bool AnyCrossVolume(IEnumerable<string> sources, string destination)
    {
        var target = Lookup(_destinations, destination, path => path);
        return sources.Where(source => !IsAlreadyIn(source, destination)).Any(source =>
            target is null || !string.Equals(Lookup(_sources, source, MovedLocation), target, StringComparison.Ordinal));
    }

    public static bool IsAlreadyIn(string source, string destination) => PathSafety.Comparer.Equals(
        Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(source)), Path.TrimEndingDirectorySeparator(destination));

    public void Clear()
    {
        _sources.Clear();
        _destinations.Clear();
    }

    private string? Lookup(Dictionary<string, string?> known, string path, Func<string, string> locationOf)
    {
        if (known.TryGetValue(path, out var volume)) return volume;
        try { volume = _locator.VolumeOf(locationOf(path)); }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            Serilog.Log.Debug(ex, "Unable to find the volume of {Path}", path);
        }
        return known[path] = volume;
    }

    private static string MovedLocation(string source)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        return new FileInfo(full).LinkTarget is null ? full : Path.GetDirectoryName(full) ?? full;
    }
}
