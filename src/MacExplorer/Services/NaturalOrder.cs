using System;
using System.Collections.Generic;
using System.Globalization;

namespace MacExplorer.Services;

public sealed class NaturalOrder : IComparer<string>
{
    private readonly StringComparer _comparer = StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    public static NaturalOrder Instance { get; } = new();

    public int Compare(string? left, string? right)
    {
        var order = _comparer.Compare(left, right);
        return order != 0 ? order : string.CompareOrdinal(left, right);
    }
}
