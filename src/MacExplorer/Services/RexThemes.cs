using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;

namespace MacExplorer.Services;

// The original terminal-derived palettes identify untouched fields in existing themes.json files.
internal static partial class RexThemes
{
    private static readonly string[] Keys = { "Chrome", "Surface", "Sidebar", "Border", "Text", "Muted", "Accent", "Folder" };
    private static readonly Dictionary<string, ThemeDefinition> Legacy =
        CreateLegacy().ToDictionary(theme => theme.Id, StringComparer.OrdinalIgnoreCase);

    public static List<ThemeDefinition> Create() => Legacy.Values.Select(Resolve).ToList();

    public static bool IsImported(string id) => Legacy.ContainsKey(id);

    public static ThemeDefinition Resolve(ThemeDefinition theme)
    {
        if (!Legacy.TryGetValue(theme.Id, out var legacy)) return theme;

        var colors = Roles.Zip(UiColors[legacy.Id].Split(' '))
            .ToDictionary(pair => pair.First, pair => pair.Second);
        var overridden = new HashSet<string>();
        foreach (var (key, value) in theme.Colors)
        {
            if (legacy.Colors.TryGetValue(key, out var original) && Color.Parse(value) == Color.Parse(original))
                continue;
            colors[key] = value;
            overridden.Add(key);
        }

        // Keep Rex's hue where possible, lifting contrast only on the surfaces used here.
        void EnsureContrast(string role, double minimum, params string[] backgrounds)
        {
            if (overridden.Contains(role)) return;
            var foreground = Color.Parse(colors[role]);
            var surfaces = backgrounds.Select(b => Color.Parse(colors[b])).ToArray();
            var endpoints = new[] { Colors.Black, Colors.White };
            for (var percent = 0; percent <= 100; percent++)
            {
                foreach (var endpoint in endpoints)
                {
                    var candidate = Mix(foreground, endpoint, percent / 100.0);
                    if (surfaces.All(surface => Contrast(candidate, surface) >= minimum))
                    {
                        colors[role] = candidate.ToString();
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
        EnsureContrast("Focus", 3, "Chrome", "Surface", "Sidebar", "Raised", "OverlayControl");
        EnsureContrast("Folder", 3, "Surface");

        return new ThemeDefinition { Id = theme.Id, Name = theme.Name, Base = theme.Base, Colors = colors };
    }

    internal static Color Mix(Color from, Color to, double amount)
    {
        byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
        return Color.FromRgb(Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));
    }

    internal static double Contrast(Color a, Color b)
    {
        static double Linear(byte c)
        {
            var channel = c / 255.0;
            return channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }

        static double Luminance(Color c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
        var first = Luminance(a);
        var second = Luminance(b);
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    public static bool IsColorRole(string key) => Roles.Contains(key, StringComparer.Ordinal);

    private static List<ThemeDefinition> CreateLegacy()
    {
        ThemeDefinition Make(string id, string name, string basis, string[] colors) => new() { Id = id, Name = name, Base = basis, Colors = Keys.Zip(colors, (k, v) => (k, v)).ToDictionary(x => x.k, x => x.v) };
        return new()
        {
        Make("rex-abyssal-trench", "Abyssal Trench", "Dark", new[] { "#111B25", "#06101A", "#0C1721", "#313D48", "#B8CDD9", "#8698A4", "#4FE3C1", "#D4B25E" }),
        Make("rex-alpine-milk", "Alpine Milk", "Light", new[] { "#EEEEEF", "#FAFAFA", "#F3F3F3", "#CACCCD", "#333940", "#6B6F74", "#4A90D9", "#B28422" }),
        Make("rex-basalt-shore", "Basalt Shore", "Dark", new[] { "#1F2325", "#14181A", "#1A1F20", "#3F4546", "#C8D3D3", "#969F9F", "#7FD8C4", "#D2B071" }),
        Make("rex-buttercream-diner", "Buttercream Diner", "Light", new[] { "#F1E8D3", "#FBF3DD", "#F5EDD7", "#D1C8B4", "#4D3F33", "#7E7163", "#D1603D", "#AC7C14" }),
        Make("rex-cathode-amber", "Cathode Amber", "Dark", new[] { "#211A10", "#140F08", "#1C150D", "#493B27", "#F0C88A", "#B29466", "#FFB642", "#FFB642" }),
        Make("rex-charcoal-atelier", "Charcoal Atelier", "Dark", new[] { "#222121", "#161616", "#1D1D1C", "#444342", "#D6D2CC", "#A09D99", "#E05D3A", "#CFAE7A" }),
        Make("rex-cinder-peak", "Cinder Peak", "Dark", new[] { "#211B1C", "#151011", "#1C1717", "#453D3C", "#DDCCC6", "#A59793", "#FF6B4A", "#F0A04F" }),
        Make("rex-coastal-linen", "Coastal Linen", "Light", new[] { "#EFEBE5", "#FAF6EE", "#F3F0E9", "#CDCCC9", "#3D4652", "#72777E", "#2F8FA6", "#AC8125" }),
        Make("rex-cobalt-foundry", "Cobalt Foundry", "Dark", new[] { "#1B2027", "#10151C", "#161B23", "#3B414A", "#C2CEDB", "#909AA6", "#4FA8FF", "#D4A95F" }),
        Make("rex-ember-hollow", "Ember Hollow", "Dark", new[] { "#231D1B", "#171210", "#1E1916", "#473F3B", "#E0CFC4", "#A89A92", "#F0955C", "#E8A75A" }),
        Make("rex-glacier-mint", "Glacier Mint", "Light", new[] { "#E4EEEB", "#F0F9F6", "#E9F3F0", "#C2CECA", "#2F4640", "#657873", "#2AA88A", "#A48224" }),
        Make("rex-heliotrope-haze", "Heliotrope Haze", "Dark", new[] { "#201C2B", "#14101F", "#1B1726", "#443F51", "#DCD2EE", "#A49CB4", "#FF7EDB", "#FDCA6A" }),
        Make("rex-ink-meridian", "Ink Meridian", "Dark", new[] { "#1B222F", "#101623", "#171D2A", "#3D4453", "#CCD6EA", "#97A0B2", "#83A8F2", "#D9B06E" }),
        Make("rex-ivory-gallery", "Ivory Gallery", "Light", new[] { "#F2F2F2", "#FFFFFF", "#F7F7F7", "#C9CACB", "#1F2328", "#5E6164", "#1A6FD4", "#9A6A00" }),
        Make("rex-juniper-smoke", "Juniper Smoke", "Dark", new[] { "#222623", "#171B18", "#1D221E", "#424843", "#CCD5CD", "#99A19A", "#A9C7AD", "#D3BB8B" }),
        Make("rex-lavender-postcard", "Lavender Postcard", "Light", new[] { "#ECE9F1", "#F7F4FB", "#F1EDF5", "#CBC7D2", "#40374F", "#736C7F", "#7A5BBF", "#A67E28" }),
        Make("rex-merino-dark", "Merino Dark", "Dark", new[] { "#1A1E24", "#0D1117", "#15191F", "#41464C", "#E6EDF3", "#A9AFB5", "#2F81F7", "#D29922" }),
        Make("rex-merino-light", "Merino Light", "Light", new[] { "#F2F2F2", "#FFFFFF", "#F7F7F7", "#C9CACB", "#1F2328", "#5E6164", "#0969DA", "#9D5C00" }),
        Make("rex-midnight-tundra", "Midnight Tundra", "Dark", new[] { "#192027", "#0E141B", "#151B22", "#3B424A", "#C9D4DE", "#959EA7", "#8FB8D8", "#D8B174" }),
        Make("rex-misty-forest", "Misty Forest", "Dark", new[] { "#1E2520", "#131A16", "#19201C", "#3D4640", "#C4D2C5", "#929E94", "#9DC2A0", "#C9AD72" }),
        Make("rex-moss-cathedral", "Moss Cathedral", "Dark", new[] { "#1A221B", "#0F1710", "#151E16", "#3B453B", "#C6D5C2", "#93A090", "#8FD48F", "#CDB35E" }),
        Make("rex-neon-arcade", "Neon Arcade", "Dark", new[] { "#191922", "#0D0D15", "#14141D", "#3E3F4A", "#D8DCF0", "#9FA2B3", "#FF4FD8", "#FFD166" }),
        Make("rex-newsprint-fog", "Newsprint Fog", "Light", new[] { "#E7E7E5", "#F2F2F0", "#EBEBE9", "#C4C4C2", "#333331", "#686866", "#B3402E", "#987921" }),
        Make("rex-nocturne-rose", "Nocturne Rose", "Dark", new[] { "#251D22", "#191216", "#20191D", "#493F44", "#E2CDD6", "#AA99A0", "#F27FA5", "#DFAE79" }),
        Make("rex-orchard-breeze", "Orchard Breeze", "Light", new[] { "#E9EEE4", "#F4F9EF", "#EDF3E8", "#C7CFC2", "#3A4A35", "#6E7B69", "#5DA24F", "#A8831F" }),
        Make("rex-oxblood-library", "Oxblood Library", "Dark", new[] { "#251B1D", "#191012", "#201718", "#493D3C", "#DFCBC2", "#A89791", "#D96459", "#D8A55C" }),
        Make("rex-peach-veranda", "Peach Veranda", "Light", new[] { "#F2E8E1", "#FDF3EC", "#F7EDE6", "#D3C7C0", "#4D3A33", "#7E6E67", "#E07A4F", "#AB7C1C" }),
        Make("rex-petrol-lagoon", "Petrol Lagoon", "Dark", new[] { "#172224", "#0C1618", "#121D1F", "#384546", "#C2D8D8", "#8FA2A2", "#35D0C0", "#D1B366" }),
        Make("rex-phosphor-archive", "Phosphor Archive", "Dark", new[] { "#131F15", "#0A120C", "#101911", "#304531", "#A8E5A8", "#7CAA7C", "#58F158", "#A5DC5F" }),
        Make("rex-polar-aurora", "Polar Aurora", "Dark", new[] { "#171C22", "#0B1016", "#12171D", "#3A4047", "#CFDAE2", "#98A1A9", "#6EF2B8", "#E5C568" }),
        Make("rex-porcelain-morning", "Porcelain Morning", "Light", new[] { "#EBEEEF", "#F7F9FA", "#F0F2F4", "#C7CBCE", "#2E3A42", "#666F76", "#2277CC", "#B07C22" }),
        Make("rex-roasted-umber", "Roasted Umber", "Dark", new[] { "#221C17", "#16110D", "#1D1713", "#453D36", "#D9C8B8", "#A29588", "#C98A4B", "#D3A35F" }),
        Make("rex-saffron-nightfall", "Saffron Nightfall", "Dark", new[] { "#1F1F2A", "#131320", "#1A1A26", "#434148", "#D9D4C8", "#A29E99", "#FFC247", "#FFC247" }),
        Make("rex-silver-point-dark", "Silver Point Dark", "Dark", new[] { "#1D1D1D", "#131313", "#191919", "#3A3A3A", "#B4B4B4", "#878787", "#F4F4F4", "#B4B4B4" }),
        Make("rex-silver-point-light", "Silver Point Light", "Light", new[] { "#E7E7E7", "#F4F4F4", "#ECECEC", "#C0C0C0", "#1A1A1A", "#575757", "#1A1A1A", "#5C5C5C" }),
        Make("rex-sonoran-dusk", "Sonoran Dusk", "Dark", new[] { "#231F1C", "#171412", "#1E1B18", "#47413C", "#DDD0BF", "#A69B8F", "#E8A860", "#E0A45C" }),
        Make("rex-static-noir", "Static Noir", "Dark", new[] { "#181818", "#0A0A0A", "#121212", "#404040", "#EDEDED", "#ADADAD", "#FF3B30", "#E6C15C" }),
        Make("rex-sunlit-parchment", "Sunlit Parchment", "Light", new[] { "#EEE7D8", "#F8F2E3", "#F2ECDD", "#CEC7B8", "#4A3F2E", "#7B7161", "#B5722A", "#9A7410" }),
        Make("rex-terracotta-noon", "Terracotta Noon", "Light", new[] { "#EEE4DB", "#F9EFE6", "#F3E9DF", "#CFC3B9", "#4A382C", "#7B6B60", "#C05A35", "#A97A16" }),
        Make("rex-velvet-dusk", "Velvet Dusk", "Dark", new[] { "#221C2E", "#171122", "#1E1829", "#453E51", "#D6CBE6", "#A197AF", "#C9A1F0", "#DCAE76" }),
        Make("rex-whitby-bay", "Whitby Bay", "Dark", new[] { "#333643", "#272A38", "#2E313E", "#595B64", "#F7F7EE", "#BDBEBB", "#F7F7EE", "#F5F28A" }),
        };
    }
}
