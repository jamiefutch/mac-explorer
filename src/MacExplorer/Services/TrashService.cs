using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace MacExplorer.Services;

/// <summary>Finds the user's Trash and remembers where Mac Explorer's own trashed items came from.</summary>
public sealed class TrashService
{
    private sealed record Entry(string TrashPath, string OriginalPath, DateTime Created, DateTime Trashed);

    private const int MaxEntries = 5_000;
    private readonly string _logPath;
    private readonly Func<IEnumerable<string>> _otherFolders;
    private readonly Lock _gate = new();
    private Dictionary<string, Entry>? _entries;

    public TrashService(string trashPath, string logPath, Func<IEnumerable<string>>? otherFolders = null)
    {
        TrashPath = PathSafety.FullPath(trashPath);
        _logPath = logPath;
        _otherFolders = otherFolders ?? (() => []);
    }

    public string TrashPath { get; }

    /// <summary>The Trash of the current user, or null where Mac Explorer does not support it.</summary>
    public static TrashService? CreateDefault()
    {
        if (!OperatingSystem.IsMacOS()) return null;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacExplorer");
        return new TrashService(Path.Combine(home, ".Trash"), Path.Combine(data, "trash.json"), () => OtherTrashFolders(home));
    }

    // Network shares are left out, because a disconnected one can block for minutes.
    private static IEnumerable<string> OtherTrashFolders(string home)
    {
        yield return Path.Combine(home, "Library", "Mobile Documents", "com~apple~CloudDocs", ".Trash");
        if (ItemProperties.ReadStatus(home) is not { } status) yield break;
        foreach (var volume in VolumeReader.Read().Where(volume => volume.Ejection == DriveEjection.DiskutilEject))
            yield return Path.Combine(volume.Path, ".Trashes", status.User.ToString());
    }

    public bool IsTrash(string path) => !string.IsNullOrWhiteSpace(path) && PathSafety.Comparer.Equals(path, TrashPath);

    public bool IsInTrash(string path)
    {
        for (var current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
            if (IsTrash(current) || Path.GetFileName(current) is ".Trash" or ".Trashes") return true;
        return false;
    }

    public IReadOnlyList<string> Folders() => [.. _otherFolders().Prepend(TrashPath).Where(Directory.Exists)];

    public void Record(string originalPath, string trashPath)
    {
        lock (_gate)
        {
            var entries = Load();
            entries[trashPath] = new Entry(trashPath, originalPath, Created(trashPath), DateTime.UtcNow);
            foreach (var old in entries.Values.OrderByDescending(entry => entry.Trashed).Skip(MaxEntries).ToArray())
                entries.Remove(old.TrashPath);
            Save(entries.Values);
        }
    }

    /// <summary>Where an item was before Mac Explorer moved it, or the folder around it, to the Trash.</summary>
    public string? OriginalOf(string path)
    {
        lock (_gate)
        {
            var entries = Load();
            for (var current = path; !string.IsNullOrEmpty(current) && !IsTrash(current); current = Path.GetDirectoryName(current))
            {
                // Finder may have put a different item with the same name there since.
                if (!entries.TryGetValue(current, out var entry) || Created(current) != entry.Created) continue;
                return current == path ? entry.OriginalPath : Path.Combine(entry.OriginalPath, Path.GetRelativePath(current, path));
            }
            return null;
        }
    }

    private static DateTime Created(string path)
    {
        try { return File.GetCreationTimeUtc(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return default; }
    }

    private Dictionary<string, Entry> Load()
    {
        if (_entries is not null) return _entries;
        var saved = new Dictionary<string, Entry>(PathSafety.Comparer);
        try
        {
            if (File.Exists(_logPath))
                foreach (var entry in JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(_logPath)) ?? []) saved[entry.TrashPath] = entry;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Serilog.Log.Warning(ex, "Unable to read the original locations of trashed items");
        }
        return _entries = saved;
    }

    private void Save(IEnumerable<Entry> entries)
    {
        var temporary = $"{_logPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(entries));
            File.Move(temporary, _logPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Serilog.Log.Warning(ex, "Unable to save the original location of a trashed item");
        }
    }
}
