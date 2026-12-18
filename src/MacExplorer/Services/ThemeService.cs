using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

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
    private readonly Dictionary<string, PreparedTheme> _prepared = new(StringComparer.OrdinalIgnoreCase);
    private const int PreviewIntervalMs = 60;
    private string? _previewId;
    private int _previewToken;
    private DateTime _lastPreviewAppliedUtc = DateTime.MinValue;
    private DispatcherTimer? _previewTimer;
    private ThemeVariant? _appliedVariant;
    private bool _appliedRex;
    private sealed record PreparedTheme(Dictionary<string, object> Resources, ThemeVariant Variant, bool Rex);
    public string Path { get; }
    public IReadOnlyList<ThemeDefinition> Themes { get; private set; } = AllDefaults();
    public string SelectedId => _settings.ThemeId;
    public string EffectiveId => _previewId ?? SelectedId;
    public bool IsPreviewing => _previewId is not null;
    public string? Error { get; private set; }
    public event EventHandler? Changed;
    /// <summary>Raised after the theme list itself was reloaded and menu items must be rebuilt.</summary>
    public event EventHandler? Reloaded;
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
        CancelPreviewInternal();
        _previewId = null;
        _prepared.Clear();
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
            Apply(); Changed?.Invoke(this, EventArgs.Empty); Reloaded?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) { Error = ex.Message; _prepared.Clear(); Apply(); }
    }

    /// <summary>Temporarily apply a theme for preview without persisting or raising Changed.</summary>
    public void Preview(string id)
    {
        if (id != "system" && !Themes.Any(t => t.Id == id)) return;
        if (string.Equals(id, _previewId, StringComparison.OrdinalIgnoreCase)) return;
        if (string.Equals(id, SelectedId, StringComparison.OrdinalIgnoreCase))
        {
            CancelPreview();
            return;
        }
        _previewId = id;
        var token = ++_previewToken;
        var elapsed = (DateTime.UtcNow - _lastPreviewAppliedUtc).TotalMilliseconds;
        if (elapsed >= PreviewIntervalMs)
        {
            _previewTimer?.Stop();
            ApplyPreviewIfCurrent(token);
            return;
        }
        _previewTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(PreviewIntervalMs) };
        _previewTimer.Stop();
        _previewTimer.Tick -= OnPreviewTimerTick;
        _previewTimer.Tick += OnPreviewTimerTick;
        _previewTimer.Start();
    }

    public void CancelPreview()
    {
        CancelPreviewInternal();
        if (_previewId is null) return;
        _previewId = null;
        Apply();
    }

    private void CancelPreviewInternal()
    {
        _previewToken++;
        _previewTimer?.Stop();
        _lastPreviewAppliedUtc = DateTime.MinValue;
    }

    private void OnPreviewTimerTick(object? sender, EventArgs e)
    {
        _previewTimer?.Stop();
        ApplyPreviewIfCurrent(_previewToken);
    }

    private void ApplyPreviewIfCurrent(int token)
    {
        if (token != _previewToken || _previewId is null) return;
        _lastPreviewAppliedUtc = DateTime.UtcNow;
        Apply();
    }

    public void Select(string id)
    {
        if (id != "system" && !Themes.Any(t => t.Id == id)) return;
        CancelPreviewInternal();
        _previewId = null;
        var previous = _settings.ThemeId;
        _settings.ThemeId = id;
        try { _storage.Save(_settings); }
        catch
        {
            _settings.ThemeId = previous;
            Apply();
            throw;
        }
        Apply(); Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Apply()
    {
        var id = EffectiveId;
        var theme = id == "system" ? null : Themes.FirstOrDefault(t => t.Id == id);
        var prepared = GetPrepared(id, theme);

        foreach (var key in _appliedResources)
            if (!prepared.Resources.ContainsKey(key)) _app.Resources.Remove(key);
        foreach (var (key, value) in prepared.Resources)
        {
            if (_appliedResources.Contains(key) && _app.Resources.ContainsKey(key) && Equals(_app.Resources[key], value)) continue;
            _app.Resources[key] = value;
        }
        _appliedResources.Clear();
        _appliedResources.UnionWith(prepared.Resources.Keys);

        if (_appliedVariant != prepared.Variant)
        {
            _app.RequestedThemeVariant = prepared.Variant;
            _appliedVariant = prepared.Variant;
        }
        if (_appliedRex != prepared.Rex)
        {
            if (prepared.Rex)
            {
                if (!_app.Styles.Contains(_rexStyles)) _app.Styles.Add(_rexStyles);
            }
            else
            {
                _app.Styles.Remove(_rexStyles);
            }
            _appliedRex = prepared.Rex;
        }
    }

    private PreparedTheme GetPrepared(string id, ThemeDefinition? theme)
    {
        if (_prepared.TryGetValue(id, out var cached)) return cached;
        var resources = new Dictionary<string, object>();
        var rex = theme is not null && RexThemes.IsImported(theme.Id);
        if (theme is not null)
        {
            resources["SystemAccentColor"] = Color.Parse(theme.Colors["Accent"]);
            foreach (var key in Keys)
                resources["Explorer" + key + "Brush"] = new SolidColorBrush(Color.Parse(theme.Colors[key]));
            if (rex) RexControlResources.Add(theme, resources);
        }
        var variant = theme is null ? ThemeVariant.Default : theme.Base == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var prepared = new PreparedTheme(resources, variant, rex);
        _prepared[id] = prepared;
        return prepared;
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
