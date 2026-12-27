using System;
using System.Collections.Generic;

namespace MacExplorer.Services;

public enum QuickLookKey { Left, Right, Down, Up }

/// <summary>The one system window that previews files.</summary>
public interface IQuickLook
{
    bool IsOpen { get; }
    /// <summary>Whoever showed something last.</summary>
    object? Owner { get; }
    /// <summary>The last argument receives arrow keys that are pressed while a single file is shown.</summary>
    void Show(object owner, IReadOnlyList<string> paths, Action<QuickLookKey> onKey);
    void Close();
}
