using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;

namespace MacExplorer.Services;

public static class GhosttyThemeMapper
{
    public static readonly IReadOnlyList<string> AllRoles = new[]
    {
        "Chrome", "Surface", "Sidebar", "Border", "Text", "Muted", "Accent", "Folder",
        "Raised", "StrongBorder", "Control", "Hover", "Pressed", "OverlayControl",
        "ScrollThumb", "AccentSolid", "OnAccent", "Selected", "OnSelected",
        "InactiveSelection", "Focus", "TextSelection", "OnTextSelection",
        "Danger", "DangerFill", "OnDanger"
    };

    public static ThemeDefinition Map(GhosttyPalette palette, string id, string group = "Ghostty")
    {
        var bg = palette.Background;
        var fg = palette.Foreground;
        var isDark = RelativeLuminance(bg) < 0.5;
        var basis = isDark ? "Dark" : "Light";

        var surface = bg;
        var chrome = isDark ? RexThemes.Mix(bg, Colors.White, 0.06) : RexThemes.Mix(bg, Colors.Black, 0.04);
        var sidebar = RexThemes.Mix(chrome, surface, 0.5);
        var raised = isDark ? RexThemes.Mix(bg, Colors.White, 0.10) : RexThemes.Mix(bg, Colors.White, 0.40);
        var overlayControl = isDark ? RexThemes.Mix(bg, Colors.White, 0.13) : RexThemes.Mix(bg, Colors.Black, 0.06);
        var border = RexThemes.Mix(bg, fg, 0.18);
        var strongBorder = RexThemes.Mix(bg, fg, 0.28);
        var scrollThumb = RexThemes.Mix(border, fg, 0.18);
        var muted = RexThemes.Mix(fg, bg, 0.35);

        Color PaletteOr(int index, Color fallback) =>
            palette.Palette.TryGetValue(index, out var c) ? c : fallback;

        var accent = PickAccent(palette, bg, fg);
        var accentSolid = accent;
        var onAccent = BestContrast(accentSolid, bg, Colors.Black, Colors.White);

        var folder = PaletteOr(3, isDark ? Color.Parse("#E5C07B") : Color.Parse("#A66B17"));
        var danger = PaletteOr(1, isDark ? Color.Parse("#E06C75") : Color.Parse("#C0392B"));
        var dangerFill = RexThemes.Mix(bg, danger, 0.18);
        var onDanger = BestContrast(dangerFill, fg, Colors.Black, Colors.White);

        var rawSelected = palette.SelectionBackground ?? RexThemes.Mix(bg, accent, 0.32);
        var selected = ColorsClose(rawSelected, fg) ? RexThemes.Mix(bg, rawSelected, 0.35) : rawSelected;
        var onSelected = palette.SelectionForeground ?? BestContrast(selected, fg, Colors.Black, Colors.White);
        if (ColorsClose(selected, bg))
        {
            selected = RexThemes.Mix(bg, accent, 0.25);
            onSelected = BestContrast(selected, fg, Colors.Black, Colors.White);
        }

        var textSelection = palette.SelectionBackground ?? accentSolid;
        var onTextSelection = palette.SelectionForeground ?? BestContrast(textSelection, bg, Colors.Black, Colors.White);

        var colors = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Chrome"] = ToHex(chrome),
            ["Surface"] = ToHex(surface),
            ["Sidebar"] = ToHex(sidebar),
            ["Border"] = ToHex(border),
            ["Text"] = ToHex(fg),
            ["Muted"] = ToHex(muted),
            ["Accent"] = ToHex(accent),
            ["Folder"] = ToHex(folder),
            ["Raised"] = ToHex(raised),
            ["StrongBorder"] = ToHex(strongBorder),
            ["Control"] = ToHexWithAlpha(fg, 0x0A),
            ["Hover"] = ToHexWithAlpha(fg, 0x14),
            ["Pressed"] = ToHexWithAlpha(fg, 0x22),
            ["OverlayControl"] = ToHex(overlayControl),
            ["ScrollThumb"] = ToHex(scrollThumb),
            ["AccentSolid"] = ToHex(accentSolid),
            ["OnAccent"] = ToHex(onAccent),
            ["Selected"] = ToHex(selected),
            ["OnSelected"] = ToHex(onSelected),
            ["InactiveSelection"] = ToHexWithAlpha(accent, 0x24),
            ["Focus"] = ToHex(accent),
            ["TextSelection"] = ToHex(textSelection),
            ["OnTextSelection"] = ToHex(onTextSelection),
            ["Danger"] = ToHex(danger),
            ["DangerFill"] = ToHex(dangerFill),
            ["OnDanger"] = ToHex(onDanger),
        };

        void EnsureContrast(string role, double minimum, params string[] backgrounds)
        {
            var foreground = Color.Parse(colors[role]);
            var surfaces = backgrounds.Select(b => Color.Parse(colors[b])).ToArray();
            var endpoints = new[] { Colors.Black, Colors.White };
            for (var percent = 0; percent <= 100; percent++)
            {
                foreach (var endpoint in endpoints)
                {
                    var candidate = RexThemes.Mix(foreground, endpoint, percent / 100.0);
                    if (surfaces.All(s => RexThemes.Contrast(candidate, s) >= minimum))
                    {
                        colors[role] = ToHex(candidate);
                        return;
                    }
                }
            }
        }

        EnsureContrast("Text", 4.5, "Chrome", "Surface", "Sidebar", "Raised");
        EnsureContrast("Muted", 4.5, "Chrome", "Surface", "Sidebar", "Raised", "OverlayControl");
        EnsureContrast("OnSelected", 4.5, "Selected");
        EnsureContrast("OnTextSelection", 4.5, "TextSelection");
        EnsureContrast("OnAccent", 4.5, "AccentSolid");
        EnsureContrast("OnDanger", 4.5, "DangerFill");
        EnsureContrast("Focus", 3.0, "Chrome", "Surface", "Sidebar", "Raised", "OverlayControl");
        EnsureContrast("Folder", 3.0, "Surface");

        return new ThemeDefinition
        {
            Id = id,
            Name = palette.Name,
            Base = basis,
            Group = group,
            Colors = colors
        };
    }

    private static Color PickAccent(GhosttyPalette palette, Color bg, Color fg)
    {
        if (palette.Palette.TryGetValue(4, out var blue) && RexThemes.Contrast(blue, bg) >= 2.2)
            return blue;
        if (palette.Palette.TryGetValue(12, out var brightBlue) && RexThemes.Contrast(brightBlue, bg) >= 2.2)
            return brightBlue;
        if (palette.CursorColor is { } cursor && RexThemes.Contrast(cursor, bg) >= 2.2)
            return cursor;
        if (palette.Palette.TryGetValue(6, out var cyan) && RexThemes.Contrast(cyan, bg) >= 2.2)
            return cyan;
        return fg;
    }

    private static Color BestContrast(Color background, params Color[] candidates) =>
        candidates.OrderByDescending(c => RexThemes.Contrast(c, background)).First();

    private static bool ColorsClose(Color a, Color b) =>
        Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 36;

    internal static double RelativeLuminance(Color c)
    {
        static double Linear(byte ch)
        {
            var v = ch / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
    }

    private static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    private static string ToHexWithAlpha(Color c, byte alpha) => $"#{alpha:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
}
