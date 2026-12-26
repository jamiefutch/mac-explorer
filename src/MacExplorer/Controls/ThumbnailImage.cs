using System;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using MacExplorer.Models;
using MacExplorer.Services;

namespace MacExplorer.Controls;

/// <summary>Shows the thumbnail of a file once it is loaded, and stops loading when it leaves the screen.</summary>
public sealed class ThumbnailImage : Image
{
    public static readonly StyledProperty<FileSystemObject?> ItemProperty =
        AvaloniaProperty.Register<ThumbnailImage, FileSystemObject?>(nameof(Item));
    public static readonly DirectProperty<ThumbnailImage, bool> HasThumbnailProperty =
        AvaloniaProperty.RegisterDirect<ThumbnailImage, bool>(nameof(HasThumbnail), image => image.HasThumbnail);
    private CancellationTokenSource? _loading;
    private Thumbnail? _shown;
    private bool _hasThumbnail;
    private bool _isAttached;

    internal ThumbnailService Service { get; set; } = ThumbnailService.Shared;

    public FileSystemObject? Item
    {
        get => GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    public bool HasThumbnail
    {
        get => _hasThumbnail;
        private set => SetAndRaise(HasThumbnailProperty, ref _hasThumbnail, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        Load();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _isAttached = false;
        Clear();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemProperty) Load();
    }

    private async void Load()
    {
        Clear();
        if (!_isAttached || Item is not { HasImagePreview: true } item) return;
        var service = Service;
        var key = new ThumbnailKey(item.Path, item.DateModified, item.Size);
        if (service.TryAcquire(key) is { } cached)
        {
            Show(cached);
            return;
        }
        var loading = _loading = new CancellationTokenSource();
        try
        {
            var thumbnail = await service.AcquireAsync(key, loading.Token);
            if (loading.IsCancellationRequested) service.Release(thumbnail);
            else Show(thumbnail);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Unable to show a thumbnail"); }
    }

    private void Show(Thumbnail thumbnail)
    {
        _shown = thumbnail;
        Source = thumbnail.Bitmap;
        HasThumbnail = thumbnail.Bitmap is not null;
    }

    private void Clear()
    {
        _loading?.Cancel();
        _loading = null;
        Source = null;
        HasThumbnail = false;
        if (_shown is not null) Service.Release(_shown);
        _shown = null;
    }
}
