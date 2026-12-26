using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MacExplorer.Services;

public sealed class TypeAhead(TimeProvider time)
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);
    private string _prefix = string.Empty;
    private long _lastInput;

    public bool IsActive => _prefix.Length > 0 && time.GetElapsedTime(_lastInput) < Pause;

    public void Clear() => _prefix = string.Empty;

    public int Find(string text, IReadOnlyList<string> names, int current)
    {
        var isNew = !IsActive;
        _prefix = isNew ? text : _prefix + text;
        _lastInput = time.GetTimestamp();
        if (names.Count == 0) return -1;

        var start = Math.Max(current, isNew ? -1 : 0);
        var found = Search(_prefix, names, isNew ? start + 1 : start);
        if (found >= 0) return found;
        var letters = StringInfo.GetTextElementEnumerator(_prefix);
        letters.MoveNext();
        var first = letters.GetTextElement();
        while (letters.MoveNext())
            if (!string.Equals(letters.GetTextElement(), first, StringComparison.CurrentCultureIgnoreCase)) return -1;
        return Search(first, names, current + 1);
    }

    private static int Search(string prefix, IReadOnlyList<string> names, int start)
    {
        for (var i = 0; i < names.Count; i++)
        {
            var index = (start + i) % names.Count;
            if (Matches(names[index], prefix)) return index;
        }
        return -1;
    }

    private static bool Matches(string name, string prefix) =>
        CultureInfo.CurrentCulture.CompareInfo.IsPrefix(name, prefix, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth);
}
