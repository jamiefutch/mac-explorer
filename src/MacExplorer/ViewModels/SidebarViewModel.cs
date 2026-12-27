using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using MacExplorer.Models;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

/// <summary>
/// View model for the sidebar
/// </summary>
public partial class SidebarViewModel : ViewModelBase
{
    private readonly ExplorerLocations _locations;
    private readonly string? _trashPath;
    private bool _disposed;

    [ObservableProperty]
    private ObservableCollection<SidebarItem> _items = new ObservableCollection<SidebarItem>();

    internal IVolumeMonitor? Volumes { get; }

    /// <summary>Raised on the UI thread after drive items change, with the paths that disappeared.</summary>
    internal event Action<IReadOnlyList<string>>? DrivesChanged;

    public SidebarViewModel(ExplorerLocations? locations = null, IVolumeMonitor? volumes = null, TrashService? trash = null)
    {
        _trashPath = trash?.TrashPath;
        _locations = locations ?? ExplorerLocations.CreateDefault();
        LoadItems();
        _locations.QuickAccessPathsChanged += OnQuickAccessPathsChanged;
        Volumes = volumes;
        if (volumes is null) return;
        // Subscribe before reading the snapshot so that no change falls in between.
        volumes.Changed += OnVolumesChanged;
        RefreshDrives();
    }

    // Deliberately not IDisposable: the root service provider would retain every transient instance.
    public void Dispose()
    {
        _disposed = true;
        _locations.QuickAccessPathsChanged -= OnQuickAccessPathsChanged;
        if (Volumes is not null) Volumes.Changed -= OnVolumesChanged;
    }

    private void OnVolumesChanged(object? sender, EventArgs e)
    {
        if (Avalonia.Application.Current == null || Dispatcher.UIThread.CheckAccess()) RefreshDrives();
        else Dispatcher.UIThread.Post(RefreshDrives);
    }

    internal void RefreshDrives()
    {
        if (_disposed || Volumes is null) return;
        var volumes = Volumes.Volumes;
        var outdated = Items.Where(item => item.ItemType == SidebarItemType.Drive
            && !volumes.Any(volume => IsSame(item, volume))).ToArray();
        foreach (var item in outdated) Items.Remove(item);
        var changed = outdated.Length > 0;
        // The remaining drives are a subsequence of the sorted snapshot, so only gaps need filling.
        var index = Items.TakeWhile(item => item.ItemType != SidebarItemType.Drive && !item.IsUserAdded).Count();
        foreach (var volume in volumes)
        {
            if (index == Items.Count || !IsSame(Items[index], volume))
            {
                Items.Insert(index, new SidebarItem { Name = volume.Name, Path = volume.Path, ItemType = SidebarItemType.Drive });
                changed = true;
            }
            Items[index].FreeSpace = volume.FreeBytes is { } bytes
                ? $"{FileSystemObject.FormatBytes(bytes)} free" : null;
            index++;
        }
        if (changed)
            DrivesChanged?.Invoke(outdated.Select(item => item.Path)
                .Except(volumes.Select(volume => volume.Path), PathSafety.Comparer).ToArray());

        static bool IsSame(SidebarItem item, VolumeInfo volume) => item.ItemType == SidebarItemType.Drive
            && item.Name == volume.Name && item.Path == volume.Path;
    }

    private void OnQuickAccessPathsChanged(object? sender, EventArgs e) => RefreshUserItems();

    private void RefreshUserItems()
    {
        foreach (var item in Items.Where(item => item.IsUserAdded).ToArray()) Items.Remove(item);
        foreach (var path in _locations.QuickAccessPaths ?? new())
            Items.Add(new SidebarItem { Name = System.IO.Path.GetFileName(path) is { Length: > 0 } name ? name : path,
                Path = path, ItemType = SidebarItemType.Folder, IsUserAdded = true });
        foreach (var search in _locations.SavedSearches)
            Items.Add(new SidebarItem { Name = search.Name, Path = search.Folder, Query = search.Query,
                ItemType = SidebarItemType.Search, IsUserAdded = true });
    }

    internal void Reload()
    {
        LoadItems();
        RefreshDrives();
    }

    private void LoadItems()
    {
        Items.Clear();

        Items.Add(new SidebarItem
        {
            Name = "Home",
            Path = _locations.HomePath,
            Icon = "⌂",
            ItemType = SidebarItemType.Folder
        });

        // Desktop
        Items.Add(new SidebarItem
        {
            Name = "Desktop",
            Path = _locations.DesktopPath,
            Icon = "▣",
            ItemType = SidebarItemType.Folder
        });

        // Documents
        Items.Add(new SidebarItem
        {
            Name = "Documents",
            Path = _locations.DocumentsPath,
            Icon = "▤",
            ItemType = SidebarItemType.Folder
        });

        // Downloads
        Items.Add(new SidebarItem
        {
            Name = "Downloads",
            Path = _locations.DownloadsPath,
            Icon = "↓",
            ItemType = SidebarItemType.Folder
        });

        // Pictures
        Items.Add(new SidebarItem
        {
            Name = "Pictures",
            Path = _locations.PicturesPath,
            Icon = "▧",
            ItemType = SidebarItemType.Folder
        });

        // Music
        Items.Add(new SidebarItem
        {
            Name = "Music",
            Path = _locations.MusicPath,
            Icon = "♫",
            ItemType = SidebarItemType.Folder
        });

        // Movies
        Items.Add(new SidebarItem
        {
            Name = "Movies",
            Path = _locations.VideosPath,
            Icon = "▷",
            ItemType = SidebarItemType.Folder
        });

        if (Directory.Exists(_locations.ICloudDrivePath))
        {
            Items.Add(new SidebarItem
            {
                Name = "iCloud Drive",
                Path = _locations.ICloudDrivePath,
                Icon = "☁",
                ItemType = SidebarItemType.Cloud
            });
        }
        if (_trashPath is not null)
            Items.Add(new SidebarItem { Name = "Trash", Path = _trashPath, ItemType = SidebarItemType.Trash });
        RefreshUserItems();
    }

}

public partial class SidebarItem : ObservableObject
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    /// <summary>For a saved search, what to look for in <see cref="Path"/>.</summary>
    public string Query { get; set; } = string.Empty;
    public string Icon { get; set; } = string.Empty;
    public SidebarItemType ItemType { get; set; }
    public bool IsUserAdded { get; set; }
    public bool IsExpanded { get; set; }
    public bool IsSelected { get; set; }

    /// <summary>For example "12.3 GB free"; null when unknown or not a drive.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Description), nameof(ToolTip))]
    private string? _freeSpace;

    public string Description => FreeSpace is null ? Name : $"{Name}, {FreeSpace}";
    public string? ToolTip => ItemType == SidebarItemType.Drive ? Description : null;
}

public enum SidebarItemType
{
    Group,
    Folder,
    Drive,
    Cloud,
    Search,
    Trash
}
