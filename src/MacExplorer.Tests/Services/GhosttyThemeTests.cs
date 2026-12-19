using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class GhosttyThemeTests
{
    [Fact]
    public void ParsesValidGhosttyThemeWithCommentsAndPalette()
    {
        const string sample = """
            # Sample theme
            background = #1e1e2e
            foreground = #cdd6f4
            cursor-color = #f5e0dc
            selection-background = #45475a
            selection-foreground = #cdd6f4
            palette = 1=#f38ba8
            palette = 3=#f9e2af
            palette = 4=#89b4fa
            palette = 99=#000000
            malformed-line
            """;

        var palette = GhosttyThemeParser.Parse("Catppuccin Mocha", sample);
        Assert.NotNull(palette);
        Assert.Equal("Catppuccin Mocha", palette!.Name);
        Assert.Equal(Color.Parse("#1e1e2e"), palette.Background);
        Assert.Equal(Color.Parse("#cdd6f4"), palette.Foreground);
        Assert.Equal(Color.Parse("#89b4fa"), palette.Palette[4]);
        Assert.False(palette.Palette.ContainsKey(99));
        Assert.Equal("ghostty-catppuccin-mocha", GhosttyThemeParser.ToThemeId("Catppuccin Mocha"));
    }

    [Fact]
    public void ParseReturnsNullWithoutRequiredColors()
    {
        Assert.Null(GhosttyThemeParser.Parse("Missing Bg", "foreground = #ffffff"));
        Assert.Null(GhosttyThemeParser.Parse("Missing Fg", "background = #000000"));
        Assert.Null(GhosttyThemeParser.Parse("", "background = #000000\nforeground = #ffffff"));
    }

    [Fact]
    public void BuiltInGhosttyThemesHaveAllRolesAndAccessibleContrast()
    {
        var themes = GhosttyThemes.CreateBuiltIn();
        Assert.Equal(GhosttyThemes.BuiltInCount, themes.Count);
        Assert.Equal(themes.Count, themes.Select(t => t.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        foreach (var theme in themes)
        {
            Assert.True(theme.Base is "Dark" or "Light");
            Assert.Equal(GhosttyThemes.BuiltInGroup, theme.Group);
            Assert.True(GhosttyThemes.HasAllFullPaletteRoles(theme), $"{theme.Id} missing full palette roles");

            Color C(string role) => Color.Parse(theme.Colors[role]);
            void Check(string fg, string bg, double min)
            {
                var ratio = RexThemes.Contrast(C(fg), C(bg));
                Assert.True(ratio >= min, $"{theme.Id}: {fg} on {bg} contrast {ratio:F2} < {min}");
            }

            foreach (var surface in new[] { "Chrome", "Surface", "Sidebar", "Raised" })
            {
                Check("Text", surface, 4.5);
                Check("Muted", surface, 4.5);
                Check("Focus", surface, 3.0);
            }
            Check("OnSelected", "Selected", 4.5);
            Check("OnTextSelection", "TextSelection", 4.5);
            Check("OnAccent", "AccentSolid", 4.5);
            Check("OnDanger", "DangerFill", 4.5);
            Check("Folder", "Surface", 3.0);
        }
    }

    [Fact]
    public void DiscoverLocalThemesPrefersFirstDirectoryOnIdCollision()
    {
        var temp = Directory.CreateTempSubdirectory("ghostty-discover-");
        try
        {
            var userDir = Path.Combine(temp.FullName, "user");
            var appDir = Path.Combine(temp.FullName, "app");
            Directory.CreateDirectory(userDir);
            Directory.CreateDirectory(appDir);

            var userTheme = Path.Combine(userDir, "My Theme");
            var appTheme = Path.Combine(appDir, "My Theme");
            var secondTheme = Path.Combine(appDir, "Second Theme");
            File.WriteAllText(userTheme, "background = #111111\nforeground = #eeeeee");
            File.WriteAllText(appTheme, "background = #222222\nforeground = #dddddd");
            File.WriteAllText(secondTheme, "background = #fafafa\nforeground = #222222");

            var sources = GhosttyThemes.DiscoverLocalThemes(new[] { userDir, appDir });
            Assert.Equal(2, sources.Count);
            Assert.Equal(userTheme, sources.Single(s => s.Id == "ghostty-my-theme").FilePath);
            Assert.Equal(secondTheme, sources.Single(s => s.Id == "ghostty-second-theme").FilePath);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public void ThemeServicePersistsLocalGhosttySelectionAcrossReloadAndValidatesOverrides()
    {
        var temp = Directory.CreateTempSubdirectory("ghostty-service-");
        try
        {
            var localDir = Path.Combine(temp.FullName, "local-themes");
            Directory.CreateDirectory(localDir);
            File.WriteAllText(Path.Combine(localDir, "Custom Local"), """
                background = #102030
                foreground = #e0e8f0
                palette = 3=#f0c050
                palette = 4=#4090ff
                """);

            var settings = new ExplorerLocations();
            var store = new SettingsService(temp.FullName);
            var service = new ThemeService(
                Application.Current!,
                settings,
                store,
                temp.FullName,
                enableLocalGhosttyDiscovery: true,
                ghosttySearchDirectories: new[] { localDir });

            Assert.DoesNotContain(service.Themes, t => t.Id == "ghostty-custom-local");
            Assert.Contains(service.Catalog, e => e.Id == "ghostty-custom-local");

            service.Select("ghostty-custom-local");
            Assert.Equal(Color.Parse("#102030"), ((SolidColorBrush)Application.Current!.Resources["ExplorerSurfaceBrush"]!).Color);

            // Reload must keep persisted local Ghostty theme selected instead of resetting to system.
            service.Reload();
            Assert.Null(service.Error);
            Assert.Equal("ghostty-custom-local", service.SelectedId);

            // Invalid role color in a ghostty-* override must trigger Error.
            var badOverride = new ThemeDefinition
            {
                Id = "ghostty-catppuccin-mocha",
                Name = "Catppuccin Mocha",
                Base = "Dark",
                Colors = new()
                {
                    ["Chrome"] = "#111111", ["Surface"] = "#101010", ["Sidebar"] = "#121212",
                    ["Border"] = "#333333", ["Text"] = "#EEEEEE", ["Muted"] = "#AAAAAA",
                    ["Accent"] = "#4488CC", ["Folder"] = "#CCAA66", ["Hover"] = "not-a-color"
                }
            };
            File.WriteAllText(service.Path, JsonSerializer.Serialize(new[] { badOverride }));
            service.Reload();
            Assert.NotNull(service.Error);

            service.Select("system");
            Assert.False(Application.Current.Resources.ContainsKey("DataGridRowSelectedBackgroundBrush"));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }
}
