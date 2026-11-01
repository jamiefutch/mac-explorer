using System;
using System.Collections.ObjectModel;
using System.IO;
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
    }

}

public class SidebarItem
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Icon { get; set; } = string.Empty;
    public SidebarItemType ItemType { get; set; }
    public bool IsExpanded { get; set; }
    public bool IsSelected { get; set; }
}

public enum SidebarItemType
{
    Group,
    Folder,
    Drive,
    Cloud
}
