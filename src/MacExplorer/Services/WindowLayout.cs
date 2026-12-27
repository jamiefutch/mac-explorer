using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;

namespace MacExplorer.Services;

/// <summary>Size and position of a window that is neither maximized nor full screen.</summary>
public sealed record WindowLayout
{
    public int X { get; init; }
    public int Y { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
    public bool IsMaximized { get; init; }

    private const int MinVisibleWidth = 100;
    private const int TitleBarHeight = 28;

    /// <summary>Fit into the connected screens. The position is null when the title bar would be out of reach.</summary>
    public (PixelPoint? Position, Size Size) Fit(IReadOnlyList<(PixelRect Area, double Scaling)> screens, Size smallest)
    {
        var size = new Size(Clean(Width, smallest.Width), Clean(Height, smallest.Height));
        if (screens.Count == 0) return (null, size);
        var home = screens.Where(screen => IsReachable(screen.Area, Scale(screen.Scaling))).Cast<(PixelRect Area, double Scaling)?>().FirstOrDefault();
        var (area, factor) = home ?? screens[0];
        factor = Scale(factor);
        var fitted = new Size(Math.Clamp(size.Width, smallest.Width, Math.Max(smallest.Width, area.Width / factor)),
            Math.Clamp(size.Height, smallest.Height, Math.Max(smallest.Height, area.Height / factor)));
        return (home is null ? null : new PixelPoint(X, Y), fitted);

        bool IsReachable(PixelRect screen, double scaling)
        {
            var title = new PixelRect(X, Y, (int)Math.Min(size.Width * scaling, 100_000), (int)(TitleBarHeight * scaling));
            return Y >= screen.Y && screen.Intersect(title) is var visible && visible.Width >= MinVisibleWidth * scaling && visible.Height >= title.Height;
        }
        static double Clean(double value, double fallback) => double.IsFinite(value) && value > 0 ? value : fallback;
        static double Scale(double value) => value > 0 ? value : 1;
    }
}

/// <summary>One Details column. The list order is the display order.</summary>
public sealed record ColumnLayout
{
    public string Id { get; init; } = string.Empty;
    public double Width { get; init; }
    /// <summary>The width is a share of the free space instead of a fixed size.</summary>
    public bool IsShare { get; init; }

    internal static List<ColumnLayout> Valid(IEnumerable<ColumnLayout>? columns) => (columns ?? [])
        .Where(column => column is not null && double.IsFinite(column.Width) && column.Width > 0 && column.Width <= 5_000
            && (column.Id == ExplorerColumnCatalog.Location || ExplorerColumnCatalog.All.Any(known => known.Id == column.Id)))
        .DistinctBy(column => column.Id).ToList();
}
