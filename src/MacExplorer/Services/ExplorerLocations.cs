using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;

namespace MacExplorer.Services;

public sealed class SessionTab
{
    public string LeftPath { get; set; } = string.Empty;
    public string RightPath { get; set; } = string.Empty;
}

public sealed class SavedSearch
{
    public string Name { get; set; } = string.Empty;
    public string Folder { get; set; } = string.Empty;
    public string Query { get; set; } = string.Empty;
}

/// <summary>Configurable paths for quick access and the initial folder panes.</summary>
public sealed class ExplorerLocations
{
    public string HomePath { get; set; } = string.Empty;
    public string DesktopPath { get; set; } = string.Empty;
    public string DocumentsPath { get; set; } = string.Empty;
    public string DownloadsPath { get; set; } = string.Empty;
    public string PicturesPath { get; set; } = string.Empty;
    public string MusicPath { get; set; } = string.Empty;
    public string VideosPath { get; set; } = string.Empty;
    public string ICloudDrivePath { get; set; } = string.Empty;
    public string InitialLeftPath { get; set; } = string.Empty;
    public string InitialRightPath { get; set; } = string.Empty;
    public string ThemeId { get; set; } = "system";
    public int ViewModeIndex { get; set; }
    public bool IsDualPaneVisible { get; set; }
    public bool ShowDotFiles { get; set; }
    public bool ShowStatusMessages { get; set; } = true;
    /// <summary>Watch the active folder and refresh automatically when it changes.</summary>
    public bool LiveRefreshEnabled { get; set; } = true;
    /// <summary>Visible Details columns. Null means this setting was not saved by an older version.</summary>
    public List<string>? VisibleColumns { get; set; }
    public List<string> QuickAccessPaths { get; set; } = new();
    public List<SavedSearch> SavedSearches { get; set; } = new();
    public bool ShowGitStatus { get; set; } = true;
    /// <summary>Off by default: measuring reads every folder below the current one.</summary>
    public bool ShowFolderSizes { get; set; }
    public bool IsPreviewVisible { get; set; }
    /// <summary>Reopen the tabs of the last closed window at launch.</summary>
    public bool RestoreSession { get; set; } = true;
    public List<SessionTab> SessionTabs { get; set; } = new();
    public int SessionActiveTab { get; set; }
    public string SortColumn { get; set; } = ExplorerColumnCatalog.Name;
    public bool SortDescending { get; set; }
    /// <summary>Visited folders, most recent first.</summary>
    public List<string> RecentFolders { get; set; } = new();
    public const int MaxRecentFolders = 30;

    public void AddRecentFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        RecentFolders.RemoveAll(existing => PathSafety.Comparer.Equals(existing, path));
        RecentFolders.Insert(0, path);
        if (RecentFolders.Count > MaxRecentFolders) RecentFolders.RemoveRange(MaxRecentFolders, RecentFolders.Count - MaxRecentFolders);
    }
    public event EventHandler? QuickAccessPathsChanged;
    public event EventHandler? VisibleColumnsChanged;

    public bool AddQuickAccessPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !Directory.Exists(path)) return false;
        try { path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
        QuickAccessPaths ??= new();
        if (QuickAccessPaths.Any(existing => PathSafety.Comparer.Equals(existing, path))) return false;
        QuickAccessPaths.Add(path);
        QuickAccessPathsChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool RemoveQuickAccessPath(string path)
    {
        if (QuickAccessPaths is null) return false;
        var index = QuickAccessPaths.FindIndex(existing => PathSafety.Comparer.Equals(existing, path));
        if (index < 0) return false;
        QuickAccessPaths.RemoveAt(index);
        QuickAccessPathsChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Adds a search, replacing one with the same name.</summary>
    public void SaveSearch(SavedSearch search)
    {
        SavedSearches.RemoveAll(existing => existing.Name == search.Name);
        SavedSearches.Add(search);
        QuickAccessPathsChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool RemoveSavedSearch(string name)
    {
        if (SavedSearches.RemoveAll(existing => existing.Name == name) == 0) return false;
        QuickAccessPathsChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void SetVisibleColumns(IEnumerable<string> columns)
    {
        VisibleColumns = ExplorerColumnCatalog.Normalize(columns);
        VisibleColumnsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Create platform-known folder defaults for paths not configured by the user.</summary>
    public static ExplorerLocations CreateDefault()
    {
        var home = GetPath(Environment.SpecialFolder.UserProfile, AppContext.BaseDirectory);
        var desktop = GetPath(Environment.SpecialFolder.Desktop, home);
        var documents = GetPath(Environment.SpecialFolder.MyDocuments, home);
        return new ExplorerLocations
        {
            HomePath = home,
            DesktopPath = desktop,
            DocumentsPath = documents,
            DownloadsPath = Path.Combine(home, "Downloads"),
            PicturesPath = GetPath(Environment.SpecialFolder.MyPictures, home),
            MusicPath = GetPath(Environment.SpecialFolder.MyMusic, home),
            VideosPath = GetPath(Environment.SpecialFolder.MyVideos, home),
            ICloudDrivePath = OperatingSystem.IsMacOS()
                ? Path.Combine(home, "Library", "Mobile Documents", "com~apple~CloudDocs")
                : string.Empty,
            InitialLeftPath = home,
            InitialRightPath = documents
        };
    }

    /// <summary>Returns a copy with missing or non-absolute configured paths replaced by defaults.</summary>
    public ExplorerLocations WithFallbacks(ExplorerLocations defaults) => new()
    {
        HomePath = Resolve(HomePath, defaults.HomePath),
        DesktopPath = Resolve(DesktopPath, defaults.DesktopPath),
        DocumentsPath = Resolve(DocumentsPath, defaults.DocumentsPath),
        DownloadsPath = Resolve(DownloadsPath, defaults.DownloadsPath),
        PicturesPath = Resolve(PicturesPath, defaults.PicturesPath),
        MusicPath = Resolve(MusicPath, defaults.MusicPath),
        VideosPath = Resolve(VideosPath, defaults.VideosPath),
        ICloudDrivePath = Resolve(ICloudDrivePath, defaults.ICloudDrivePath),
        InitialLeftPath = Resolve(InitialLeftPath, defaults.InitialLeftPath),
        InitialRightPath = Resolve(InitialRightPath, defaults.InitialRightPath),
        ThemeId = ThemeId ?? "system",
        ViewModeIndex = Math.Clamp(ViewModeIndex, 0, 2),
        IsDualPaneVisible = IsDualPaneVisible,
        ShowDotFiles = ShowDotFiles,
        ShowStatusMessages = ShowStatusMessages,
        LiveRefreshEnabled = LiveRefreshEnabled,
        IsPreviewVisible = IsPreviewVisible,
        SavedSearches = (SavedSearches ?? new()).Where(search => search is { Name.Length: > 0, Query.Length: > 0 } && Path.IsPathFullyQualified(search.Folder ?? string.Empty)).ToList(),
        ShowGitStatus = ShowGitStatus,
        ShowFolderSizes = ShowFolderSizes,
        RestoreSession = RestoreSession,
        SessionTabs = (SessionTabs ?? new()).Where(tab => tab is not null).ToList(),
        SessionActiveTab = SessionActiveTab,
        SortColumn = ExplorerColumnCatalog.All.Any(column => column.Id == SortColumn) ? SortColumn : ExplorerColumnCatalog.Name,
        SortDescending = SortDescending,
        RecentFolders = (RecentFolders ?? new()).Where(path => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)).Take(MaxRecentFolders).ToList(),
        QuickAccessPaths = (QuickAccessPaths ?? new List<string>()).Where(path => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)).Select(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))).Distinct(PathSafety.Comparer).ToList(),
        VisibleColumns = VisibleColumns is null ? null : ExplorerColumnCatalog.Normalize(VisibleColumns)
    };

    private static string GetPath(Environment.SpecialFolder folder, string fallback)
    {
        var path = Environment.GetFolderPath(folder);
        return string.IsNullOrWhiteSpace(path) ? fallback : Path.GetFullPath(path);
    }

    private static string Resolve(string? configured, string fallback) =>
        !string.IsNullOrWhiteSpace(configured) && Path.IsPathFullyQualified(configured)
            ? Path.GetFullPath(configured)
            : fallback;
}
