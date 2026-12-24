using System;
using System.Collections;
using System.Collections.Generic;
using MacExplorer.Models;

namespace MacExplorer.Services;

/// <summary>Folders first, then by name.</summary>
public sealed class FolderNameComparer : IComparer, IComparer<FileSystemObject>
{
    public int Compare(object? x, object? y) => Compare(x as FileSystemObject, y as FileSystemObject);

    public int Compare(FileSystemObject? left, FileSystemObject? right)
    {
        if (left is null || right is null) return 0;
        var foldersFirst = right.IsFolder.CompareTo(left.IsFolder);
        return foldersFirst != 0 ? foldersFirst : StringComparer.CurrentCultureIgnoreCase.Compare(left.Name, right.Name);
    }
}
