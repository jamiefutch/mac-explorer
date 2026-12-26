using System;
using System.Collections;
using System.Collections.Generic;
using MacExplorer.Models;

namespace MacExplorer.Services;

public sealed class FoldersFirstComparer(string column, bool descending) : IComparer<FileSystemObject>
{
    public int Compare(FileSystemObject? left, FileSystemObject? right)
    {
        if (left is null || right is null) return 0;
        var order = right.OpensAsFolder.CompareTo(left.OpensAsFolder);
        if (order != 0) return order;
        order = CompareColumn(left, right);
        if (order != 0) return descending ? -order : order;
        order = NaturalOrder.Instance.Compare(left.Name, right.Name);
        return order != 0 ? order : string.CompareOrdinal(left.Path, right.Path);
    }

    private int CompareColumn(FileSystemObject left, FileSystemObject right) => column switch
    {
        ExplorerColumnCatalog.DateModified => left.DateModified.CompareTo(right.DateModified),
        ExplorerColumnCatalog.Type => CompareText(left.Type, right.Type),
        ExplorerColumnCatalog.Size => left.Size.CompareTo(right.Size),
        ExplorerColumnCatalog.DateCreated => left.DateCreated.CompareTo(right.DateCreated),
        ExplorerColumnCatalog.DateAccessed => left.DateAccessed.CompareTo(right.DateAccessed),
        ExplorerColumnCatalog.Path => NaturalOrder.Instance.Compare(left.Path, right.Path),
        ExplorerColumnCatalog.Location => NaturalOrder.Instance.Compare(left.Location, right.Location),
        ExplorerColumnCatalog.Extension => CompareText(left.Extension, right.Extension),
        ExplorerColumnCatalog.Attributes => left.Attributes.CompareTo(right.Attributes),
        _ => NaturalOrder.Instance.Compare(left.Name, right.Name)
    };

    private static int CompareText(string? left, string? right) => StringComparer.CurrentCultureIgnoreCase.Compare(left, right);
}

public sealed class ColumnSortComparer(string column) : IComparer
{
    private FoldersFirstComparer _comparer = new(column, false);

    public string Column => column;

    public bool Descending
    {
        get;
        set
        {
            field = value;
            _comparer = new FoldersFirstComparer(column, value);
        }
    }

    public int Compare(object? x, object? y) => Descending
        ? _comparer.Compare(y as FileSystemObject, x as FileSystemObject)
        : _comparer.Compare(x as FileSystemObject, y as FileSystemObject);
}
