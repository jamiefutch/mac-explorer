using System;
using System.Collections.Generic;
using System.Linq;

namespace MacExplorer.Services;

/// <summary>Stable identifiers and defaults for Details view columns.</summary>
public static class ExplorerColumnCatalog
{
    public const string Name = "Name";
    public const string DateModified = "DateModified";
    public const string Type = "Type";
    public const string Size = "Size";
    public const string DateCreated = "DateCreated";
    public const string DateAccessed = "DateAccessed";
    public const string Path = "Path";
    public const string Extension = "Extension";
    public const string Attributes = "Attributes";
    /// <summary>Shown only with search results, so it cannot be chosen or saved.</summary>
    public const string Location = "Location";

    public static IReadOnlyList<(string Id, string Header)> All { get; } = new[]
    {
        (Name, "Name"), (DateModified, "Date modified"), (Type, "Type"), (Size, "Size"),
        (DateCreated, "Date created"), (DateAccessed, "Date accessed"), (Path, "Path"),
        (Extension, "Extension"), (Attributes, "Attributes")
    };

    public static List<string> Defaults { get; } = new() { Name, DateModified, Type, Size };

    public static List<string> Normalize(IEnumerable<string>? columns)
    {
        var requested = new HashSet<string>(columns ?? Array.Empty<string>(), StringComparer.Ordinal);
        var normalized = All.Where(column => requested.Contains(column.Id)).Select(column => column.Id).ToList();
        if (normalized.Count == 0) return new List<string>(Defaults);
        if (!normalized.Contains(Name, StringComparer.Ordinal)) normalized.Insert(0, Name);
        return normalized;
    }
}
