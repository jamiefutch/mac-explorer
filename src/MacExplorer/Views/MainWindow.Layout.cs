using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MacExplorer.Services;
using MacExplorer.Views;

namespace MacExplorer;

public partial class MainWindow
{
    private const double MinSidebarWidth = 140;
    private readonly DispatcherTimer _layoutTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private WindowLayout? _normalLayout;
    private double? _paneSplit;

    private void InitializeLayout()
    {
        _layoutTimer.Tick += (_, _) => SaveLayout();
        AddHandler(Thumb.DragCompletedEvent, (_, _) => ScheduleLayoutSave(), RoutingStrategies.Bubble, true);
        foreach (var pane in Panes) pane.ColumnLayoutChanged += OnColumnLayoutChanged;
    }

    private FolderPaneView[] Panes => [this.FindControl<FolderPaneView>("LeftPane")!, this.FindControl<FolderPaneView>("RightPane")!];
    private ColumnDefinition SidebarColumn => this.FindControl<Grid>("BodyGrid")!.ColumnDefinitions[0];

    private void RestoreLayout()
    {
        if (ViewModel is not { } vm) return;
        var locations = vm.Locations;
        if (locations.Window is { } saved)
        {
            var (position, size) = saved.Fit(Screens.All.Select(screen => (screen.WorkingArea, screen.Scaling)).ToArray(), new Size(MinWidth, MinHeight));
            (Width, Height) = (size.Width, size.Height);
            // Only the first window takes the saved place, or the windows would cover each other.
            if (App.Windows?.Windows.Any(window => !ReferenceEquals(window, this)) != true)
            {
                if (position is { } place) (WindowStartupLocation, Position) = (WindowStartupLocation.Manual, place);
                if (saved.IsMaximized) (_normalLayout, WindowState) = (saved, WindowState.Maximized);
            }
        }
        if (locations.SidebarWidth is { } sidebar) SidebarColumn.Width = new GridLength(sidebar);
        _paneSplit = locations.PaneSplit;
        ApplyPaneSplit();
        foreach (var pane in Panes) pane.ApplyColumnLayout(locations.ColumnLayout);
    }

    private void ApplyPaneSplit()
    {
        if (_paneSplit is not { } split || ViewModel?.IsDualPaneVisible != true) return;
        var columns = this.FindControl<Grid>("FolderGrid")!.ColumnDefinitions;
        columns[0].Width = new GridLength(split, GridUnitType.Star);
        columns[2].Width = new GridLength(1 - split, GridUnitType.Star);
    }

    private void CapturePaneSplit()
    {
        var columns = this.FindControl<Grid>("FolderGrid")!.ColumnDefinitions;
        var (left, right) = (columns[0].ActualWidth, columns[2].ActualWidth);
        if (columns[2].Width.Value > 0 && left > 0 && right > 0) _paneSplit = Math.Clamp(left / (left + right), 0.1, 0.9);
    }

    private void OnColumnLayoutChanged(object? sender, EventArgs e)
    {
        if (ViewModel is not { } vm || sender is not FolderPaneView changed) return;
        vm.Locations.ColumnLayout = changed.GetColumnLayout();
        foreach (var pane in Panes.Where(pane => !ReferenceEquals(pane, changed))) pane.ApplyColumnLayout(vm.Locations.ColumnLayout);
        ScheduleLayoutSave();
    }

    private void ScheduleLayoutSave()
    {
        if (!IsVisible) return;
        _layoutTimer.Stop();
        _layoutTimer.Start();
    }

    private void SaveLayout()
    {
        _layoutTimer.Stop();
        if (ViewModel is not { } vm || !IsVisible) return;
        if (WindowState == WindowState.Normal)
            _normalLayout = new WindowLayout { X = Position.X, Y = Position.Y, Width = ClientSize.Width, Height = ClientSize.Height };
        if (_normalLayout is not null && WindowState is WindowState.Normal or WindowState.Maximized)
            vm.Locations.Window = _normalLayout with { IsMaximized = WindowState == WindowState.Maximized };
        if (SidebarColumn.Width is { IsAbsolute: true, Value: >= MinSidebarWidth and var sidebar }) vm.Locations.SidebarWidth = sidebar;
        CapturePaneSplit();
        vm.Locations.PaneSplit = _paneSplit;
        vm.SaveLayout();
    }
}
