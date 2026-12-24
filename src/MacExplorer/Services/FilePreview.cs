using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace MacExplorer.Services;

public sealed record FilePreview(string? Text = null, Bitmap? Image = null, string? Note = null);

/// <summary>Reads just enough of a file to show what it is, always off the UI thread.</summary>
public static class FilePreviewLoader
{
    public const int MaxTextBytes = 256 * 1024;
    private const int MaxImageWidth = 1200;
    private const long MaxImagePixels = 200_000_000;

    public static Task<FilePreview> LoadAsync(string path, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var info = new FileInfo(path);
        // Pipes and devices also report no length; opening one could block forever.
        if (info.Length == 0) return new FilePreview(Note: "Empty file");
        return LoadImage(path, cancellationToken) ?? LoadText(path, info.Length, cancellationToken);
    }, cancellationToken);

    private static FilePreview? LoadImage(string path, CancellationToken cancellationToken)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" or ".ico"))
            return null;
        int width, height;
        using (var codec = SKCodec.Create(path))
        {
            if (codec is null) return null;
            (width, height) = (codec.Info.Width, codec.Info.Height);
        }
        var note = $"{width} × {height} pixels";
        if ((long)width * height > MaxImagePixels) return new FilePreview(Note: $"{note} — too large to preview");
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = File.OpenRead(path);
        return new FilePreview(Image: width > MaxImageWidth ? Bitmap.DecodeToWidth(stream, MaxImageWidth) : new Bitmap(stream), Note: note);
    }

    private static FilePreview LoadText(string path, long length, CancellationToken cancellationToken)
    {
        var buffer = new byte[(int)Math.Min(length, MaxTextBytes)];
        int read;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        cancellationToken.ThrowIfCancellationRequested();
        var hasByteOrderMark = read >= 2 && (buffer[0], buffer[1]) is (0xFF, 0xFE) or (0xFE, 0xFF);
        if (!hasByteOrderMark && buffer.AsSpan(0, read).Contains((byte)0)) return new FilePreview(Note: "No preview available");
        using var reader = new StreamReader(new MemoryStream(buffer, 0, read), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return new FilePreview(reader.ReadToEnd(), Note: length > read ? $"Showing the first {read / 1024} KB" : null);
    }
}
