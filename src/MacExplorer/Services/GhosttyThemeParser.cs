using System;
using System.Collections.Generic;
using System.Text;
using Avalonia.Media;

namespace MacExplorer.Services;

public sealed record GhosttyPalette(
    string Name,
    Color Background,
    Color Foreground,
    Color? CursorColor,
    Color? CursorText,
    Color? SelectionBackground,
    Color? SelectionForeground,
    IReadOnlyDictionary<int, Color> Palette);

public static class GhosttyThemeParser
{
    public static string ToThemeId(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "ghostty-unnamed";
        var sb = new StringBuilder("ghostty-");
        var previousDash = true;
        foreach (var ch in name.Trim())
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
                previousDash = false;
            }
            else if (!previousDash)
            {
                sb.Append('-');
                previousDash = true;
            }
        }
        var result = sb.ToString().TrimEnd('-');
        return result.Length <= "ghostty-".Length ? "ghostty-unnamed" : result;
    }

    public static GhosttyPalette? Parse(string name, string content)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(content)) return null;

        Color? background = null;
        Color? foreground = null;
        Color? cursorColor = null;
        Color? cursorText = null;
        Color? selectionBackground = null;
        Color? selectionForeground = null;
        var palette = new Dictionary<int, Color>();

        foreach (var rawLine in content.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            var equalsIndex = line.IndexOf('=');
            if (equalsIndex <= 0) continue;

            var key = line[..equalsIndex].Trim().ToLowerInvariant();
            var value = line[(equalsIndex + 1)..].Trim();
            if (value.Length == 0) continue;

            switch (key)
            {
                case "background":
                    if (TryParseColor(value, out var bg)) background = bg;
                    break;
                case "foreground":
                    if (TryParseColor(value, out var fg)) foreground = fg;
                    break;
                case "cursor-color":
                    if (TryParseColor(value, out var cc)) cursorColor = cc;
                    break;
                case "cursor-text":
                    if (TryParseColor(value, out var ct)) cursorText = ct;
                    break;
                case "selection-background":
                    if (TryParseColor(value, out var sb)) selectionBackground = sb;
                    break;
                case "selection-foreground":
                    if (TryParseColor(value, out var sf)) selectionForeground = sf;
                    break;
                case "palette":
                    var palSep = value.IndexOf('=');
                    if (palSep <= 0) break;
                    var indexText = value[..palSep].Trim();
                    var colorText = value[(palSep + 1)..].Trim();
                    if (int.TryParse(indexText, out var index) && index is >= 0 and <= 15 && TryParseColor(colorText, out var palColor))
                        palette[index] = palColor;
                    break;
            }
        }

        if (background is not { } bgColor || foreground is not { } fgColor)
            return null;

        return new GhosttyPalette(
            name.Trim(),
            bgColor,
            fgColor,
            cursorColor,
            cursorText,
            selectionBackground,
            selectionForeground,
            palette);
    }

    private static bool TryParseColor(string value, out Color color)
    {
        if (Color.TryParse(value, out color)) return true;
        if (value.Length == 6 && !value.StartsWith('#') && Color.TryParse("#" + value, out color)) return true;
        color = default;
        return false;
    }
}
