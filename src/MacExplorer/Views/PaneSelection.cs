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

/// <summary>Keeps the selection of the visible view and of the browser the same, and moves it with the keyboard.</summary>
internal sealed class PaneSelection(FolderPaneView pane)
{
    private TypeAhead _typeAhead = new(TimeProvider.System);
    private bool _selectionSyncQueued;

    /// <summary>Set while code changes what the views select, so that it is not taken for a choice of the user.</summary>
    public bool IsSyncing { get; set; }
    public int AnchorIndex { get; set; } = -1;
    public int TargetIndex { get; set; } = -1;
    public TimeProvider TypeAheadClock { set => _typeAhead = new TypeAhead(value); }
    public void ClearTypeAhead() => _typeAhead.Clear();

    public void BrowserSelectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        pane.QuickLook.OnSelectionChanged();
        // A VM Select All may emit one notification per item. Coalesce the burst
        // instead of repeatedly restoring an ever-growing visual selection.
        if (IsSyncing || _selectionSyncQueued) return;
        _selectionSyncQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _selectionSyncQueued = false;
            SyncFromBrowser();
        });
    }

    public void SyncFromBrowser()
    {
        if (IsSyncing) return;
        IsSyncing = true;
        try { RestoreVisibleSelection(SelectedPaths()); }
        finally { IsSyncing = false; }
    }

    public void RestoreVisibleSelection(HashSet<string> paths)
    {
        var selection = pane.VisibleSelection;
        selection.Clear();
        if (pane.Browser is null) return;
        foreach (var item in pane.Browser.Files.Where(item => paths.Contains(item.Path))) selection.Add(item);
    }

    public void SelectionChanged(Control source)
    {
        if (IsSyncing || pane.Browser is null || !ReferenceEquals(source, pane.VisibleView)) return;
        // Snapshot first: the VM can synchronously notify while updating its collection.
        var selected = pane.VisibleSelection.Cast<FileSystemObject>().ToArray();
        IsSyncing = true;
        try { pane.Browser.SetSelectedItems(selected); }
        finally { IsSyncing = false; }
    }

    public void SelectSingle(FileSystemObject item)
    {
        IsSyncing = true;
        try
        {
            pane.VisibleSelection.Clear();
            pane.VisibleSelection.Add(item);
            if (pane.VisibleView is DataGrid grid) grid.SelectedItem = item;
            else if (pane.VisibleView is ListBox box) box.SelectedItem = item;
        }
        finally { IsSyncing = false; }
        SelectionChanged(pane.VisibleView);
        pane.ScrollItemIntoView(item);
    }

    public void SelectRange(int fromIndex, int toIndex)
    {
        var items = pane.GetDisplayItems();
        if (items.Count == 0) return;
        fromIndex = Math.Clamp(fromIndex, 0, items.Count - 1);
        toIndex = Math.Clamp(toIndex, 0, items.Count - 1);
        var start = Math.Min(fromIndex, toIndex);
        var end = Math.Max(fromIndex, toIndex);
        IsSyncing = true;
        try
        {
            pane.VisibleSelection.Clear();
            for (var i = start; i <= end; i++)
            {
                pane.VisibleSelection.Add(items[i]);
            }
        }
        finally { IsSyncing = false; }
        SelectionChanged(pane.VisibleView);
        pane.ScrollItemIntoView(items[toIndex]);
    }

    public async Task OnKeyDownAsync(KeyEventArgs e)
    {
        var top = TopLevel.GetTopLevel(pane);
        var focused = top?.FocusManager?.GetFocusedElement() as Control;
        if (focused is TextBox or NumericUpDown or ComboBox
            || focused?.GetVisualAncestors().Any(c => c is TextBox or NumericUpDown or ComboBox) == true)
            return;

        var items = pane.GetDisplayItems();
        if (items.Count == 0) return;

        // Shift + Up/Down (Requirement 2 & 3: select multiple items)
        if (e.KeyModifiers == KeyModifiers.Shift && (e.Key == Key.Up || e.Key == Key.Down))
        {
            if (AnchorIndex < 0 || AnchorIndex >= items.Count)
            {
                var cur = pane.VisibleSelection.Cast<FileSystemObject>().FirstOrDefault();
                AnchorIndex = cur is not null ? Math.Max(0, items.IndexOf(cur)) : 0;
                TargetIndex = AnchorIndex;
            }
            else if (TargetIndex < 0 || TargetIndex >= items.Count)
            {
                TargetIndex = AnchorIndex;
            }

            if (e.Key == Key.Down)
                TargetIndex = Math.Min(items.Count - 1, TargetIndex + 1);
            else if (e.Key == Key.Up)
                TargetIndex = Math.Max(0, TargetIndex - 1);

            SelectRange(AnchorIndex, TargetIndex);
            e.Handled = true;
            return;
        }

        // Shift + Left/Right in Icon view
        if (pane.ViewModeIndex == 2 && e.KeyModifiers == KeyModifiers.Shift && (e.Key == Key.Left || e.Key == Key.Right))
        {
            if (AnchorIndex < 0 || AnchorIndex >= items.Count)
            {
                var cur = pane.VisibleSelection.Cast<FileSystemObject>().FirstOrDefault();
                AnchorIndex = cur is not null ? Math.Max(0, items.IndexOf(cur)) : 0;
                TargetIndex = AnchorIndex;
            }
            else if (TargetIndex < 0 || TargetIndex >= items.Count)
            {
                TargetIndex = AnchorIndex;
            }

            if (e.Key == Key.Right)
                TargetIndex = Math.Min(items.Count - 1, TargetIndex + 1);
            else if (e.Key == Key.Left)
                TargetIndex = Math.Max(0, TargetIndex - 1);

            SelectRange(AnchorIndex, TargetIndex);
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers == KeyModifiers.None && MoveSelection(e.Key))
        {
            e.Handled = true;
            return;
        }

        // Home and End keys
        if (e.KeyModifiers == KeyModifiers.None && (e.Key == Key.Home || e.Key == Key.End))
        {
            int target = e.Key == Key.Home ? 0 : items.Count - 1;
            AnchorIndex = target;
            TargetIndex = target;
            SelectSingle(items[target]);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape) _typeAhead.Clear();
        if (App.QuickLook is not null && e.KeyModifiers == KeyModifiers.None && e.Key == Key.Space && !_typeAhead.IsActive)
        {
            if (focused is Button || !pane.VisibleView.IsKeyboardFocusWithin) return;
            e.Handled = true;
            await pane.QuickLook.ToggleAsync();
            return;
        }
        if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.Space && !_typeAhead.IsActive)
        {
            if (TargetIndex >= 0 && TargetIndex < items.Count)
            {
                var item = items[TargetIndex];
                IsSyncing = true;
                try
                {
                    if (pane.VisibleSelection.Cast<FileSystemObject>().Any(x => x.Path == item.Path))
                    {
                        var match = pane.VisibleSelection.Cast<FileSystemObject>().FirstOrDefault(x => x.Path == item.Path);
                        if (match is not null) pane.VisibleSelection.Remove(match);
                    }
                    else
                    {
                        pane.VisibleSelection.Add(item);
                    }
                }
                finally { IsSyncing = false; }
                SelectionChanged(pane.VisibleView);
                e.Handled = true;
                return;
            }
        }
    }

    public bool MoveSelection(Key key)
    {
        var step = key switch
        {
            Key.Up => -1, Key.Down => 1,
            Key.Left when pane.ViewModeIndex == 2 => -1, Key.Right when pane.ViewModeIndex == 2 => 1, _ => 0
        };
        var items = pane.GetDisplayItems();
        if (step == 0 || items.Count == 0) return false;
        var current = pane.VisibleSelection.Cast<FileSystemObject>().FirstOrDefault();
        var index = current is null ? -1 : items.IndexOf(current);
        var next = index < 0 ? (step > 0 ? 0 : items.Count - 1) : Math.Clamp(index + step, 0, items.Count - 1);
        AnchorIndex = next;
        TargetIndex = next;
        SelectSingle(items[next]);
        return true;
    }

    public void OnTypeAhead(object? sender, TextInputEventArgs e)
    {
        if (e.Handled || e.Source is TextBox || string.IsNullOrEmpty(e.Text) || e.Text.Any(char.IsControl)) return;
        if (string.IsNullOrWhiteSpace(e.Text) && !_typeAhead.IsActive) return;
        var items = pane.GetDisplayItems();
        var current = pane.VisibleSelection.Cast<FileSystemObject>().FirstOrDefault();
        var target = _typeAhead.Find(e.Text, items.Select(item => item.Name).ToArray(), current is null ? -1 : items.IndexOf(current));
        e.Handled = true;
        if (target < 0) return;
        AnchorIndex = target;
        TargetIndex = target;
        SelectSingle(items[target]);
    }

    public FileSystemObject? SelectedMatch(FileSystemObject item) =>
        pane.VisibleSelection.Cast<FileSystemObject>().FirstOrDefault(selected => PathSafety.Comparer.Equals(selected.Path, item.Path));

    public void ClearSelection()
    {
        AnchorIndex = -1;
        TargetIndex = -1;
        IsSyncing = true;
        try { pane.VisibleSelection.Clear(); }
        finally { IsSyncing = false; }
        SelectionChanged(pane.VisibleView);
    }

    public HashSet<string> SelectedPaths() => new(
        pane.Browser?.SelectedItems.Select(item => item.Path) ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
}
