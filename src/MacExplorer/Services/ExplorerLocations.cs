using System;
using System.IO;
using System.Collections.Generic;

namespace MacExplorer.Services;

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
    public event EventHandler? VisibleColumnsChanged;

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
