using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Threading;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using MacExplorer.Views;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Views;

public sealed class WindowLayoutTests
{
    private static MainWindow Launch(ExplorerLocations locations)
    {
        var fixture = new ExplorerFixture();
        var left = fixture.Browser();
        var window = new MainWindow(new MainWindowViewModel(left, new SidebarViewModel(locations), Mock.Of<IDualPaneService>(), left,
            fixture.Browser(), locations: locations, browserFactory: fixture.Browser));
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [AvaloniaFact]
    public void ARestartKeepsSizePositionSidebarAndColumns()
    {
        var locations = new ExplorerLocations { InitialLeftPath = "/", InitialRightPath = "/", IsDualPaneVisible = true, RestoreSession = false };
        var window = Launch(locations);
        (window.Width, window.Height) = (1100, 700);
        window.Position = new PixelPoint(120, 90);
        window.FindControl<Grid>("BodyGrid")!.ColumnDefinitions[0].Width = new GridLength(222);
        var panes = window.FindControl<Grid>("FolderGrid")!.ColumnDefinitions;
        (panes[0].Width, panes[2].Width) = (new GridLength(3, GridUnitType.Star), new GridLength(1, GridUnitType.Star));
        var details = window.FindControl<FolderPaneView>("LeftPane")!.FindControl<DataGrid>("Details")!;
        details.Columns.Single(column => column.SortMemberPath == "Type").DisplayIndex = 0;
        Dispatcher.UIThread.RunJobs();
        var header = details.GetVisualDescendants().OfType<DataGridColumnHeader>().Single(item => item.Content as string == "Name");
        var edge = header.TranslatePoint(new Point(header.Bounds.Width - 2, header.Bounds.Height / 2), window)!.Value;
        window.MouseDown(edge, MouseButton.Left);
        window.MouseMove(edge + new Point(20, 0), RawInputModifiers.LeftMouseButton);
        window.MouseMove(edge + new Point(40, 0), RawInputModifiers.LeftMouseButton);
        window.MouseUp(edge + new Point(40, 0), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        double[] Widths(DataGrid grid) => grid.Columns.Where(column => column.IsVisible).Select(column => Math.Round(column.ActualWidth)).ToArray();
        var widths = Widths(details);
        Assert.NotEqual(165, widths[1]);
        window.Close();

        var next = Launch(locations.WithFallbacks(new ExplorerLocations()));
        try
        {
            Assert.Equal(new Size(1100, 700), next.ClientSize);
            Assert.Equal(new PixelPoint(120, 90), next.Position);
            Assert.Equal(222, next.FindControl<Grid>("BodyGrid")!.ColumnDefinitions[0].ActualWidth);
            var split = next.FindControl<Grid>("FolderGrid")!.ColumnDefinitions;
            Assert.Equal(3, split[0].ActualWidth / split[2].ActualWidth, 0.1);
            foreach (var pane in new[] { "LeftPane", "RightPane" })
            {
                var grid = next.FindControl<FolderPaneView>(pane)!.FindControl<DataGrid>("Details")!;
                if (pane == "LeftPane") Assert.Equal(widths, Widths(grid));
                Assert.Equal(1, grid.Columns.Single(column => column.SortMemberPath == "Name").DisplayIndex);
                Assert.Equal(0, grid.Columns.Single(column => column.SortMemberPath == "Type").DisplayIndex);
            }
        }
        finally { next.Close(); }
    }

    [AvaloniaFact]
    public void AnUnreachablePositionIsIgnored()
    {
        var locations = new ExplorerLocations { InitialLeftPath = "/", Window = new WindowLayout { X = 50_000, Y = 50_000, Width = 1000, Height = 600 } };
        var window = Launch(locations);
        try
        {
            Assert.NotEqual(50_000, window.Position.X);
            Assert.Equal(new Size(1000, 600), window.ClientSize);
        }
        finally { window.Close(); }
    }
}
