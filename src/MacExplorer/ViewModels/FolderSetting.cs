using System;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

public sealed partial class FolderSetting(string label, string defaultPath, Func<string> read, Action<string> write, bool isOptional = false) : ObservableObject
{
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(3);
    private int _version;

    public string Label { get; } = label;
    public string ChooseLabel => $"Choose the folder for {Label}";
    [ObservableProperty] private string _text = read();
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasError))] private string? _error;
    public bool HasError => Error is not null;

    public async Task CheckAsync()
    {
        var version = ++_version;
        Text = read();
        var isMissing = Text.Length > 0 && !(isOptional && Text == defaultPath) && !await ExistsAsync(Text);
        if (version == _version) Error = isMissing ? MissingText : null;
    }

    public async Task CommitAsync()
    {
        var version = ++_version;
        var path = Text.Trim();
        if (path.Length == 0) path = defaultPath;
        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal))
            path = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path[1..]);
        if (path.Length > 0 && !Path.IsPathFullyQualified(path))
        {
            Error = "Enter the full path of a folder.";
            return;
        }
        if (path != defaultPath && !await ExistsAsync(path))
        {
            if (version == _version) Error = MissingText;
            return;
        }
        if (version != _version) return;
        Error = null;
        if (path.Length > 0) path = PathSafety.FullPath(path);
        Text = path;
        if (path != read()) write(path);
    }

    public Task SetAsync(string path)
    {
        Text = path;
        return CommitAsync();
    }

    public Task ResetAsync() => SetAsync(defaultPath);

    private const string MissingText = "This folder does not exist or cannot be reached.";

    private static async Task<bool> ExistsAsync(string path)
    {
        try { return await Task.Run(() => Directory.Exists(path)).WaitAsync(CheckTimeout); }
        catch (TimeoutException) { return false; }
    }
}
