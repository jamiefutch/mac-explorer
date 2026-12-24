using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using MacExplorer.Models;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

/// <summary>Shows the selected file. A newer selection always cancels and outranks an older load.</summary>
public partial class PreviewViewModel : ViewModelBase, IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(120);
    private CancellationTokenSource? _loading;
    private (string? Path, DateTime Modified) _shown;

    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _details = "Select a file to preview it.";
    [ObservableProperty] private string? _note;
    [ObservableProperty] private string? _text;
    [ObservableProperty] private Bitmap? _image;

    public Task Show(FileSystemObject? item)
    {
        if (_shown == (item?.Path, item?.DateModified ?? default)) return Task.CompletedTask;
        _shown = (item?.Path, item?.DateModified ?? default);
        _loading?.Cancel();
        _loading = null;
        SetContent(new FilePreview());
        Title = item?.Name ?? string.Empty;
        Details = item is null ? "Select a file to preview it."
            : $"{item.Type}{(item.IsFolder ? string.Empty : $" · {item.DisplaySize}")}\nModified {item.DateModified:g}";
        if (item is null || item.IsFolder) return Task.CompletedTask;
        _loading = new CancellationTokenSource();
        return LoadAsync(item.Path, _loading.Token);
    }

    private async Task LoadAsync(string path, CancellationToken cancellationToken)
    {
        FilePreview preview;
        try
        {
            // Holding an arrow key passes over many files; only read the one it stops on.
            await Task.Delay(Debounce, cancellationToken);
            preview = await FilePreviewLoader.LoadAsync(path, cancellationToken);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { preview = new FilePreview(Note: $"No preview available: {ex.Message}"); }
        if (cancellationToken.IsCancellationRequested) preview.Image?.Dispose();
        else SetContent(preview);
    }

    private void SetContent(FilePreview preview)
    {
        var previous = Image;
        (Text, Image, Note) = (preview.Text, preview.Image, preview.Note);
        previous?.Dispose();
    }

    public void Dispose()
    {
        _loading?.Cancel();
        SetContent(new FilePreview());
    }
}
