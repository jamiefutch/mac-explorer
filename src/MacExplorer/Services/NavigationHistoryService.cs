using System.Collections.Generic;

namespace MacExplorer.Services;

public class NavigationHistoryService
{
    private readonly Stack<string> _backStack = new Stack<string>();
    private readonly Stack<string> _forwardStack = new Stack<string>();
    private string? _current;

    public string? Current => _current;

    public bool CanGoBack => _backStack.Count > 0;
    public bool CanGoForward => _forwardStack.Count > 0;

    public string? PeekBack() => CanGoBack ? _backStack.Peek() : null;
    public string? PeekForward() => CanGoForward ? _forwardStack.Peek() : null;

    public void NavigateTo(string path)
    {
        if (_current != null && PathSafety.Comparer.Equals(_current, path)) return;
        if (_current != null)
        {
            _backStack.Push(_current);
        }
        _current = path;
        _forwardStack.Clear();
    }

    public string? GoBack()
    {
        if (!CanGoBack) return _current;
        _forwardStack.Push(_current!);
        _current = _backStack.Pop();
        return _current;
    }

    public string? GoForward()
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
