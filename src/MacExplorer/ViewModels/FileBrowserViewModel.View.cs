using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using MacExplorer.Services;

namespace MacExplorer.ViewModels;

public partial class FileBrowserViewModel
{
    [ObservableProperty] private int _viewModeIndex;
    [ObservableProperty] private IReadOnlyList<string> _visibleColumns = ExplorerColumnCatalog.Defaults;

    /// <summary>Looks up how a folder is shown. Set by the window.</summary>
    internal Func<string, FolderView>? ViewFor { get; set; }
    /// <summary>The view is changing because of the folder, not because the user chose it.</summary>
    internal bool IsApplyingView { get; private set; }

    /// <summary>Show the folder the way it was last set up.</summary>
    internal void ApplyView(string path)
    {
        if (ViewFor?.Invoke(path) is not { } view) return;
        Apply(() =>
        {
            ViewModeIndex = view.ViewModeIndex;
            if (!VisibleColumns.SequenceEqual(view.VisibleColumns)) VisibleColumns = view.VisibleColumns.ToArray();
            SetSort(view.SortColumn, view.SortDescending);
        });
    }

    /// <summary>The settings for this folder changed elsewhere.</summary>
    internal void ReapplyView()
    {
        var sort = (SortColumn, SortDescending);
        var keepsLocationSort = ShowsLocation && SortColumn == ExplorerColumnCatalog.Location;
        ApplyView(CurrentPath);
        if (keepsLocationSort) Apply(() => SetSort(sort.SortColumn, sort.SortDescending));
        else if (sort != (SortColumn, SortDescending)) OnPropertyChanged(nameof(Files));
    }

    private void Apply(Action change)
    {
        var nested = IsApplyingView;
        IsApplyingView = true;
        try { change(); }
        finally { IsApplyingView = nested; }
    }

    private void SetSort(string column, bool descending) => (SortColumn, SortDescending) = (column, descending);
}
