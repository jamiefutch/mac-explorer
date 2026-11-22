using System;
using System.IO;
using System.Text.Json;

namespace MacExplorer.Services;

public class SettingsService
{
    private readonly string _configPath;

    public SettingsService() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacExplorer")) { }

    internal SettingsService(string appData)
    {
        Directory.CreateDirectory(appData);
        _configPath = Path.Combine(appData, "config.json");
    }

    public T Load<T>(T defaults)
    {
        if (!File.Exists(_configPath)) return defaults;
        try
        {
            var json = File.ReadAllText(_configPath);
            return JsonSerializer.Deserialize<T>(json) ?? defaults;
        }
        catch
        {
            return defaults;
        }
    }

    public void Save<T>(T settings)
    {
        var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(_configPath, json);
    }
}
