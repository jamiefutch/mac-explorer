using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private static readonly ThemeCatalogEntry SystemTheme = new("system", "System", "System");
    private readonly ExplorerLocations _locations;
    private readonly SettingsService? _storage;
    private readonly ThemeService? _themes;
    [ObservableProperty] private string? _themeError;

    public SettingsViewModel(ExplorerLocations locations, SettingsService? storage = null, ThemeService? themes = null, ExplorerLocations? defaults = null)
    {
        (_locations, _storage, _themes) = (locations, storage, themes);
        defaults ??= ExplorerLocations.CreateDefault();
        FolderSetting Folder(string label, string name, Func<ExplorerLocations, string> read, Action<string> write, bool isOptional = false) =>
            new(label, read(defaults), () => read(_locations), path => Change(() => write(path), name), isOptional);
        StartFolders =
        [
            Folder("Left pane", nameof(ExplorerLocations.InitialLeftPath), item => item.InitialLeftPath, path => _locations.InitialLeftPath = path),
            Folder("Right pane", nameof(ExplorerLocations.InitialRightPath), item => item.InitialRightPath, path => _locations.InitialRightPath = path)
        ];
        SidebarFolders =
        [
            Folder("Home", nameof(ExplorerLocations.HomePath), item => item.HomePath, path => _locations.HomePath = path),
            Folder("Desktop", nameof(ExplorerLocations.DesktopPath), item => item.DesktopPath, path => _locations.DesktopPath = path),
            Folder("Documents", nameof(ExplorerLocations.DocumentsPath), item => item.DocumentsPath, path => _locations.DocumentsPath = path),
            Folder("Downloads", nameof(ExplorerLocations.DownloadsPath), item => item.DownloadsPath, path => _locations.DownloadsPath = path),
            Folder("Pictures", nameof(ExplorerLocations.PicturesPath), item => item.PicturesPath, path => _locations.PicturesPath = path),
            Folder("Music", nameof(ExplorerLocations.MusicPath), item => item.MusicPath, path => _locations.MusicPath = path),
            Folder("Movies", nameof(ExplorerLocations.VideosPath), item => item.VideosPath, path => _locations.VideosPath = path),
            Folder("iCloud Drive", nameof(ExplorerLocations.ICloudDrivePath), item => item.ICloudDrivePath, path => _locations.ICloudDrivePath = path, isOptional: true)
        ];
        Columns = ExplorerColumnCatalog.All.Select(column => new ColumnSetting(this, column.Id, column.Header)).ToList();
        _locations.SettingChanged += (_, _) => Refresh();
        _locations.ViewsChanged += (_, _) => Refresh();
        if (_themes is null) return;
        _themes.Changed += (_, _) => Refresh();
        _themes.Reloaded += (_, _) => Refresh();
    }

    public IReadOnlyList<FolderSetting> StartFolders { get; }
    public IReadOnlyList<FolderSetting> SidebarFolders { get; }
    public IReadOnlyList<ColumnSetting> Columns { get; }

    public IReadOnlyList<ThemeCatalogEntry> Themes => [SystemTheme, .. _themes?.Catalog ?? []];
    public ThemeCatalogEntry? Theme
    {
        get => Themes.FirstOrDefault(theme => theme.Id.Equals(_locations.ThemeId, StringComparison.OrdinalIgnoreCase)) ?? SystemTheme;
        set
        {
            if (value is null || _themes is null || value.Id.Equals(_locations.ThemeId, StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                _themes.Select(value.Id);
                ThemeError = null;
            }
            catch (Exception ex)
            {
                Serilog.Log.Error(ex, "Unable to save the theme");
                ThemeError = $"The theme could not be saved: {ex.Message}";
                OnPropertyChanged();
            }
        }
    }

    public bool RestoreSession { get => _locations.RestoreSession; set => Set(_locations.RestoreSession, value, () => _locations.RestoreSession = value); }
    public bool ShowDotFiles { get => _locations.ShowDotFiles; set => Set(_locations.ShowDotFiles, value, () => _locations.ShowDotFiles = value); }
    public bool LiveRefreshEnabled { get => _locations.LiveRefreshEnabled; set => Set(_locations.LiveRefreshEnabled, value, () => _locations.LiveRefreshEnabled = value); }
    public bool ShowGitStatus { get => _locations.ShowGitStatus; set => Set(_locations.ShowGitStatus, value, () => _locations.ShowGitStatus = value); }
    public bool ShowFolderSizes { get => _locations.ShowFolderSizes; set => Set(_locations.ShowFolderSizes, value, () => _locations.ShowFolderSizes = value); }
    public bool IsDualPaneVisible { get => _locations.IsDualPaneVisible; set => Set(_locations.IsDualPaneVisible, value, () => _locations.IsDualPaneVisible = value); }
    public bool IsPreviewVisible { get => _locations.IsPreviewVisible; set => Set(_locations.IsPreviewVisible, value, () => _locations.IsPreviewVisible = value); }
    public bool ShowStatusMessages { get => _locations.ShowStatusMessages; set => Set(_locations.ShowStatusMessages, value, () => _locations.ShowStatusMessages = value); }

    public int ViewModeIndex
    {
        get => _locations.ViewFor(string.Empty).ViewModeIndex;
        set { if (value is >= 0 and <= 2 && value != ViewModeIndex) ChangeView(view => view.ViewModeIndex = value); }
    }

    internal bool IsColumnShown(string id) => _locations.ViewFor(string.Empty).VisibleColumns.Contains(id);
    internal void ShowColumn(string id, bool isShown)
    {
        if (isShown == IsColumnShown(id)) return;
        ChangeView(view => view.VisibleColumns = view.VisibleColumns.Where(column => column != id).Concat(isShown ? [id] : []).ToList());
    }

    public Task CheckFoldersAsync()
    {
        ThemeError = null;
        Refresh();
        return Task.WhenAll(StartFolders.Concat(SidebarFolders).Select(folder => folder.CheckAsync()));
    }

    [RelayCommand]
    private Task RestoreGeneralAsync()
    {
        RestoreSession = true;
        Theme = SystemTheme;
        return Task.WhenAll(StartFolders.Select(folder => folder.ResetAsync()));
    }

    [RelayCommand]
    private void RestoreFiles() => (ShowDotFiles, LiveRefreshEnabled, ShowGitStatus, ShowFolderSizes) = (false, true, true, false);

    [RelayCommand]
    private Task RestoreSidebarAsync() => Task.WhenAll(SidebarFolders.Select(folder => folder.ResetAsync()));

    [RelayCommand]
    private void RestoreView()
    {
        (IsDualPaneVisible, IsPreviewVisible, ShowStatusMessages) = (false, false, true);
        ChangeView(view => (view.ViewModeIndex, view.SortColumn, view.SortDescending, view.VisibleColumns) =
            (0, ExplorerColumnCatalog.Name, false, ExplorerColumnCatalog.Defaults.ToList()));
    }

    private void Set(bool current, bool value, Action write, [CallerMemberName] string name = "")
    {
        if (current != value) Change(write, name);
    }

    private void Change(Action write, string name)
    {
        write();
        _storage?.SaveSoon(_locations);
        _locations.NotifySettingChanged(this, name);
    }

    private void ChangeView(Action<FolderView> change)
    {
        var view = _locations.ViewFor(string.Empty);
        change(view);
        _locations.SetView(view);
        _storage?.SaveSoon(_locations);
    }

    private void Refresh()
    {
        foreach (var name in new[] { nameof(Themes), nameof(Theme), nameof(RestoreSession), nameof(ShowDotFiles), nameof(LiveRefreshEnabled),
            nameof(ShowGitStatus), nameof(ShowFolderSizes), nameof(IsDualPaneVisible), nameof(IsPreviewVisible), nameof(ShowStatusMessages), nameof(ViewModeIndex) })
            if (name != nameof(Themes) || _themes?.Catalog != _shownCatalog) OnPropertyChanged(name);
        _shownCatalog = _themes?.Catalog;
        foreach (var column in Columns) column.Refresh();
    }
    private IReadOnlyList<ThemeCatalogEntry>? _shownCatalog;
}

public sealed class ColumnSetting(SettingsViewModel settings, string id, string header) : ObservableObject
{
    public string Header { get; } = header;
    public bool CanChange => id != ExplorerColumnCatalog.Name;
    public bool IsShown { get => settings.IsColumnShown(id); set => settings.ShowColumn(id, value); }
    internal void Refresh() => OnPropertyChanged(nameof(IsShown));
}
