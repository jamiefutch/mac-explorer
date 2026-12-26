using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace MacExplorer.Services;

public readonly record struct ThumbnailKey(string Path, DateTime Modified, long Size);

/// <summary>A cached thumbnail. The bitmap is null when the file cannot be shown.</summary>
public sealed class Thumbnail
{
    internal Thumbnail(ThumbnailKey key, Bitmap? bitmap) => (Key, Bitmap) = (key, bitmap);
    internal ThumbnailKey Key { get; }
    public Bitmap? Bitmap { get; }
    internal int Uses { get; set; }
    internal bool IsEvicted { get; set; }
    internal long Bytes => Bitmap is null ? 0 : 4L * Bitmap.PixelSize.Width * Bitmap.PixelSize.Height;
}

/// <summary>Decodes thumbnails in the background. Call it from one thread, normally the UI thread.</summary>
public sealed class ThumbnailService
{
    public const int MaxWidth = 184;
    public const int MaxHeight = 176;
    private const long MaxImagePixels = 200_000_000;
    private const int MaxEntries = 5_000;
    private readonly Dictionary<ThumbnailKey, LinkedListNode<Thumbnail>> _cache = new();
    private readonly LinkedList<Thumbnail> _recent = new();
    private readonly SemaphoreSlim _workers;
    private readonly long _limit;
    private readonly Func<string, Bitmap?> _decode;

    public static ThumbnailService Shared { get; } = new();

    public ThumbnailService(long limit = 64 * 1024 * 1024, int workers = 3, Func<string, Bitmap?>? decode = null)
    {
        _limit = limit;
        _workers = new SemaphoreSlim(workers, workers);
        _decode = decode ?? Decode;
    }

    public long CachedBytes { get; private set; }

    public Thumbnail? TryAcquire(ThumbnailKey key)
    {
        if (!_cache.TryGetValue(key, out var node)) return null;
        _recent.Remove(node);
        _recent.AddFirst(node);
        node.Value.Uses++;
        return node.Value;
    }

    public async Task<Thumbnail> AcquireAsync(ThumbnailKey key, CancellationToken cancellationToken)
    {
        if (TryAcquire(key) is { } cached) return cached;
        await _workers.WaitAsync(cancellationToken);
        Bitmap? bitmap;
        try
        {
            if (TryAcquire(key) is { } finished) return finished;
            bitmap = await Task.Run(() => TryDecode(key.Path), CancellationToken.None);
        }
        finally { _workers.Release(); }
        if (TryAcquire(key) is { } other)
        {
            bitmap?.Dispose();
            return other;
        }
        var thumbnail = new Thumbnail(key, bitmap) { Uses = 1 };
        _cache[key] = _recent.AddFirst(thumbnail);
        CachedBytes += thumbnail.Bytes;
        Trim();
        return thumbnail;
    }

    public void Release(Thumbnail thumbnail)
    {
        if (--thumbnail.Uses == 0 && thumbnail.IsEvicted) thumbnail.Bitmap?.Dispose();
    }

    private void Trim()
    {
        while ((CachedBytes > _limit || _cache.Count > MaxEntries) && _recent.Last is { } last)
        {
            var thumbnail = last.Value;
            _recent.RemoveLast();
            _cache.Remove(thumbnail.Key);
            CachedBytes -= thumbnail.Bytes;
            thumbnail.IsEvicted = true;
            if (thumbnail.Uses == 0) thumbnail.Bitmap?.Dispose();
        }
    }

    private Bitmap? TryDecode(string path)
    {
        try { return _decode(path); }
        catch (Exception ex)
        {
            Serilog.Log.Debug(ex, "Unable to load the thumbnail of {FilePath}", path);
            return null;
        }
    }

    internal static Bitmap? Decode(string path)
    {
        if (ItemProperties.IsOnlyInCloud(path)) return null;
        int width, height;
        using (var codec = SKCodec.Create(path))
        {
            if (codec is null) return null;
            (width, height) = (codec.Info.Width, codec.Info.Height);
        }
        if (width <= 0 || height <= 0 || (long)width * height > MaxImagePixels) return null;
        using var stream = File.OpenRead(path);
        var target = TargetSize(width, height);
        if (target.Width == width) return new Bitmap(stream);
        return target.Width == MaxWidth ? Bitmap.DecodeToWidth(stream, MaxWidth) : Bitmap.DecodeToHeight(stream, MaxHeight);
    }

    internal static (int Width, int Height) TargetSize(int width, int height)
    {
        var scale = Math.Min(1, Math.Min((double)MaxWidth / width, (double)MaxHeight / height));
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }
}
