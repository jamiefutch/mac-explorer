using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class ThemeServiceTests
{
    [AvaloniaFact]
    public void ExistingFileGetsRexThemesAndCanOverrideThem()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        try
        {
            var path = System.IO.Path.Combine(dir, "themes.json");
            File.WriteAllText(path, "[]");
            var service = new ThemeService(Application.Current!, new ExplorerLocations(), new SettingsService(dir), dir, enableLocalGhosttyDiscovery: false);
            Assert.Equal("[]", File.ReadAllText(path));
            Assert.Equal(RexThemes.Create().Count + GhosttyThemes.BuiltInCount, service.Themes.Count);
            var custom = new ThemeDefinition
            {
                Id = "rex-abyssal-trench", Name = "Abyssal Trench", Base = "Dark",
                Colors = new()
                {
                    ["Chrome"] = "#111B25", ["Surface"] = "#06101a", ["Sidebar"] = "#0C1721",
                    ["Border"] = "#313D48", ["Text"] = "#B8CDD9", ["Muted"] = "#8698A4",
                    ["Accent"] = "#4FE3C1", ["Folder"] = "#D4B25E"
                }
            };
            custom.Colors["Chrome"] = "#123456";
            custom.Colors["Hover"] = "#40123456";
            var contents = JsonSerializer.Serialize(new[] { custom });
            File.WriteAllText(path, contents);
            service.Reload();
            Assert.Equal(RexThemes.Create().Count + GhosttyThemes.BuiltInCount, service.Themes.Count);
            service.Select(custom.Id);
            Assert.Equal(Color.Parse("#123456"), ((SolidColorBrush)Application.Current!.Resources["ExplorerChromeBrush"]!).Color);
            Assert.Equal(Color.Parse("#0A141D"), ((SolidColorBrush)Application.Current.Resources["ExplorerSurfaceBrush"]!).Color);
            Assert.Equal(Color.Parse("#40123456"), ((SolidColorBrush)Application.Current.Resources["ExplorerHoverBrush"]!).Color);
            Assert.Equal(contents, File.ReadAllText(path));
            Assert.Equal(custom.Id, new SettingsService(dir).Load(new ExplorerLocations()).ThemeId);

            custom.Colors["Hover"] = "invalid";
            File.WriteAllText(path, JsonSerializer.Serialize(new[] { custom }));
            service.Reload();
            Assert.NotNull(service.Error);
            Assert.Equal(Color.Parse("#40123456"), ((SolidColorBrush)Application.Current.Resources["ExplorerHoverBrush"]!).Color);
            service.Select("system");

        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void BundledRexPalettesHaveAccessibleTextAndFocusColors()
    {
        var themes = RexThemes.Create();
        Assert.Equal(41, themes.Select(theme => theme.Id).Distinct().Count());
        foreach (var theme in themes)
        {
            Color ColorFor(string role) => Color.Parse(theme.Colors[role]);
            void Check(string text, string background, double threshold)
            {
                var contrast = RexThemes.Contrast(ColorFor(text), ColorFor(background));
                Assert.True(contrast >= threshold, $"{theme.Id} {text} on {background}: {contrast:F2}");
            }
            foreach (var surface in new[] { "Chrome", "Surface", "Sidebar", "Raised" })
            {
                Check("Text", surface, 4.5);
                Check("Muted", surface, 4.5);
                Check("Focus", surface, 3);
            }
            Check("OnSelected", "Selected", 4.5);
            Check("OnTextSelection", "TextSelection", 4.5);
            Check("OnAccent", "AccentSolid", 4.5);
            Check("OnDanger", "DangerFill", 4.5);
            Assert.InRange(ColorFor("Hover").A, 1, 254);
        }
        var abyssal = themes.Single(theme => theme.Id == "rex-abyssal-trench").Colors;
        Assert.Equal(Color.Parse("#0CB8CDD9"), Color.Parse(abyssal["Hover"]));
        Assert.Equal(Color.Parse("#0A141D"), Color.Parse(abyssal["Surface"]));
    }

    [AvaloniaFact]
    public void StartupFailurePreservesCustomSelectionUntilReload()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        try
        {
            var settings = new ExplorerLocations { ThemeId = "custom" };
            var store = new SettingsService(dir);
            var path = System.IO.Path.Combine(dir, "themes.json");
            File.WriteAllText(path, "broken");
            var service = new ThemeService(Application.Current!, settings, store, dir, enableLocalGhosttyDiscovery: false);
            Assert.Equal("custom", settings.ThemeId);
            store.Save(settings);
            Assert.Equal("custom", store.Load(new ExplorerLocations()).ThemeId);
            var theme = service.Themes[0];
            theme.Id = "custom";
            File.WriteAllText(path, JsonSerializer.Serialize(new[] { theme }));
            service.Reload();
            Assert.Null(service.Error);
            Assert.Equal("custom", service.SelectedId);
            Assert.Equal(Color.Parse(theme.Colors["Chrome"]), ((SolidColorBrush)Application.Current!.Resources["ExplorerChromeBrush"]!).Color);
            service.Select("system");
        }
        finally { Directory.Delete(dir, true); }
    }

    [AvaloniaFact]
    public void FailedFallbackSaveRetainsThemeState()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        try
        {
            var store = new SettingsService(dir);
            var service = new ThemeService(Application.Current!, new ExplorerLocations(), store, dir, enableLocalGhosttyDiscovery: false);
            service.Select("dark-plus");
            File.Delete(System.IO.Path.Combine(dir, "config.json"));
            Directory.CreateDirectory(System.IO.Path.Combine(dir, "config.json"));
            File.WriteAllText(service.Path, JsonSerializer.Serialize(service.Themes.Where(t => t.Id != "dark-plus")));
            var changes = 0;
            service.Changed += (_, _) => changes++;
            service.Reload();
            Assert.NotNull(service.Error);
            Assert.Equal("dark-plus", service.SelectedId);
            Assert.Equal(4 + RexThemes.Create().Count + GhosttyThemes.BuiltInCount, service.Themes.Count);
            Assert.Equal(0, changes);
            Directory.Delete(System.IO.Path.Combine(dir, "config.json"));
            service.Reload();
            Assert.Null(service.Error);
            Assert.Equal("system", service.SelectedId);
            Assert.Equal(1, changes);
        }
        finally { Directory.Delete(dir, true); }
    }

    [AvaloniaFact]
    public void CreatesDefaultsPersistsSelectionAndRestoresSystem()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        try
        {
            var settings = new ExplorerLocations();
            var store = new SettingsService(dir);
            var service = new ThemeService(Application.Current!, settings, store, dir, enableLocalGhosttyDiscovery: false);
            Assert.True(File.Exists(service.Path));
            Assert.Equal(4 + RexThemes.Create().Count + GhosttyThemes.BuiltInCount, service.Themes.Count);
            service.Select("dark-modern");
            Assert.Equal("dark-modern", store.Load(new ExplorerLocations()).ThemeId);
            Assert.Equal(Color.Parse("#1F1F1F"), ((SolidColorBrush)Application.Current!.Resources["ExplorerChromeBrush"]!).Color);
            service.Select("system");
            Assert.False(Application.Current.Resources.ContainsKey("ExplorerChromeBrush"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [AvaloniaFact]
    public void InvalidReloadKeepsValidThemesAndRemovingSelectionFallsBack()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        try
        {
            var settings = new ExplorerLocations();
            var service = new ThemeService(Application.Current!, settings, new SettingsService(dir), dir, enableLocalGhosttyDiscovery: false);
            service.Select("dark-plus");
            File.WriteAllText(service.Path, "not json");
            service.Reload();
            Assert.NotNull(service.Error);
            Assert.Equal("dark-plus", service.SelectedId);
            Assert.Equal(4 + RexThemes.Create().Count + GhosttyThemes.BuiltInCount, service.Themes.Count);
            File.WriteAllText(service.Path, JsonSerializer.Serialize(service.Themes.Where(t => t.Id != "dark-plus")));
            service.Reload();
            Assert.Null(service.Error);
            Assert.Equal("system", service.SelectedId);
        }
        finally { Directory.Delete(dir, true); }
    }

    [AvaloniaFact]
    public void PreviewAppliesWithoutPersistingOrRaisingChanged()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        try
        {
            var store = new SettingsService(dir);
            var service = new ThemeService(Application.Current!, new ExplorerLocations(), store, dir);
            service.Select("dark-modern");
            var saved = File.ReadAllText(System.IO.Path.Combine(dir, "config.json"));
            var changes = 0;
            service.Changed += (_, _) => changes++;

            service.Preview("light-modern");

            Assert.Equal("light-modern", service.EffectiveId);
            Assert.True(service.IsPreviewing);
            Assert.Equal(Color.Parse("#F8F8F8"), ((SolidColorBrush)Application.Current!.Resources["ExplorerChromeBrush"]!).Color);
            Assert.Equal(0, changes);
            Assert.Equal(saved, File.ReadAllText(System.IO.Path.Combine(dir, "config.json")));

            service.CancelPreview();
            Assert.Equal("dark-modern", service.EffectiveId);
            Assert.False(service.IsPreviewing);
            Assert.Equal(Color.Parse("#1F1F1F"), ((SolidColorBrush)Application.Current.Resources["ExplorerChromeBrush"]!).Color);
            Assert.Equal(0, changes);
            service.Select("system");
        }
        finally { Directory.Delete(dir, true); }
    }

    [AvaloniaFact]
    public void PreviewSystemAndUnknownIdsBehave()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        try
        {
            var service = new ThemeService(Application.Current!, new ExplorerLocations(), new SettingsService(dir), dir);
            service.Select("dark-modern");
            service.Preview("does-not-exist");
            Assert.Equal("dark-modern", service.EffectiveId);

            service.Preview("system");
            Assert.Equal("system", service.EffectiveId);
            Assert.False(Application.Current!.Resources.ContainsKey("ExplorerChromeBrush"));
            service.CancelPreview();
            Assert.Equal("dark-modern", service.EffectiveId);
            service.Select("system");
        }
        finally { Directory.Delete(dir, true); }
    }

    [AvaloniaFact]
    public async Task PendingPreviewDoesNotOverwriteCommittedTheme()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        try
        {
            var store = new SettingsService(dir);
            var service = new ThemeService(Application.Current!, new ExplorerLocations(), store, dir);
            service.Select("dark-modern");
            service.Preview("light-modern");
            service.Preview("dark-plus");
            service.Select("light-plus");
            await Task.Delay(150);

            Assert.Equal("light-plus", service.EffectiveId);
            Assert.False(service.IsPreviewing);
            Assert.Equal("light-plus", store.Load(new ExplorerLocations()).ThemeId);
            Assert.Equal(Color.Parse("#F3F3F3"), ((SolidColorBrush)Application.Current!.Resources["ExplorerChromeBrush"]!).Color);
            service.Select("system");
        }
        finally { Directory.Delete(dir, true); }
    }

    [AvaloniaFact]
    public void ReloadClearsPreviewAndInvalidatesPreparedThemes()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        try
        {
            var path = System.IO.Path.Combine(dir, "themes.json");
            File.WriteAllText(path, "[]");
            var service = new ThemeService(Application.Current!, new ExplorerLocations(), new SettingsService(dir), dir);
            var first = service.Themes[0].Id;
            var second = service.Themes[1].Id;
            service.Select(first);
            service.Preview(second);
            Assert.Equal(second, service.EffectiveId);

            var custom = new ThemeDefinition
            {
                Id = "custom-preview", Name = "Custom Preview", Base = "Dark",
                Colors = new()
                {
                    ["Chrome"] = "#111111", ["Surface"] = "#101010", ["Sidebar"] = "#121212",
                    ["Border"] = "#333333", ["Text"] = "#EEEEEE", ["Muted"] = "#AAAAAA",
                    ["Accent"] = "#4488CC", ["Folder"] = "#CCAA66"
                }
            };
            File.WriteAllText(path, JsonSerializer.Serialize(new[] { custom }));
            service.Reload();
            Assert.False(service.IsPreviewing);
            Assert.Equal(first, service.EffectiveId);

            service.Preview("custom-preview");
            Assert.Equal(Color.Parse("#111111"), ((SolidColorBrush)Application.Current!.Resources["ExplorerChromeBrush"]!).Color);
            service.Select("system");
        }
        finally { Directory.Delete(dir, true); }
    }

    [AvaloniaFact]
    public void InvalidStartupPreservesFileAndUsesDefaults()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(dir);
        try
        {
            var path = System.IO.Path.Combine(dir, "themes.json");
            File.WriteAllText(path, "broken");
            var service = new ThemeService(Application.Current!, new ExplorerLocations(), new SettingsService(dir), dir, enableLocalGhosttyDiscovery: false);
            Assert.NotNull(service.TakeStartupError());
            Assert.Equal("broken", File.ReadAllText(path));
            Assert.Equal(4 + RexThemes.Create().Count + GhosttyThemes.BuiltInCount, service.Themes.Count);
        }
        finally { Directory.Delete(dir, true); }
    }
}
