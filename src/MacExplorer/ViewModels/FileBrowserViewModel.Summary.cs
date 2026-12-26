using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using MacExplorer.Models;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

public partial class FileBrowserViewModel
{
    private string? _selectionSummary;
    private int _freeSpaceRequest;
    private string _freeSpacePath = string.Empty;

    [ObservableProperty] private string _freeSpaceText = string.Empty;

    internal Func<string, long?> ReadFreeSpace { get; set; } = path =>
        new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(path)! : path).AvailableFreeSpace;

    public string SelectionSummary => _selectionSummary ??= Summarize();

    public bool IsChangingSelection => _suppressSelection;

    private void InvalidateSummary()
    {
        _selectionSummary = null;
        OnPropertyChanged(nameof(SelectionSummary));
    }

    private string Summarize()
    {
        if (string.IsNullOrWhiteSpace(CurrentPath)) return string.Empty;
        if (SelectedItems.Count == 0) return Files.Count == 1 ? "1 item" : $"{Files.Count:N0} items";
        long bytes = 0;
        var (measured, folders, incomplete) = (0, 0, false);
        foreach (var item in SelectedItems)
        {
            if (!item.IsFolder) bytes += item.Size;
            else if (item.MeasuredSize is { } size)
            {
                bytes += size.Bytes;
                incomplete |= size.UnreadableFolders > 0;
            }
            else { folders++; continue; }
            measured++;
        }
        var text = $"{SelectedItems.Count:N0} of {Files.Count:N0} selected";
        if (measured == 0) return text;
        text += $", {(incomplete ? "≥ " : string.Empty)}{FileSystemObject.FormatBytes(bytes)}";
        return folders == 0 ? text : $"{text} + {folders:N0} {(folders == 1 ? "folder" : "folders")}";
    }

    public async Task RefreshFreeSpaceAsync()
    {
        var path = CurrentPath;
        if (_disposed || string.IsNullOrWhiteSpace(path)) return;
        var request = ++_freeSpaceRequest;
        if (!PathSafety.Comparer.Equals(path, _freeSpacePath)) FreeSpaceText = string.Empty;
        _freeSpacePath = path;
        var read = ReadFreeSpace;
        var bytes = IsShowingReleasedVolume ? null : await Task.Run(() =>
        {
            try { return read(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
        });
        if (_disposed || request != _freeSpaceRequest) return;
        FreeSpaceText = bytes is { } free ? $"{FileSystemObject.FormatBytes(free)} free" : string.Empty;
    }
}
