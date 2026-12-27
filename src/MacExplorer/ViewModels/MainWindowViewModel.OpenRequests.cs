using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using MacExplorer.Models;

namespace MacExplorer.ViewModels;

public partial class MainWindowViewModel
{
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Open each path in its own tab after the saved tabs are restored. A file is selected in its folder.</summary>
    public async Task OpenPathsAsync(IReadOnlyList<string> paths)
    {
        await _ready.Task;
        var missing = new List<string>();
        foreach (var path in paths)
        {
            var (exists, isFolder) = await Task.Run(() => Directory.Exists(path)
                ? (true, new DirectoryItem(new DirectoryInfo(path)).OpensAsFolder) : (File.Exists(path), false));
            var folder = isFolder ? path : Path.GetDirectoryName(path);
            if (!exists || folder is null) missing.Add(path);
            else if (await OpenTabAsync(folder) is { } tab)
            {
                if (!isFolder) await tab.LeftBrowser.ShowInEnclosingFolderAsync(path);
                Serilog.Log.Information("Opened {Path:l}", path);
            }
        }
        if (missing.Count == 0) return;
        var message = $"These items do not exist or are not available:\n\n{string.Join("\n", missing)}";
        ActiveBrowser.StatusMessage = message.ReplaceLineEndings(" ");
        if (_dialogs is not null) await _dialogs.ShowMessageAsync("Could not open", message);
    }
}
