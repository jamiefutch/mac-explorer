using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MacExplorer.Dialogs;
using MacExplorer.Input;
using MacExplorer.Models;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

/// <summary>Ejects drives for one window and makes its panes let go of them.</summary>
internal sealed class DriveActions(IDriveEjector? ejector, SidebarViewModel sidebar, Func<FileBrowserViewModel[]> getBrowsers,
    Func<FileBrowserViewModel> getActiveBrowser, Func<string, bool> isBusy, Func<IExplorerDialogService?> getDialogs)
{
    private readonly HashSet<string> _ejecting = new(PathSafety.Comparer);

    public void Attach()
    {
        if (ejector is null) return;
        ejector.Ejecting += OnEjecting;
        ejector.Finished += OnEjectFinished;
    }

    public void Detach()
    {
        if (ejector is null) return;
        ejector.Ejecting -= OnEjecting;
        ejector.Finished -= OnEjectFinished;
    }

    /// <summary>A pane that opens while a drive is being ejected must not hold on to it either.</summary>
    public void Release(FileBrowserViewModel browser)
    {
        foreach (var path in _ejecting) browser.ReleaseVolume(path);
    }

    /// <summary>Panes leave a drive that is being ejected once the outcome is known.</summary>
    public void Leave(IReadOnlyList<string> removedPaths)
    {
        foreach (var path in removedPaths.Where(path => !_ejecting.Contains(path)))
            foreach (var browser in getBrowsers()) _ = LeaveAsync(browser, path);
    }

    private static async Task LeaveAsync(FileBrowserViewModel browser, string path, string? message = null)
    {
        try { await browser.LeaveRemovedVolumeAsync(path, message); }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Unable to leave removed drive {Path}", path);
            browser.StatusMessage = $"Unable to leave removed drive: {ex.Message}";
        }
    }

    private void OnEjecting(object? sender, DriveEjectEventArgs e)
    {
        var paths = e.Volumes.Select(volume => volume.Path).ToArray();
        e.IsBusy |= paths.Any(path => isBusy(path));
        if (e.IsBusy) return;
        foreach (var path in paths)
        {
            _ejecting.Add(path);
            foreach (var browser in getBrowsers()) browser.ReleaseVolume(path);
        }
    }

    private void OnEjectFinished(object? sender, DriveEjectEventArgs e)
    {
        sidebar.RefreshDrives();
        foreach (var volume in e.Volumes)
        {
            _ejecting.Remove(volume.Path);
            var mounted = FindVolume(volume.Path) is not null;
            foreach (var browser in getBrowsers())
            {
                browser.ResumeWatching(volume.Path);
                if (!mounted) _ = LeaveAsync(browser, volume.Path, e.Succeeded ? EjectedMessage(volume) : null);
            }
        }
    }

    private VolumeInfo? FindVolume(string path) =>
        sidebar.Volumes?.Volumes.FirstOrDefault(volume => volume.Path == path);

    private static string EjectedMessage(VolumeInfo volume) => volume.Ejection == DriveEjection.DiskutilEject
        ? $"\"{volume.Name}\" was ejected and is safe to remove." : $"\"{volume.Name}\" was unmounted.";

    public bool CanEject(SidebarItem? item) => item is { ItemType: SidebarItemType.Drive }
        && ejector?.IsEjecting(item.Path) == false && FindVolume(item.Path) is { Ejection: not DriveEjection.None };

    public async Task EjectAsync(SidebarItem? item)
    {
        if (ejector is null || item is null || FindVolume(item.Path) is not { } volume) return;
        var browser = getActiveBrowser();
        browser.StatusMessage = $"Ejecting \"{volume.Name}\"…";
        var result = await ejector.EjectAsync(volume);
        browser.StatusMessage = result.Outcome switch
        {
            EjectOutcome.Succeeded => EjectedMessage(volume),
            EjectOutcome.InUse => $"\"{volume.Name}\" is in use by {result.Detail ?? "another app"}. Close anything open on it and try again.",
            EjectOutcome.BusyHere => $"Mac Explorer is still working with files on \"{volume.Name}\". Wait for that to finish, or cancel it, and try again.",
            EjectOutcome.AlreadyEjecting => $"\"{volume.Name}\" is already being ejected.",
            EjectOutcome.NotRemovable => $"\"{volume.Name}\" is an internal drive and cannot be ejected.",
            EjectOutcome.TimedOut => $"\"{volume.Name}\" has not finished ejecting. Do not unplug it until it disappears from the sidebar.",
            _ => $"\"{volume.Name}\" could not be ejected: {result.Detail}"
        };
        if (getDialogs() is { } dialogs && result.Outcome is not (EjectOutcome.Succeeded or EjectOutcome.AlreadyEjecting))
            await dialogs.ShowMessageAsync($"Could not eject \"{volume.Name}\"", browser.StatusMessage);
    }
}
