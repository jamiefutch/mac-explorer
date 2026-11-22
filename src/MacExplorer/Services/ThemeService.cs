using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;

namespace MacExplorer.Services;

public sealed class ThemeDefinition
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Base { get; set; } = "";
    public Dictionary<string, string> Colors { get; set; } = new();
}

public sealed class ThemeService
{
    private static readonly string[] Keys = { "Chrome", "Surface", "Sidebar", "Border", "Text", "Muted", "Accent", "Folder" };
    private readonly Application _app;
    private readonly ExplorerLocations _settings;
    private readonly SettingsService _storage;
    private readonly StyleInclude _rexStyles = new(new Uri("avares://MacExplorer/"))
    {
        Source = new Uri("avares://MacExplorer/Styles/RexControls.axaml")
    };
    private readonly HashSet<string> _appliedResources = new();
    public string Path { get; }
    public IReadOnlyList<ThemeDefinition> Themes { get; private set; } = AllDefaults();
    public string SelectedId => _settings.ThemeId;
    public string? Error { get; private set; }
    public event EventHandler? Changed;
    public string? TakeStartupError() { var error = Error; Error = null; return error; }

    public ThemeService(Application app, ExplorerLocations settings, SettingsService storage, string? directory = null)
    {
        _app = app; _settings = settings; _storage = storage;
        Path = System.IO.Path.Combine(directory ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacExplorer"), "themes.json");
        try
        {
            if (!File.Exists(Path)) File.WriteAllText(Path, JsonSerializer.Serialize(Defaults(), new JsonSerializerOptions { WriteIndented = true }));
            Reload();
        }
        catch (Exception ex) { Error = ex.Message; Apply(); }
    }

    public void Reload()
    {
        try
        {
            var themes = JsonSerializer.Deserialize<List<ThemeDefinition>>(File.ReadAllText(Path)) ?? throw new FormatException("Expected a list of themes.");
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var theme in themes)
            {
                if (theme is null) throw new FormatException("A theme cannot be null.");
                if (string.IsNullOrWhiteSpace(theme.Id) || theme.Id.Equals("system", StringComparison.OrdinalIgnoreCase) || !ids.Add(theme.Id) || string.IsNullOrWhiteSpace(theme.Name) || (theme.Base != "Light" && theme.Base != "Dark") || theme.Colors is null)
                    throw new FormatException("Each theme needs a unique ID, name, and Light or Dark base.");
                foreach (var key in Keys)
                    if (!theme.Colors.TryGetValue(key, out var value) || !Color.TryParse(value, out _)) throw new FormatException($"Theme '{theme.Name}' needs a valid {key} color.");
                if (RexThemes.IsImported(theme.Id))
                    foreach (var (key, value) in theme.Colors)
                        if (RexThemes.IsColorRole(key) && !Color.TryParse(value, out _))
                            throw new FormatException($"Theme '{theme.Name}' needs a valid {key} color.");
            }
            themes = themes.Select(RexThemes.Resolve).ToList();
            var userIds = new HashSet<string>(themes.Select(t => t.Id), StringComparer.OrdinalIgnoreCase);
            themes.AddRange(RexThemes.Create().Where(t => !userIds.Contains(t.Id)));
            if (SelectedId != "system" && !themes.Any(t => t.Id == SelectedId))
            {
                var previous = _settings.ThemeId;
                _settings.ThemeId = "system";
                try { _storage.Save(_settings); }
                catch { _settings.ThemeId = previous; throw; }
            }
            Themes = themes;
            Error = null;
            Apply(); Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) { Error = ex.Message; Apply(); }
    }

    public void Select(string id)
    {
        if (id != "system" && !Themes.Any(t => t.Id == id)) return;
        var previous = _settings.ThemeId;
        _settings.ThemeId = id;
        try { _storage.Save(_settings); } catch { _settings.ThemeId = previous; throw; }
        Apply(); Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Apply()
    {
        var theme = Themes.FirstOrDefault(t => t.Id == SelectedId);
        var rex = theme is not null && RexThemes.IsImported(theme.Id);
        if (!rex) _app.Styles.Remove(_rexStyles);

        var resources = new Dictionary<string, object>();
        if (theme is not null)
        {
            resources["SystemAccentColor"] = Color.Parse(theme.Colors["Accent"]);
            foreach (var key in Keys)
                resources["Explorer" + key + "Brush"] = new SolidColorBrush(Color.Parse(theme.Colors[key]));
            if (rex) RexControlResources.Add(theme, resources);
        }

        foreach (var key in _appliedResources)
            if (!resources.ContainsKey(key)) _app.Resources.Remove(key);
        foreach (var (key, value) in resources)
            _app.Resources[key] = value;
        _appliedResources.Clear();
        _appliedResources.UnionWith(resources.Keys);

        _app.RequestedThemeVariant = theme is null ? ThemeVariant.Default : theme.Base == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        if (rex && !_app.Styles.Contains(_rexStyles)) _app.Styles.Add(_rexStyles);
    }

    private static List<ThemeDefinition> AllDefaults()
    {
        var themes = Defaults();
        themes.AddRange(RexThemes.Create());
        return themes;
    }

    private static List<ThemeDefinition> Defaults()
    {
        ThemeDefinition Make(string id, string name, string basis, string[] colors) => new() { Id = id, Name = name, Base = basis, Colors = Keys.Zip(colors, (k, v) => (k, v)).ToDictionary(x => x.k, x => x.v) };
        return new() {
            Make("dark-modern", "Dark Modern", "Dark", new[] { "#1F1F1F", "#181818", "#181818", "#383838", "#CCCCCC", "#A0A0A0", "#007ACC", "#DCB67A" }),
            Make("light-modern", "Light Modern", "Light", new[] { "#F8F8F8", "#FFFFFF", "#F3F3F3", "#D4D4D4", "#242424", "#616161", "#005FB8", "#A66B17" }),
            Make("dark-plus", "Dark+", "Dark", new[] { "#252526", "#1E1E1E", "#252526", "#454545", "#D4D4D4", "#A0A0A0", "#007ACC", "#D7BA7D" }),
            Make("light-plus", "Light+", "Light", new[] { "#F3F3F3", "#FFFFFF", "#F3F3F3", "#D4D4D4", "#333333", "#666666", "#006AB1", "#A66B17" }) };
    }
}
