using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MacExplorer.Services;

internal static class ArchivePaths
{
    /// <summary>The path below the destination folder. Throws for an entry that points outside it.</summary>
    public static string Relative(string entryPath)
    {
        var parts = entryPath.Split('/');
        if (parts.Contains(".."))
            throw new InvalidOperationException($"“{entryPath}” points outside the destination folder. Nothing was extracted.");
        return string.Join('/', parts.Where(part => part is not ("" or ".")));
    }

    public static bool IsSelected(string entryPath, IReadOnlyList<string>? selected) => selected is not { Count: > 0 } || selected.Any(path =>
        entryPath.TrimEnd('/') == path.TrimEnd('/') || entryPath.StartsWith(path.TrimEnd('/') + "/", StringComparison.Ordinal));

    public static bool IsTaken(string path) => Path.Exists(path) || new FileInfo(path).LinkTarget is not null;
}
