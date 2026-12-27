using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using Avalonia.Headless.XUnit;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using SkiaSharp;
using Xunit;

namespace MacExplorer.Tests.ViewModels;

public class PreviewTests
{
    private static string Write(TemporaryDirectory temp, string name, byte[] content)
    {
        var path = Path.Combine(temp.Path, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    [AvaloniaFact]
    public async Task RecognizesTextByContentAndLimitsHowMuchIsRead()
    {
        using var temp = new TemporaryDirectory();
        var token = TestContext.Current.CancellationToken;
        Assert.Equal("héllo", (await FilePreviewLoader.LoadAsync(Write(temp, "Makefile", Encoding.UTF8.GetBytes("héllo")), token)).Text);
        Assert.Equal("wide", (await FilePreviewLoader.LoadAsync(Write(temp, "utf16.txt", Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("wide")).ToArray()), token)).Text);
        var binary = await FilePreviewLoader.LoadAsync(Write(temp, "x.bin", new byte[] { 1, 0, 2 }), token);
        Assert.Null(binary.Text);
        Assert.NotNull(binary.Note);
        Assert.Equal("Empty file", (await FilePreviewLoader.LoadAsync(Write(temp, "empty", Array.Empty<byte>()), token)).Note);
        var large = await FilePreviewLoader.LoadAsync(Write(temp, "big.log", Enumerable.Repeat((byte)'a', FilePreviewLoader.MaxTextBytes * 2).ToArray()), token);
        Assert.Equal(FilePreviewLoader.MaxTextBytes, large.Text!.Length);
        Assert.Contains("first", large.Note);
    }

    [AvaloniaFact]
    public async Task ShowsImagesWithTheirSizeAndToleratesDamagedOnes()
    {
        using var temp = new TemporaryDirectory();
        using var bitmap = new SKBitmap(3, 2);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var preview = await FilePreviewLoader.LoadAsync(Write(temp, "a.png", png.ToArray()), TestContext.Current.CancellationToken);
        Assert.NotNull(preview.Image);
        Assert.Contains("3 × 2", preview.Note);
        var damaged = await FilePreviewLoader.LoadAsync(Write(temp, "b.png", new byte[] { 0, 1, 2 }), TestContext.Current.CancellationToken);
        Assert.Null(damaged.Image);
        Assert.NotNull(damaged.Note);
    }

    [AvaloniaFact]
    public async Task MacDrawsTypesThatTheAppCannotRead()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Needs macOS.");
        using var temp = new TemporaryDirectory();
        var pdf = Write(temp, "a.pdf", Encoding.ASCII.GetBytes("""
            %PDF-1.1
            1 0 obj <</Type/Catalog/Pages 2 0 R>> endobj
            2 0 obj <</Type/Pages/Kids[3 0 R]/Count 1/MediaBox[0 0 200 100]>> endobj
            3 0 obj <</Type/Page/Parent 2 0 R/Contents 4 0 R>> endobj
            4 0 obj <</Length 23>> stream
            1 0 0 rg 20 20 90 60 re f
            endstream endobj
            trailer <</Root 1 0 R>>
            """));
        var preview = await FilePreviewLoader.LoadAsync(pdf, TestContext.Current.CancellationToken);
        Assert.Null(preview.Text);
        Assert.NotNull(preview.Image);
        var thumbnail = await MacThumbnail.CreateAsync(pdf, 400, TestContext.Current.CancellationToken);
        using (var image = SKBitmap.Decode(thumbnail)) Assert.Equal(2.0, (double)image.Width / image.Height, 0.1);
        File.Delete(thumbnail!);
    }

    [AvaloniaFact]
    public async Task AFileThatIsOnlyInTheCloudIsNotRead()
    {
        var preview = await FilePreviewLoader.LoadAsync("/missing/file.txt", _ => true, TestContext.Current.CancellationToken);
        Assert.Contains("Not downloaded", preview.Note);
    }

    [AvaloniaFact]
    public async Task ANewerSelectionWinsAndClearingRemovesThePreview()
    {
        using var temp = new TemporaryDirectory();
        var first = new FileItem(Write(temp, "1.txt", Encoding.UTF8.GetBytes("first")));
        var second = new FileItem(Write(temp, "2.txt", Encoding.UTF8.GetBytes("second")));
        using var preview = new PreviewViewModel();
        await Task.WhenAll(preview.Show(first), preview.Show(second));
        Assert.Equal(("2.txt", "second"), (preview.Title, preview.Text));
        await preview.Show(null);
        Assert.Null(preview.Text);
    }
}
