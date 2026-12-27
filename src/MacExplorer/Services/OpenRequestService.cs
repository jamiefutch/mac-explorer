using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace MacExplorer.Services;

/// <summary>Passes folders and files from Finder, the Dock and the command line to a window, one request after the other.</summary>
public sealed class OpenRequestService
{
    private readonly Func<IReadOnlyList<string>, Task> _open;
    private readonly HashSet<string> _startPaths = new(PathSafety.Comparer);
    private Task _last = Task.CompletedTask;

    public OpenRequestService(Func<IReadOnlyList<string>, Task> open) => _open = open;

    /// <summary>The paths among the command line arguments; options start with "-".</summary>
    public static string[] PathsFrom(IEnumerable<string> arguments) => arguments
        .Where(argument => argument.Length > 0 && !argument.StartsWith('-')).Select(FullPath).ToArray();

    // macOS ends the path of a folder with a slash.
    private static string FullPath(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    public Task OpenStartPathsAsync(IReadOnlyList<string> paths)
    {
        _startPaths.UnionWith(paths);
        return Enqueue(paths);
    }

    public void OnActivated(object? sender, ActivatedEventArgs e)
    {
        if (e is FileActivatedEventArgs { Files: { } files })
            _ = OpenActivatedAsync(files.Select(file => file.TryGetLocalPath()).OfType<string>().ToArray());
    }

    /// <summary>macOS also reports command line arguments this way, so each of those is left out once.</summary>
    internal Task OpenActivatedAsync(IReadOnlyList<string> paths) =>
        Enqueue(paths.Select(FullPath).Where(path => !_startPaths.Remove(path)).ToArray());

    private Task Enqueue(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return _last;
        return _last = RunAsync(_last);
        async Task RunAsync(Task previous)
        {
            await previous;
            try { await _open(paths); }
            catch (Exception ex) { Serilog.Log.Error(ex, "Unable to open the requested folders"); }
        }
    }
}
