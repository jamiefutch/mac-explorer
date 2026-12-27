using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Controls.Shapes;
using MacExplorer.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;

namespace MacExplorer.Views;

/// <summary>The columns of the Details view: which are shown, how wide they are, and in what order.</summary>
internal sealed class DetailsColumns(DataGrid details)
{
    private DataGridColumnHeader? _pressedHeader;
    private double _pressedHeaderX;

    private List<ColumnLayout> _columnLayout = [];

    /// <summary>The user resized or moved a column.</summary>
    public event EventHandler? LayoutChanged;

    public void Attach()
    {
        details.AddHandler(InputElement.PointerPressedEvent, OnDetailsPointerPressed, RoutingStrategies.Bubble, true);
        details.AddHandler(InputElement.PointerReleasedEvent, (_, _) => { if (_pressedHeader is not null) CheckLayout(); }, RoutingStrategies.Bubble, true);
        details.ColumnReordered += (_, _) => CheckLayout();
        _columnLayout = GetLayout();
        details.AddHandler(InputElement.DoubleTappedEvent, OnDetailsDoubleTapped, RoutingStrategies.Bubble, true);
    }

    public List<ColumnLayout> GetLayout() => details.Columns.OrderBy(column => column.DisplayIndex)
        .Where(column => column.SortMemberPath is not null)
        .Select(column => new ColumnLayout
        {
            Id = column.SortMemberPath, IsShare = column.Width.IsStar,
            // The grid narrows fixed columns without changing the width that was asked for.
            Width = column.Width.IsStar || !column.IsVisible || column.ActualWidth <= 0 ? column.Width.Value : column.ActualWidth
        }).ToList();

    public void ApplyLayout(IReadOnlyList<ColumnLayout> layout)
    {
        var index = 0;
        foreach (var saved in layout)
        {
            if (details.Columns.FirstOrDefault(column => column.SortMemberPath == saved.Id) is not { } column) continue;
            column.Width = new DataGridLength(saved.IsShare ? saved.Width : Math.Max(saved.Width, column.MinWidth),
                saved.IsShare ? DataGridLengthUnitType.Star : DataGridLengthUnitType.Pixel);
            column.DisplayIndex = index++;
        }
        _columnLayout = GetLayout();
    }

    private void CheckLayout() => Dispatcher.UIThread.Post(() =>
    {
        var layout = GetLayout();
        if (layout.SequenceEqual(_columnLayout)) return;
        _columnLayout = layout;
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }, DispatcherPriority.Background);

    private HashSet<string> _visibleColumns = new(ExplorerColumnCatalog.Defaults, StringComparer.Ordinal);

    public void Show(IEnumerable<string>? visibleColumns, bool showsLocation)
    {
        if (visibleColumns is not null) _visibleColumns = new HashSet<string>(visibleColumns, StringComparer.Ordinal);
        foreach (var column in details.Columns)
            column.IsVisible = column.SortMemberPath switch
            {
                ExplorerColumnCatalog.Name => true,
                ExplorerColumnCatalog.Location => showsLocation,
                var id => _visibleColumns.Contains(id)
            };
    }

    private void OnDetailsDoubleTapped(object? sender, RoutedEventArgs e)
    {
        var source = e.Source as Control;
        var header = source is DataGridColumnHeader direct ? direct : source?.GetVisualAncestors().OfType<DataGridColumnHeader>().FirstOrDefault();
        if (header is null || header.Bounds.Width <= 0 || !ReferenceEquals(header, _pressedHeader)) return;
        var column = details.Columns.FirstOrDefault(candidate => candidate.Header?.ToString() == header.Content?.ToString());
        if (column is null) return;
        // The DataGrid resize grip occupies the trailing edge; double taps elsewhere remain header sorting.
        if (_pressedHeaderX < header.Bounds.Width - 8 || _pressedHeaderX > header.Bounds.Width + 1) return;
        column.Width = new DataGridLength(MeasureColumnContent(column, header));
        CheckLayout();
        e.Handled = true;
    }

    private void OnDetailsPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var source = e.Source as Control;
        _pressedHeader = source is DataGridColumnHeader direct ? direct : source?.GetVisualAncestors().OfType<DataGridColumnHeader>().FirstOrDefault();
        _pressedHeaderX = _pressedHeader is null ? double.NaN : e.GetPosition(_pressedHeader).X;
    }

    private double MeasureColumnContent(DataGridColumn column, DataGridColumnHeader header)
    {
        var fontSize = header.FontSize > 0 ? header.FontSize : 12;
        var fontFamily = header.FontFamily;
        var measure = new TextBlock { FontFamily = fontFamily, FontSize = fontSize };
        var widest = MeasureText(measure, column.Header?.ToString() ?? string.Empty);
        var id = column.SortMemberPath;
        if (id is null) return Math.Max(column.MinWidth, widest + 24);

        if (details.ItemsSource is IEnumerable listedItems)
        foreach (var item in listedItems.OfType<FileSystemObject>())
        {
            var text = id switch
            {
                ExplorerColumnCatalog.Name => item.Name,
                ExplorerColumnCatalog.DateModified => item.DateModified.ToString("g"),
                ExplorerColumnCatalog.Type => item.Type,
                ExplorerColumnCatalog.Size => item.SizeText,
                ExplorerColumnCatalog.DateCreated => item.DateCreated.ToString("g"),
                ExplorerColumnCatalog.DateAccessed => item.DateAccessed.ToString("g"),
                ExplorerColumnCatalog.Path => item.Path,
                ExplorerColumnCatalog.Location => item.Location,
                ExplorerColumnCatalog.Extension => item.Extension,
                ExplorerColumnCatalog.Attributes => item.Attributes.ToString(),
                _ => string.Empty
            };
            var adornment = id == ExplorerColumnCatalog.Name ? 56 : 20;
            widest = Math.Max(widest, MeasureText(measure, text) + adornment);
        }

        return Math.Max(column.MinWidth, Math.Ceiling(widest + 4));
    }

    private static double MeasureText(TextBlock measure, string text)
    {
        measure.Text = text;
        measure.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return measure.DesiredSize.Width;
    }
}
