using System;
using System.Collections.Generic;
using System.Linq;

namespace MacExplorer.Services;

public sealed class FileOperationCompletedEventArgs : EventArgs
{
    public IReadOnlyCollection<string> AffectedDirectories { get; }
    public FileOperationCompletedEventArgs(IEnumerable<string> affectedDirectories)
        => AffectedDirectories = Array.AsReadOnly(affectedDirectories.Distinct(PathSafety.Comparer).ToArray());
}
