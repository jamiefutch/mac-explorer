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

/// <summary>Drags files out of a pane and takes files that are dropped on it.</summary>
internal sealed class PaneDragDrop(FolderPaneView pane, Border paneBorder)
{
    private Control? _dropTarget;
    private DragVolumeCache _dragVolumes = new(new VolumeLocator());
    private bool _isDragInside;
    private Point _dragStart;
    private FileSystemObject? _dragCandidate;
    private PointerPressedEventArgs? _dragTrigger;
    private Func<string, Task<IStorageItem?>>? _findStorageItem;

    public IVolumeLocator VolumeLocator { set => _dragVolumes = new DragVolumeCache(value); }
    public Func<string, Task<IStorageItem?>> FindStorageItem { get => _findStorageItem ?? FindStorageItemAsync; set => _findStorageItem = value; }

    public void Attach()
    {
        DragDrop.SetAllowDrop(pane, true);
        pane.AddHandler(DragDrop.DragEnterEvent, (_, _) => _isDragInside = true);
        pane.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        pane.AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        pane.AddHandler(DragDrop.DropEvent, OnDrop);
        pane.AddHandler(InputElement.PointerMovedEvent, OnPanePointerMoved, RoutingStrategies.Bubble, true);
    }

    /// <summary>A press may become a drag of this item, or of the selection it belongs to.</summary>
    public void Prepare(PointerPressedEventArgs e, FileSystemObject? item)
    {
        _dragStart = e.GetPosition(pane);
        _dragCandidate = item;
        _dragTrigger = e;
    }

    public void Cancel()
    {
        _dragCandidate = null;
        _dragTrigger = null;
    }

    public bool ExceedsThreshold(Point position) =>
        Math.Abs(position.X - _dragStart.X) >= 8 || Math.Abs(position.Y - _dragStart.Y) >= 8;

    private async void OnPanePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragCandidate is not { } candidate || pane.Browser is not { IsBusy: false } browser) return;
        var point = e.GetCurrentPoint(pane);
        if (!point.Properties.IsLeftButtonPressed) { _dragCandidate = null; pane.CancelPendingSelection(); return; }
        if (!ExceedsThreshold(e.GetPosition(pane))) return;
        _dragCandidate = null;
        pane.CancelPendingSelection();
        var selected = browser.SelectedItems.Any(item => PathSafety.Comparer.Equals(item.Path, candidate.Path))
            ? browser.SelectedItems.Select(item => item.Path).ToArray()
            : new[] { candidate.Path };
        e.Handled = true;
        if (_dragTrigger is not { } trigger) return;
        try
        {
            var transfer = await CreateDragAsync(selected);
            // Looking up the files can outlast the drag gesture.
            if (!ReferenceEquals(_dragTrigger, trigger)) return;
            _dragTrigger = null;
            var effect = await DragDrop.DoDragDropAsync(trigger, transfer, DragDropEffects.Move | DragDropEffects.Copy);
            if (effect != DragDropEffects.Move) return;
            await Task.Delay(500);
            if (!browser.IsBusy) await browser.RefreshIfAffectedAsync([browser.CurrentPath]);
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Unable to drag files"); }
    }

    /// <summary>One entry per file for other apps. The first also carries the private format, which marks an internal drag.</summary>
    private async Task<DataTransfer> CreateDragAsync(string[] paths)
    {
        var text = string.Join('\n', paths);
        var first = DataTransferItem.Create(FolderPaneView.DragPathsFormat, text);
        first.SetText(text);
        var transfer = new DataTransfer();
        transfer.Add(first);
        var isFirst = true;
        foreach (var path in paths)
        {
            if (await FindStorageItem(path) is not { } file) continue;
            if (isFirst) first.SetFile(file);
            else transfer.Add(DataTransferItem.CreateFile(file));
            isFirst = false;
        }
        return transfer;
    }

    private async Task<IStorageItem?> FindStorageItemAsync(string path)
    {
        if (TopLevel.GetTopLevel(pane)?.StorageProvider is not { } storage) return null;
        return System.IO.Directory.Exists(path)
            ? await storage.TryGetFolderFromPathAsync(path) : await storage.TryGetFileFromPathAsync(path);
    }

    private bool TryGetDropPaths(DragEventArgs e, out string[] paths, out bool external)
    {
        paths = Array.Empty<string>();
        external = false;
        var data = e.DataTransfer;
        if (data is null) return false;
        if (data.Contains(FolderPaneView.DragPathsFormat) && data.TryGetValue(FolderPaneView.DragPathsFormat) is string raw && !string.IsNullOrWhiteSpace(raw))
        {
            paths = raw.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            return paths.Length > 0;
        }
        try
        {
            var files = data.TryGetFiles()?.Select(file => file.TryGetLocalPath())
                .Where(path => !string.IsNullOrWhiteSpace(path)).Cast<string>().ToArray();
            if (files is { Length: > 0 })
            {
                paths = files;
                external = true;
                return true;
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Debug(ex, "Unable to read dropped files");
        }
        return false;
    }

    private string? DropTargetFolder(DragEventArgs e)
    {
        var visual = pane.GetVisualAt(e.GetPosition(pane));
        var item = FolderPaneView.ItemAt(visual);
        if (item is { OpensAsFolder: true }) return item.Path;
        return pane.Browser?.CurrentPath;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        SetDropTarget(null);
        if (pane.Browser is null || pane.Browser.IsBusy || !TryGetDropPaths(e, out var paths, out var external))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }
        var destination = DropTargetFolder(e);
        if (string.IsNullOrWhiteSpace(destination) || pane.Browser.IsInTrash)
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }
        var copy = external || e.KeyModifiers.HasFlag(KeyModifiers.Alt) || _dragVolumes.AnyCrossVolume(paths, destination);
        if (!CanDrop(paths, destination, copy))
        {
            e.DragEffects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        var visual = pane.GetVisualAt(e.GetPosition(pane));
        var container = visual?.GetVisualAncestors().Prepend(visual).OfType<Control>()
            .FirstOrDefault(control => control is DataGridRow or ListBoxItem);
        SetDropTarget(container?.DataContext is FileSystemObject { OpensAsFolder: true } ? container : paneBorder);
        e.DragEffects = copy ? DragDropEffects.Copy : DragDropEffects.Move;
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        OnDragLeave(sender, e);
        if (pane.Browser is null || pane.Browser.IsBusy || !TryGetDropPaths(e, out var paths, out var external)) return;
        var destination = DropTargetFolder(e);
        if (string.IsNullOrWhiteSpace(destination) || pane.Browser.IsInTrash) return;
        var copy = external || e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        if (!copy && _dragVolumes.AnyCrossVolume(paths, destination))
        {
            copy = true;
            paths = paths.Where(path => !DragVolumeCache.IsAlreadyIn(path, destination)).ToArray();
        }
        if (!CanDrop(paths, destination, copy)) { e.DragEffects = DragDropEffects.None; e.Handled = true; return; }
        e.DragEffects = copy ? DragDropEffects.Copy : DragDropEffects.Move;
        e.Handled = true;
        try { await pane.Browser.TransferPathsAsync(paths, destination, copy); }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Drop onto {Destination} failed", destination);
            pane.Browser.StatusMessage = $"Drop failed: {ex.Message}";
        }
    }

    private void OnDragLeave(object? sender, RoutedEventArgs e)
    {
        SetDropTarget(null);
        _isDragInside = false;
        Dispatcher.UIThread.Post(() => { if (!_isDragInside) _dragVolumes.Clear(); });
    }

    public void SetDropTarget(Control? target)
    {
        if (ReferenceEquals(_dropTarget, target)) return;
        _dropTarget?.Classes.Remove("dropTarget");
        _dropTarget = target;
        _dropTarget?.Classes.Add("dropTarget");
    }

    private static bool CanDrop(IEnumerable<string> paths, string destination, bool copy)
    {
        try
        {
            var dest = PathSafety.FullPath(destination);
            foreach (var path in paths)
            {
                var source = PathSafety.FullPath(path);
                PathSafety.EnsureNotRoot(source);
                PathSafety.EnsureOutside(source, dest);
                if (!copy && PathSafety.Comparer.Equals(System.IO.Path.GetDirectoryName(source), dest)) return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is System.IO.IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }
}
