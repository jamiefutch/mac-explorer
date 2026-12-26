using System.Collections.Generic;
using System.Linq;

namespace MacExplorer.Services;

/// <summary>How a folder is shown. Without a path it is the general setting.</summary>
public sealed class FolderView
{
    public string Path { get; set; } = string.Empty;
    public int ViewModeIndex { get; set; }
    public string SortColumn { get; set; } = ExplorerColumnCatalog.Name;
    public bool SortDescending { get; set; }
    public List<string> VisibleColumns { get; set; } = new(ExplorerColumnCatalog.Defaults);

    public bool LooksLike(FolderView other) => ViewModeIndex == other.ViewModeIndex && SortColumn == other.SortColumn
        && SortDescending == other.SortDescending && VisibleColumns.SequenceEqual(other.VisibleColumns);

    internal static bool IsValid(FolderView? view) => view is { ViewModeIndex: >= 0 and <= 2, VisibleColumns: not null }
        && System.IO.Path.IsPathFullyQualified(view.Path ?? string.Empty)
        && ExplorerColumnCatalog.All.Any(column => column.Id == view.SortColumn);
}
