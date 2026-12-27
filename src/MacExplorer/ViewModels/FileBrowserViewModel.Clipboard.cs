using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MacExplorer.Dialogs;
using MacExplorer.Models;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

/// <summary>Copy and Cut, and what the clipboard holds.</summary>
public partial class FileBrowserViewModel
{
    private long _clipboardGeneration;
    private bool _hasClipboard;

    [RelayCommand(CanExecute = nameof(CanOperateOnSelection))]
    private async Task CopyAsync()
    {
        var paths = SelectedItems.Select(x => x.Path).ToArray();
        try { await _clipboardService.CopyAsync(paths); StatusMessage = $"Copied {paths.Length} items"; }
        catch (Exception ex)
        {
            StatusMessage = $"Copy failed: {ex.Message}";
            await NotifyOperationFailureAsync("Copy failed", StatusMessage);
        }
    }
    [RelayCommand(CanExecute = nameof(CanOperateOnSelection))]
    private async Task CutAsync()
    {
        var paths = SelectedItems.Select(x => x.Path).ToArray();
        try { await _clipboardService.CutAsync(paths); StatusMessage = $"Cut {paths.Length} items"; }
        catch (Exception ex)
        {
            StatusMessage = $"Cut failed: {ex.Message}";
            await NotifyOperationFailureAsync("Cut failed", StatusMessage);
        }
    }
    private void OnClipboardChanged(object? sender, EventArgs args)
    {
        if (Avalonia.Application.Current == null || Dispatcher.UIThread.CheckAccess()) RunInBackground(UpdateClipboardAsync, "Clipboard refresh");
        else Dispatcher.UIThread.Post(() => RunInBackground(UpdateClipboardAsync, "Clipboard refresh"));
    }
    private async Task UpdateClipboardAsync()
    {
        var generation = ++_clipboardGeneration;
        try
        {
            var paths = (await _clipboardService.GetClipboardPathsAsync()).ToArray();
            var cut = _clipboardService.GetClipboardOperation() == ClipboardOperation.Cut;
            if (generation != _clipboardGeneration) return;
            _hasClipboard = paths.Length > 0;
            var selected = new HashSet<string>(paths, PathSafety.Comparer);
            foreach (var item in Files.Concat(_listing).Distinct()) item.IsCut = cut && selected.Contains(item.Path);
            NotifyAvailability();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Clipboard unavailable");
            _hasClipboard = false;
            NotifyAvailability();
            StatusMessage = $"Clipboard unavailable: {ex.Message}";
        }
    }

    public Task RefreshClipboardAvailabilityAsync() => UpdateClipboardAsync();
}
