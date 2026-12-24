using System;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using MacExplorer.Models;
using MacExplorer.ViewModels;
using Serilog;

namespace MacExplorer.Converters;

/// <summary>Geometry resources, never a platform-dependent icon-font glyph.</summary>
public sealed class ExplorerIconConverter : IValueConverter
{
    private static readonly Lazy<ResourceInclude> Icons = new(() => new ResourceInclude(new Uri("avares://MacExplorer/"))
    {
        Source = new Uri("avares://MacExplorer/Styles/ExplorerResources.axaml")
    });
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is SidebarItem { ItemType: not SidebarItemType.Drive } sidebarItem) value = sidebarItem.Name;
        var key = value switch
        {
            SidebarItem => "IconDrive",
            FileSystemObject item => item.IsFolder ? "IconFolder" : "IconFile",
            "Home" => "IconHome",
            "Desktop" => "IconDesktop",
            "Downloads" => "IconDownload",
            "Pictures" => "IconPicture",
            "Music" => "IconMusic",
            "Movies" => "IconVideo",
            "iCloud Drive" => "IconCloud",
            "Documents" => "IconDocuments",
            _ => "IconFolder"
        };
        return Icons.Value.TryGetResource(key, null, out var resource) ? resource as Geometry : null;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class FileThumbnailConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || !File.Exists(path))
            return null;

        var extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp"))
            return null;

        try
        {
            return new Bitmap(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            Log.Warning(exception, "Unable to load file thumbnail for {FilePath}", path);
            return null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class BooleanNegationConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not true;
}

public sealed class ExplorerSizeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not FileSystemObject item || item.IsFolder) return string.Empty;
        return FormatSize(item.Size, culture);
    }

    internal static string FormatSize(long bytes, CultureInfo culture)
    {
        double size = Math.Max(0, bytes);
        string[] units = { "B", "KB", "MB", "GB", "TB", "PB" };
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return $"{size.ToString(unit == 0 ? "N0" : "N1", culture)} {units[unit]}";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class CutOpacityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? 0.45 : 1.0;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
