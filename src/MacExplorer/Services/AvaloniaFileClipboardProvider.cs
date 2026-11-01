using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;

namespace MacExplorer.Services;

public sealed class AvaloniaFileClipboardProvider : IFileClipboardProvider
{
    public async Task SetFilesAsync(IReadOnlyCollection<string> paths)
    {
        var window = GetMainWindow();
        if (window is null) return;
        var clipboard = window.Clipboard
            ?? throw new InvalidOperationException("The operating system clipboard is unavailable.");
        if (paths.Count == 0)
        {
            await clipboard.ClearAsync();
            return;
        }

        var itemTasks = paths.Select(async path =>
        {
            IStorageItem? item = Directory.Exists(path)
                ? await window.StorageProvider.TryGetFolderFromPathAsync(path)
                : await window.StorageProvider.TryGetFileFromPathAsync(path);
            if (item is null)
                throw new FileNotFoundException("The selected item is unavailable to the system clipboard.", path);
            return item;
        });
        var items = await Task.WhenAll(itemTasks);
        await clipboard.SetFilesAsync(items);
    }

    public async Task<IReadOnlyList<string>> GetFilesAsync()
    {
        var clipboard = GetMainWindow()?.Clipboard;
        if (clipboard is null) return Array.Empty<string>();
        var items = await clipboard.TryGetFilesAsync();
        if (items is null) return Array.Empty<string>();
        return items.Select(item => item.Path)
            .Where(path => path.IsFile)
            .Select(path => PathSafety.FullPath(path.LocalPath))
            .Distinct(PathSafety.Comparer)
            .ToArray();
    }

    private static Window? GetMainWindow()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return null;
        return desktop.Windows.FirstOrDefault(window => window.IsActive)
            ?? desktop.MainWindow
            ?? desktop.Windows.FirstOrDefault();
    }
}
