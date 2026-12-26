using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace MacExplorer.Dialogs;

internal sealed class TextSelectionGroup
{
    private readonly Window _window;
    private readonly SelectableTextBlock[][] _rows;
    private readonly SelectableTextBlock[] _blocks;
    private (int Block, int Index)? _anchor;

    private TextSelectionGroup(Window window, SelectableTextBlock[][] rows)
    {
        _window = window;
        _rows = rows;
        _blocks = rows.SelectMany(row => row).ToArray();
    }

    public static void Attach(Window window, params SelectableTextBlock[][] rows)
    {
        var group = new TextSelectionGroup(window, rows);
        foreach (var block in group._blocks)
        {
            KeyboardNavigation.SetIsTabStop(block, false);
            block.Background = Avalonia.Media.Brushes.Transparent;
            block.AddHandler(InputElement.PointerPressedEvent, group.OnPressed, RoutingStrategies.Bubble, true);
            block.AddHandler(InputElement.PointerMovedEvent, group.OnMoved, RoutingStrategies.Bubble, true);
            block.AddHandler(InputElement.PointerReleasedEvent, (_, _) => group._anchor = null, RoutingStrategies.Bubble, true);
            block.AddHandler(SelectableTextBlock.CopyingToClipboardEvent, group.OnCopying);
        }
        window.AddHandler(InputElement.KeyDownEvent, group.OnKeyDown, RoutingStrategies.Tunnel);
    }

    public string SelectedText => string.Join(Environment.NewLine, _rows
        .Select(row => string.Join('\t', row.Select(Selected).Where(text => text.Length > 0)))
        .Where(text => text.Length > 0));

    private static string Selected(SelectableTextBlock block)
    {
        var text = block.Text ?? string.Empty;
        var start = Math.Clamp(Math.Min(block.SelectionStart, block.SelectionEnd), 0, text.Length);
        var end = Math.Clamp(Math.Max(block.SelectionStart, block.SelectionEnd), 0, text.Length);
        return text[start..end];
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not SelectableTextBlock block || !e.GetCurrentPoint(block).Properties.IsLeftButtonPressed) return;
        var index = Array.IndexOf(_blocks, block);
        foreach (var other in _blocks.Where(other => other != block)) other.ClearSelection();
        _anchor = (index, block.SelectionStart);
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_anchor is not { } anchor || !e.GetCurrentPoint(_window).Properties.IsLeftButtonPressed) return;
        var target = Find(e.GetPosition(_window));
        if (target.Block == anchor.Block) target = (target.Block, _blocks[anchor.Block].SelectionEnd);
        var (from, to) = target.CompareTo(anchor) < 0 ? (target, anchor) : (anchor, target);
        for (var i = 0; i < _blocks.Length; i++)
        {
            if (i < from.Block || i > to.Block)
            {
                _blocks[i].ClearSelection();
                continue;
            }
            if (from.Block == to.Block) continue;
            _blocks[i].SelectionStart = i == from.Block ? from.Index : 0;
            _blocks[i].SelectionEnd = i == to.Block ? to.Index : _blocks[i].Text?.Length ?? 0;
        }
    }

    private (int Block, int Index) Find(Point point)
    {
        var nearest = _blocks.Select((block, index) => (Index: index, Bounds: new Rect(block.TranslatePoint(default, _window) ?? default, block.Bounds.Size)))
            .OrderBy(item => Distance(point.Y, item.Bounds.Top, item.Bounds.Bottom))
            .ThenBy(item => Distance(point.X, item.Bounds.Left, item.Bounds.Right))
            .First();
        var inside = point - nearest.Bounds.Position;
        var hit = _blocks[nearest.Index].TextLayout.HitTestPoint(new Point(Math.Max(0, inside.X), Math.Max(0, inside.Y)));
        return (nearest.Index, Math.Clamp(hit.TextPosition, 0, _blocks[nearest.Index].Text?.Length ?? 0));
    }

    private static double Distance(double value, double start, double end) => value < start ? start - value : value > end ? value - end : 0;

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var keys = Application.Current?.PlatformSettings?.HotkeyConfiguration;
        if (keys is null) return;
        if (keys.SelectAll.Any(gesture => gesture.Matches(e)))
        {
            foreach (var block in _blocks) block.SelectAll();
            e.Handled = true;
        }
        else if (keys.Copy.Any(gesture => gesture.Matches(e))) e.Handled = Copy();
    }

    private void OnCopying(object? sender, RoutedEventArgs e) => e.Handled = Copy();

    private bool Copy()
    {
        var text = SelectedText;
        if (text.Length == 0 || _window.Clipboard is not { } clipboard) return false;
        _ = CopyAsync(clipboard, text);
        return true;
    }

    private static async System.Threading.Tasks.Task CopyAsync(IClipboard clipboard, string text)
    {
        try { await clipboard.SetTextAsync(text); }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Unable to copy the selected text"); }
    }
}
