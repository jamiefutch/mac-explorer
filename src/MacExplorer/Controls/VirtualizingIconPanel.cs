using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;

namespace MacExplorer.Controls;

/// <summary>A wrapping grid of equally sized cells that creates containers only for the visible rows.</summary>
public sealed class VirtualizingIconPanel : VirtualizingPanel
{
    private const int BufferRows = 1;
    private readonly Dictionary<object, Stack<Control>> _pool = new();
    private readonly Dictionary<Control, object?> _recycleKeys = new();
    private Dictionary<int, Control> _realized = new();
    private Size _cell;
    private Rect _viewport;
    private (int First, int Last) _range = (0, -1);
    private int _columns;
    private int _pinnedIndex = -1;
    private bool _measuring;

    public VirtualizingIconPanel() => EffectiveViewportChanged += OnViewportChanged;

    protected override Size MeasureOverride(Size availableSize)
    {
        var items = Items;
        if (items.Count == 0 || ItemContainerGenerator is null)
        {
            RecycleExcept(_ => false);
            _range = (0, -1);
            return default;
        }
        _measuring = true;
        try
        {
            if (_cell == default)
            {
                var sample = Realize(items, 0);
                sample.Measure(Size.Infinity);
                _cell = sample.DesiredSize;
                if (_cell.Width <= 0 || _cell.Height <= 0) return _cell = default;
            }
            var columns = double.IsInfinity(availableSize.Width) ? items.Count
                : Math.Max(1, (int)Math.Floor(availableSize.Width / _cell.Width + 0.001));
            if (_columns > 0 && columns != _columns) KeepPosition(items.Count);
            _columns = columns;
            var range = RangeFor(_viewport, items.Count);
            RecycleExcept(index => index >= range.First && index <= range.Last || index == _pinnedIndex);
            for (var index = range.First; index <= range.Last; index++) Realize(items, index);
            if (_pinnedIndex >= 0 && _pinnedIndex < items.Count) Realize(items, _pinnedIndex);
            foreach (var container in _realized.Values) container.Measure(_cell);
            _range = range;
            var rows = (items.Count + columns - 1) / columns;
            return new Size(Math.Min(items.Count, columns) * _cell.Width, rows * _cell.Height);
        }
        finally { _measuring = false; }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var (index, container) in _realized) container.Arrange(CellAt(index));
        return finalSize;
    }

    protected override Control? ScrollIntoView(int index)
    {
        if (_measuring || index < 0 || index >= Items.Count || !IsEffectivelyVisible) return null;
        _pinnedIndex = index;
        try
        {
            InvalidateMeasure();
            UpdateLayout();
            if (_columns == 0) return null;
            this.BringIntoView(CellAt(index));
            UpdateLayout();
            return ContainerFromIndex(index);
        }
        finally { _pinnedIndex = -1; }
    }

    protected override Control? ContainerFromIndex(int index) => _realized.GetValueOrDefault(index);

    protected override int IndexFromContainer(Control container)
    {
        foreach (var (index, realized) in _realized)
            if (ReferenceEquals(realized, container)) return index;
        return -1;
    }

    protected override IEnumerable<Control> GetRealizedContainers() =>
        _realized.OrderBy(entry => entry.Key).Select(entry => entry.Value).ToArray();

    protected override IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        var count = Items.Count;
        var current = from is Control control ? IndexFromContainer(control) : -1;
        if (count == 0 || (current < 0 && direction is not (NavigationDirection.First or NavigationDirection.Last))) return null;
        var target = direction switch
        {
            NavigationDirection.First => 0,
            NavigationDirection.Last => count - 1,
            NavigationDirection.Next or NavigationDirection.Right => current + 1,
            NavigationDirection.Previous or NavigationDirection.Left => current - 1,
            NavigationDirection.Up => current - _columns,
            NavigationDirection.Down => current + _columns,
            _ => -1
        };
        if (wrap) target = target < 0 ? count - 1 : target >= count ? 0 : target;
        return target < 0 || target >= count || target == current ? from : ScrollIntoView(target);
    }

    protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
    {
        InvalidateMeasure();
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                Shift(e.NewStartingIndex, 0, e.NewItems!.Count);
                break;
            case NotifyCollectionChangedAction.Remove:
                Shift(e.OldStartingIndex, e.OldItems!.Count, 0);
                break;
            case NotifyCollectionChangedAction.Replace:
                Shift(e.OldStartingIndex, e.OldItems!.Count, e.NewItems!.Count);
                break;
            default:
                foreach (var index in _realized.Keys.ToArray()) Recycle(index);
                break;
        }
    }

    protected override void OnItemsControlChanged(ItemsControl? oldValue)
    {
        base.OnItemsControlChanged(oldValue);
        _realized.Clear();
        _recycleKeys.Clear();
        _pool.Clear();
        (_cell, _columns, _range) = (default, 0, (0, -1));
    }

    private Rect CellAt(int index) =>
        new(index % _columns * _cell.Width, index / _columns * _cell.Height, _cell.Width, _cell.Height);

    private (int First, int Last) RangeFor(Rect viewport, int count)
    {
        var first = Math.Max(0, (int)Math.Floor(viewport.Top / _cell.Height) - BufferRows);
        var last = (int)Math.Ceiling(viewport.Bottom / _cell.Height) - 1 + BufferRows;
        var lastRow = (count - 1) / _columns;
        first = Math.Min(first, lastRow);
        last = Math.Clamp(last, first, lastRow);
        return (first * _columns, Math.Min(count, (last + 1) * _columns) - 1);
    }

    private void OnViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        _viewport = e.EffectiveViewport.Intersect(new Rect(Bounds.Size));
        if (_columns > 0 && Items.Count > 0 && RangeFor(_viewport, Items.Count) != _range) InvalidateMeasure();
    }

    private void KeepPosition(int count)
    {
        if (_viewport.Height <= 0) return;
        var showsSelection = ItemsControl is SelectingItemsControl { SelectedIndex: >= 0 and var selected } && _viewport.Intersects(CellAt(selected));
        if (!showsSelection && _viewport.Top <= 0) return;
        var anchor = showsSelection ? ((SelectingItemsControl)ItemsControl!).SelectedIndex : (int)Math.Ceiling(_viewport.Top / _cell.Height) * _columns;
        if (anchor < count) Dispatcher.UIThread.Post(() => ScrollIntoView(anchor), DispatcherPriority.Loaded);
    }

    private Control Realize(IReadOnlyList<object?> items, int index)
    {
        if (_realized.TryGetValue(index, out var existing)) return existing;
        var generator = ItemContainerGenerator!;
        var item = items[index];
        Control container;
        if (!generator.NeedsContainer(item, index, out var key)) (container, key) = ((Control)item!, null);
        else if (key is not null && _pool.TryGetValue(key, out var pooled) && pooled.TryPop(out var reused)) container = reused;
        else container = generator.CreateContainer(item, index, key);
        generator.PrepareItemContainer(container, item, index);
        AddInternalChild(container);
        generator.ItemContainerPrepared(container, item, index);
        _recycleKeys[container] = key;
        _realized[index] = container;
        return container;
    }

    private void RecycleExcept(Func<int, bool> keep)
    {
        var active = ItemsControl is { } owner ? KeyboardNavigation.GetTabOnceActiveElement(owner) : null;
        foreach (var (index, container) in _realized.ToArray())
            if (!keep(index) && index < Items.Count && !container.IsKeyboardFocusWithin && !ReferenceEquals(active, container) || index >= Items.Count)
                Recycle(index);
    }

    private void Recycle(int index)
    {
        if (!_realized.Remove(index, out var container)) return;
        Recycle(container);
    }

    private void Recycle(Control container)
    {
        ItemContainerGenerator?.ClearItemContainer(container);
        RemoveInternalChild(container);
        if (!_recycleKeys.Remove(container, out var key) || key is null) return;
        if (!_pool.TryGetValue(key, out var pooled)) _pool[key] = pooled = new Stack<Control>();
        pooled.Push(container);
    }

    private void Shift(int start, int removed, int added)
    {
        var shifted = new Dictionary<int, Control>();
        foreach (var (index, container) in _realized)
        {
            if (index < start) shifted[index] = container;
            else if (index < start + removed) Recycle(container);
            else
            {
                var moved = index - removed + added;
                shifted[moved] = container;
                if (moved != index) ItemContainerGenerator?.ItemContainerIndexChanged(container, index, moved);
            }
        }
        _realized = shifted;
    }
}
