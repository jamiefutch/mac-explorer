using System;
using System.Collections.Generic;
using System.Linq;

namespace MacExplorer.Services;

/// <summary>
/// One visited location. Selection is stored as paths, not item references:
/// listings are re-enumerated on every visit, so only paths survive.
/// </summary>
public sealed class HistoryEntry
{
    public HistoryEntry(string path) => Path = path;

    public string Path { get; }

    public string[] SelectedPaths { get; private set; } = Array.Empty<string>();

    public void RecordSelection(IEnumerable<string> paths) => SelectedPaths = paths.ToArray();
}

public class NavigationHistoryService
{
    private readonly Stack<HistoryEntry> _backStack = new Stack<HistoryEntry>();
    private readonly Stack<HistoryEntry> _forwardStack = new Stack<HistoryEntry>();
    private HistoryEntry? _current;

    public HistoryEntry? Current => _current;

    public bool CanGoBack => _backStack.Count > 0;
    public bool CanGoForward => _forwardStack.Count > 0;

    public HistoryEntry? PeekBack() => CanGoBack ? _backStack.Peek() : null;
    public HistoryEntry? PeekForward() => CanGoForward ? _forwardStack.Peek() : null;

    /// <summary>
    /// Snapshots the current entry's selection so a later Back/Forward can
    /// restore it. A no-op before the first navigation.
    /// </summary>
    public void RecordSelection(IEnumerable<string> paths) => _current?.RecordSelection(paths);

    public void NavigateTo(string path)
    {
        if (_current != null && PathSafety.Comparer.Equals(_current.Path, path)) return;
        if (_current != null)
        {
            _backStack.Push(_current);
        }
        _current = new HistoryEntry(path);
        _forwardStack.Clear();
    }

    public HistoryEntry? GoBack()
    {
        if (!CanGoBack) return _current;
        _forwardStack.Push(_current!);
        _current = _backStack.Pop();
        return _current;
    }

    public HistoryEntry? GoForward()
    {
        if (!CanGoForward) return _current;
        _backStack.Push(_current!);
        _current = _forwardStack.Pop();
        return _current;
    }

    public void Clear()
    {
        _backStack.Clear();
        _forwardStack.Clear();
        _current = null;
    }
}
