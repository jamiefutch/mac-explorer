using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacExplorer.Controls;
using MacExplorer.Models;
using MacExplorer.Services;
using SkiaSharp;
using Xunit;

namespace MacExplorer.Tests.Services;

public class ThumbnailServiceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Picture(TemporaryDirectory temp, string name, int width, int height)
    {
        var path = Path.Combine(temp.Path, name);
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Teal);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 80);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private static ThumbnailKey Key(string path, long size = 1) => new(path, default, size);
    private static Bitmap Blank() => new WriteableBitmap(new PixelSize(100, 100), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);

    [AvaloniaTheory]
    [InlineData(1600, 1200, 184, 138)]
    [InlineData(300, 1200, 44, 176)]
    [InlineData(40, 30, 40, 30)]
    public void PicturesAreDecodedAtThumbnailSize(int width, int height, int expectedWidth, int expectedHeight)
    {
        using var temp = new TemporaryDirectory();
        using var bitmap = ThumbnailService.Decode(Picture(temp, "a.jpg", width, height));
        Assert.NotNull(bitmap);
        Assert.InRange(bitmap.PixelSize.Width, 1, ThumbnailService.MaxWidth);
        Assert.Equal((expectedWidth, expectedHeight), ThumbnailService.TargetSize(width, height));
    }

    [AvaloniaFact]
    public async Task ThumbnailsAreCachedUntilTheFileChanges()
    {
        var decoded = 0;
        var service = new ThumbnailService(decode: _ => { Interlocked.Increment(ref decoded); return Blank(); });
        var first = await service.AcquireAsync(Key("a"), Token);
        Assert.Same(first, await service.AcquireAsync(Key("a"), Token));
        Assert.Equal(1, decoded);
        Assert.NotSame(first, await service.AcquireAsync(Key("a", size: 2), Token));
        Assert.Equal(2, decoded);
    }

    [AvaloniaFact]
    public async Task TheCacheStaysWithinItsLimitAndKeepsPicturesInUse()
    {
        var service = new ThumbnailService(limit: 100_000, decode: _ => Blank());
        var used = await service.AcquireAsync(Key("used"), Token);
        for (var i = 0; i < 20; i++)
        {
            service.Release(await service.AcquireAsync(Key($"{i}"), Token));
            Assert.InRange(service.CachedBytes, 0, 100_000);
        }
        Assert.Equal(100, used.Bitmap!.PixelSize.Width);
        service.Release(used);
        Assert.Null(service.TryAcquire(Key("used")));
    }

    [AvaloniaFact]
    public async Task WaitingWorkCanBeCancelled()
    {
        var started = 0;
        using var gate = new ManualResetEventSlim();
        var service = new ThumbnailService(workers: 1, decode: _ => { Interlocked.Increment(ref started); gate.Wait(); return null; });
        var running = service.AcquireAsync(Key("a"), Token);
        using var left = new CancellationTokenSource();
        var waiting = Enumerable.Range(0, 50).Select(i => service.AcquireAsync(Key($"b{i}"), left.Token)).ToArray();
        left.Cancel();
        foreach (var task in waiting) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        gate.Set();
        await running;
        Assert.Equal(1, started);
    }

    [AvaloniaFact]
    public async Task ADamagedPictureKeepsTheFileIconAndIsReadOnce()
    {
        using var temp = new TemporaryDirectory();
        var decoded = 0;
        var service = new ThumbnailService(decode: path => { decoded++; return ThumbnailService.Decode(path); });
        var damaged = temp.File("damaged.jpg", "not a picture");
        var good = Picture(temp, "good.jpg", 400, 300);
        var images = new[] { damaged, good, damaged }.Select(path => new ThumbnailImage { Service = service, Item = new FileItem(path) }).ToArray();
        var panel = new StackPanel();
        var window = new Window { Content = panel };
        try
        {
            window.Show();
            foreach (var image in images)
            {
                panel.Children.Add(image);
                for (var i = 0; i < 300 && decoded < (image == images[0] ? 1 : 2); i++) await Settle();
                for (var i = 0; i < 5; i++) await Settle();
            }
            Assert.Equal([false, true, false], images.Select(image => image.HasThumbnail));
            Assert.Equal(2, decoded);
            panel.Children.Clear();
            Assert.All(images, image => Assert.Null(image.Source));
        }
        finally { window.Close(); }

        static async Task Settle()
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, Token);
        }
    }
}
