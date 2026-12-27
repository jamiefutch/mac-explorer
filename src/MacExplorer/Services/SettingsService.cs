using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MacExplorer.Services;

public class SettingsService
{
    private readonly string _configPath;
    private readonly string _backupPath;

    public SettingsService() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacExplorer")) { }

    internal SettingsService(string appData)
    {
        Directory.CreateDirectory(appData);
        _configPath = Path.Combine(appData, "config.json");
        _backupPath = Path.Combine(appData, "config.json.bak");
    }

    public T Load<T>(T defaults)
    {
        if (!File.Exists(_configPath)) return defaults;
        try
        {
            var json = File.ReadAllText(_configPath);
            try { return JsonSerializer.Deserialize<T>(json) ?? defaults; }
            catch (JsonException ex) when (JsonNode.Parse(json) is JsonObject settings)
            {
                Serilog.Log.Warning(ex, "Ignoring damaged values in {ConfigPath}", _configPath);
                TryBackupCorruptFile();
                foreach (var name in settings.Select(entry => entry.Key).ToArray())
                    if (!IsReadable<T>(name, settings[name])) settings.Remove(name);
                return settings.Deserialize<T>() ?? defaults;
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Unable to read settings from {ConfigPath}; keeping defaults and backing up the file", _configPath);
            TryBackupCorruptFile();
            return defaults;
        }
    }

    private static bool IsReadable<T>(string name, JsonNode? value)
    {
        try { return new JsonObject { [name] = value?.DeepClone() }.Deserialize<T>() is not null; }
        catch (JsonException) { return false; }
    }

    public void Save<T>(T settings)
    {
        var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
        var directory = Path.GetDirectoryName(_configPath)!;
        Directory.CreateDirectory(directory);
        // Write to a sibling temp file, flush it, then atomically rename over the
        // target so an interrupted write cannot truncate the existing settings.
        var tempPath = Path.Combine(directory, $"config.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }
            File.Move(tempPath, _configPath, overwrite: true);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Unable to save settings to {ConfigPath}", _configPath);
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* best effort cleanup */ }
            throw;
        }
    }

    private void TryBackupCorruptFile()
    {
        try
        {
            if (File.Exists(_configPath)) File.Copy(_configPath, _backupPath, overwrite: true);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Unable to back up unreadable settings file {ConfigPath}", _configPath);
        }
    }
}
