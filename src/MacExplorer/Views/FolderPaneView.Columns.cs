using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Threading;
using MacExplorer.Services;

namespace MacExplorer.Views;

public partial class FolderPaneView
{
    private List<ColumnLayout> _columnLayout = [];

    /// <summary>The user resized or moved a column.</summary>
    internal event EventHandler? ColumnLayoutChanged;

    internal List<ColumnLayout> GetColumnLayout() => _details.Columns.OrderBy(column => column.DisplayIndex)
        .Where(column => column.SortMemberPath is not null)
        .Select(column => new ColumnLayout
        {
            Id = column.SortMemberPath, IsShare = column.Width.IsStar,
            // The grid narrows fixed columns without changing the width that was asked for.
            Width = column.Width.IsStar || !column.IsVisible || column.ActualWidth <= 0 ? column.Width.Value : column.ActualWidth
        }).ToList();

    internal void ApplyColumnLayout(IReadOnlyList<ColumnLayout> layout)
    {
        var index = 0;
        foreach (var saved in layout)
        {
            if (_details.Columns.FirstOrDefault(column => column.SortMemberPath == saved.Id) is not { } column) continue;
            column.Width = new DataGridLength(saved.IsShare ? saved.Width : Math.Max(saved.Width, column.MinWidth),
                saved.IsShare ? DataGridLengthUnitType.Star : DataGridLengthUnitType.Pixel);
            column.DisplayIndex = index++;
        }
        _columnLayout = GetColumnLayout();
    }

    private void CheckColumnLayout() => Dispatcher.UIThread.Post(() =>
    {
        var layout = GetColumnLayout();
        if (layout.SequenceEqual(_columnLayout)) return;
        _columnLayout = layout;
        ColumnLayoutChanged?.Invoke(this, EventArgs.Empty);
    }, DispatcherPriority.Background);
}
