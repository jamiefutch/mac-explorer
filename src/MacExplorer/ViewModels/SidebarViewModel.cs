using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

/// <summary>
/// View model for the sidebar
/// </summary>
public partial class SidebarViewModel : ViewModelBase
{
    private readonly ExplorerLocations _locations;

    [ObservableProperty]
    private ObservableCollection<SidebarItem> _items = new ObservableCollection<SidebarItem>();

    public SidebarViewModel(ExplorerLocations? locations = null)
    {
        _locations = locations ?? ExplorerLocations.CreateDefault();
        LoadItems();
        _locations.QuickAccessPathsChanged += OnQuickAccessPathsChanged;
    }

    public void Dispose() => _locations.QuickAccessPathsChanged -= OnQuickAccessPathsChanged;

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
        RefreshUserItems();
    }

}

public class SidebarItem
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
}

public enum SidebarItemType
{
    Group,
    Folder,
    Drive,
    Cloud,
    Search
}
