using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

public partial class MainWindowViewModel
{
    public int ViewModeIndex
    {
        get => ActiveBrowser.ViewModeIndex;
        set { if (value is >= 0 and <= 2) ActiveBrowser.ViewModeIndex = value; }
    }
    public IReadOnlyList<string> VisibleColumns => ActiveBrowser.VisibleColumns;
    public bool HasOwnView => _locations.HasOwnView(ActiveBrowser.CurrentPath);
    internal ExplorerLocations Locations => _locations;

    public void ToggleColumn(string columnId)
    {
        if (!ExplorerColumnCatalog.All.Any(column => column.Id == columnId) || columnId == ExplorerColumnCatalog.Name) return;
        var columns = VisibleColumns.ToList();
        if (!columns.Remove(columnId)) columns.Add(columnId);
        ActiveBrowser.VisibleColumns = ExplorerColumnCatalog.Normalize(columns);
    }

    public void ResetColumns() => ActiveBrowser.VisibleColumns = ExplorerColumnCatalog.Defaults;

    /// <summary>Show every folder without its own view like the current one.</summary>
    public void UseViewAsDefault()
    {
        _locations.UseViewAsDefault(ActiveBrowser.CurrentPath);
        PersistUiSettings();
    }

    public void ResetFolderView()
    {
        _locations.ResetView(ActiveBrowser.CurrentPath);
        PersistUiSettings();
    }

    internal void SaveLayout() => PersistUiSettings();

    private void OnViewsChanged(object? sender, EventArgs e)
    {
        foreach (var browser in AllBrowsers().ToArray()) browser.ReapplyView();
        NotifyView();
    }

    private void OnBrowserViewChanged(FileBrowserViewModel browser, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (nameof(FileBrowserViewModel.ViewModeIndex) or nameof(FileBrowserViewModel.VisibleColumns)
            or nameof(FileBrowserViewModel.SortColumn) or nameof(FileBrowserViewModel.SortDescending))) return;
        if (!browser.IsApplyingView) RememberView(browser);
        if (browser == ActiveBrowser) NotifyView();
    }

    private void RememberView(FileBrowserViewModel browser)
    {
        var saved = _locations.ViewFor(browser.CurrentPath);
        // Original locations and search locations exist only in the current list.
        var sortsByLocation = browser.SortColumn == ExplorerColumnCatalog.Location;
        var view = new FolderView
        {
            Path = browser.CurrentPath, ViewModeIndex = browser.ViewModeIndex,
            SortColumn = sortsByLocation ? saved.SortColumn : browser.SortColumn,
            SortDescending = sortsByLocation ? saved.SortDescending : browser.SortDescending,
            VisibleColumns = browser.VisibleColumns.ToList()
        };
        if (view.LooksLike(saved)) return;
        _locations.SetView(view);
        PersistUiSettings();
    }

    private void NotifyView()
    {
        OnPropertyChanged(nameof(ViewModeIndex));
        OnPropertyChanged(nameof(IsDetailsView));
        OnPropertyChanged(nameof(IsListView));
        OnPropertyChanged(nameof(IsIconView));
        OnPropertyChanged(nameof(VisibleColumns));
        OnPropertyChanged(nameof(HasOwnView));
    }
}
