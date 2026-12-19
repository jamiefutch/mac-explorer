using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MacExplorer.Services;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Services;

public class WindowRegistryServiceTests
{
    [AvaloniaFact]
    public void TracksRegisterActivateTitleAndClose()
    {
        var registry = new WindowRegistryService();
        var changes = 0;
        registry.Changed += (_, _) => changes++;

        var w1 = new MainWindow { Title = "First" };
        var w2 = new MainWindow { Title = "Second" };
        try
        {
            registry.Register(w1);
            registry.Register(w2);
            Assert.Equal(2, registry.Windows.Count);
            Assert.Same(w1, registry.ActiveWindow);

            w1.Title = "Renamed";
            var afterTitle = changes;
            Assert.True(afterTitle >= 3);

            registry.Activate(w2);
            Assert.Same(w2, registry.ActiveWindow);

            WindowRegistryService.Minimize(w1);
            Assert.Equal(WindowState.Minimized, w1.WindowState);

            registry.Activate(w1);
            Assert.Equal(WindowState.Normal, w1.WindowState);
            Assert.Same(w1, registry.ActiveWindow);

            WindowRegistryService.ToggleZoom(w1);
            Assert.Equal(WindowState.Maximized, w1.WindowState);
            WindowRegistryService.ToggleZoom(w1);
            Assert.Equal(WindowState.Normal, w1.WindowState);

            WindowRegistryService.ToggleFullScreen(w1);
            Assert.Equal(WindowState.FullScreen, w1.WindowState);
            WindowRegistryService.ToggleFullScreen(w1);
            Assert.Equal(WindowState.Normal, w1.WindowState);
        }
        finally
        {
            w1.Close();
            w2.Close();
        }

        Assert.Empty(registry.Windows);
        Assert.Null(registry.ActiveWindow);
    }

    [Fact]
    public void ComputeFillBoundsScalesWorkingArea()
    {
        var area = new PixelRect(40, 25, 1920, 1055);
        var (pos1x, size1x) = WindowRegistryService.ComputeFillBounds(area, 1.0);
        Assert.Equal(new PixelPoint(40, 25), pos1x);
        Assert.Equal(new Size(1920, 1055), size1x);

        var (pos2x, size2x) = WindowRegistryService.ComputeFillBounds(area, 2.0);
        Assert.Equal(new PixelPoint(40, 25), pos2x);
        Assert.Equal(new Size(960, 527.5), size2x);
    }

    [Fact]
    public void ComputeCenterBoundsHandlesNonZeroOriginAndScaling()
    {
        var area = new PixelRect(100, 50, 2000, 1000);
        var centered = WindowRegistryService.ComputeCenterBounds(area, new Size(500, 300), 2.0);
        Assert.Equal(new PixelPoint(600, 250), centered);
    }

    [Fact]
    public void ComputeTileBoundsCoversHalvesAndQuarters()
    {
        var area = new PixelRect(10, 20, 1000, 800);

        var (leftPos, leftSize) = WindowRegistryService.ComputeTileBounds(area, WindowTileRegion.LeftHalf, 1.0);
        Assert.Equal(new PixelPoint(10, 20), leftPos);
        Assert.Equal(new Size(500, 800), leftSize);

        var (rightPos, rightSize) = WindowRegistryService.ComputeTileBounds(area, WindowTileRegion.RightHalf, 1.0);
        Assert.Equal(new PixelPoint(510, 20), rightPos);
        Assert.Equal(new Size(500, 800), rightSize);

        var (topPos, topSize) = WindowRegistryService.ComputeTileBounds(area, WindowTileRegion.TopHalf, 1.0);
        Assert.Equal(new PixelPoint(10, 20), topPos);
        Assert.Equal(new Size(1000, 400), topSize);

        var (bottomPos, bottomSize) = WindowRegistryService.ComputeTileBounds(area, WindowTileRegion.BottomHalf, 1.0);
        Assert.Equal(new PixelPoint(10, 420), bottomPos);
        Assert.Equal(new Size(1000, 400), bottomSize);

        var (tlPos, tlSize) = WindowRegistryService.ComputeTileBounds(area, WindowTileRegion.TopLeftQuarter, 2.0);
        Assert.Equal(new PixelPoint(10, 20), tlPos);
        Assert.Equal(new Size(250, 200), tlSize);

        var (trPos, trSize) = WindowRegistryService.ComputeTileBounds(area, WindowTileRegion.TopRightQuarter, 2.0);
        Assert.Equal(new PixelPoint(510, 20), trPos);
        Assert.Equal(new Size(250, 200), trSize);

        var (blPos, blSize) = WindowRegistryService.ComputeTileBounds(area, WindowTileRegion.BottomLeftQuarter, 2.0);
        Assert.Equal(new PixelPoint(10, 420), blPos);
        Assert.Equal(new Size(250, 200), blSize);

        var (brPos, brSize) = WindowRegistryService.ComputeTileBounds(area, WindowTileRegion.BottomRightQuarter, 2.0);
        Assert.Equal(new PixelPoint(510, 420), brPos);
        Assert.Equal(new Size(250, 200), brSize);
    }

    [AvaloniaFact]
    public void MergeHelpersTrackOtherWindowsAndPreviousBoundsLifecycle()
    {
        var registry = new WindowRegistryService();
        var w1 = new MainWindow { Title = "One" };
        var w2 = new MainWindow { Title = "Two" };
        try
        {
            registry.Register(w1);
            Assert.False(registry.CanMergeAllWindows(w1));
            Assert.Empty(registry.GetOtherWindows(w1));
            Assert.False(registry.CanReturnToPreviousSize(w1));

            registry.Register(w2);
            Assert.True(registry.CanMergeAllWindows(w1));
            var others = registry.GetOtherWindows(w1);
            Assert.Single(others);
            Assert.Same(w2, others[0]);

            registry.SavePreviousBounds(w1);
            Assert.True(registry.CanReturnToPreviousSize(w1));

            registry.Unregister(w1);
            Assert.False(registry.CanReturnToPreviousSize(w1));
        }
        finally
        {
            w1.Close();
            w2.Close();
        }
    }

    [Fact]
    public void BoundsHelpersFallbackWhenScalingIsNonPositive()
    {
        var area = new PixelRect(0, 0, 1000, 600);
        Assert.Equal(new Size(1000, 600), WindowRegistryService.ComputeFillBounds(area, 0).ClientSize);
        Assert.Equal(new Size(1000, 600), WindowRegistryService.ComputeFillBounds(area, -2.0).ClientSize);
        Assert.Equal(new PixelPoint(300, 150), WindowRegistryService.ComputeCenterBounds(area, new Size(400, 300), 0));
        Assert.Equal(new Size(500, 600), WindowRegistryService.ComputeTileBounds(area, WindowTileRegion.LeftHalf, -1.0).ClientSize);
    }

    [AvaloniaFact]
    public async Task RegistryRaisesChangedWhenRegisteredWindowHasBusyTabChanges()
    {
        var registry = new WindowRegistryService();
        var fixture = new ExplorerFixture();
        var left = fixture.Browser();
        var right = fixture.Browser();
        var vm = new MacExplorer.ViewModels.MainWindowViewModel(
            left, new MacExplorer.ViewModels.SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right);
        var window = new MainWindow(vm);
        var changedCount = 0;
        var slowPath = fixture.Folder("slow");
        var completion = new TaskCompletionSource<IEnumerable<object>>();
        fixture.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(slowPath, It.IsAny<CancellationToken>()))
            .Returns(completion.Task);
        try
        {
            registry.Register(window);
            registry.Changed += (_, _) => changedCount++;

            var nav = left.NavigateToAsync(slowPath);
            Assert.True(vm.HasBusyTab);
            Assert.True(changedCount > 0);

            completion.SetResult(Array.Empty<object>());
            await nav;
            Assert.False(vm.HasBusyTab);
        }
        finally
        {
            completion.TrySetResult(Array.Empty<object>());
            window.Close();
        }
    }

    [Fact]
    public void MacWindowFrameHelperComputesBottomLeftRectsAccurately()
    {
        var visible = new NativeRect(new NativePoint(64, 30), new NativeSize(1400, 900));

        Assert.Equal(visible, MacWindowFrameHelper.ComputeFillRect(visible));

        var centered = MacWindowFrameHelper.ComputeCenterRect(visible, new NativeSize(1000, 600));
        Assert.Equal(new NativeRect(new NativePoint(264, 180), new NativeSize(1000, 600)), centered);

        var left = MacWindowFrameHelper.ComputeTileRect(visible, WindowTileRegion.LeftHalf);
        var right = MacWindowFrameHelper.ComputeTileRect(visible, WindowTileRegion.RightHalf);
        Assert.Equal(new NativeRect(new NativePoint(64, 30), new NativeSize(700, 900)), left);
        Assert.Equal(new NativeRect(new NativePoint(764, 30), new NativeSize(700, 900)), right);

        var bottom = MacWindowFrameHelper.ComputeTileRect(visible, WindowTileRegion.BottomHalf);
        var top = MacWindowFrameHelper.ComputeTileRect(visible, WindowTileRegion.TopHalf);
        Assert.Equal(new NativeRect(new NativePoint(64, 30), new NativeSize(1400, 450)), bottom);
        Assert.Equal(new NativeRect(new NativePoint(64, 480), new NativeSize(1400, 450)), top);

        var bottomLeft = MacWindowFrameHelper.ComputeTileRect(visible, WindowTileRegion.BottomLeftQuarter);
        var bottomRight = MacWindowFrameHelper.ComputeTileRect(visible, WindowTileRegion.BottomRightQuarter);
        var topLeft = MacWindowFrameHelper.ComputeTileRect(visible, WindowTileRegion.TopLeftQuarter);
        var topRight = MacWindowFrameHelper.ComputeTileRect(visible, WindowTileRegion.TopRightQuarter);
        Assert.Equal(new NativeRect(new NativePoint(64, 30), new NativeSize(700, 450)), bottomLeft);
        Assert.Equal(new NativeRect(new NativePoint(764, 30), new NativeSize(700, 450)), bottomRight);
        Assert.Equal(new NativeRect(new NativePoint(64, 480), new NativeSize(700, 450)), topLeft);
        Assert.Equal(new NativeRect(new NativePoint(764, 480), new NativeSize(700, 450)), topRight);
    }

    [Fact]
    public void FrameAndBoundsEqualityRespectTolerance()
    {
        var baseFrame = new NativeRect(new NativePoint(10, 20), new NativeSize(800, 600));
        var closeFrame = new NativeRect(new NativePoint(11.5, 18.5), new NativeSize(801, 599));
        var farFrame = new NativeRect(new NativePoint(15, 20), new NativeSize(800, 600));
        Assert.True(WindowRegistryService.AreFramesApproximatelyEqual(baseFrame, closeFrame));
        Assert.False(WindowRegistryService.AreFramesApproximatelyEqual(baseFrame, farFrame));

        Assert.True(WindowRegistryService.AreBoundsApproximatelyEqual(
            new PixelPoint(10, 20), new Size(800, 600),
            new PixelPoint(12, 19), new Size(801, 598)));
        Assert.False(WindowRegistryService.AreBoundsApproximatelyEqual(
            new PixelPoint(10, 20), new Size(800, 600),
            new PixelPoint(10, 25), new Size(800, 600)));
    }

    [AvaloniaFact]
    public void IsFilledReturnsFalseForFullScreenAndMinimizedWindows()
    {
        var registry = new WindowRegistryService();
        var window = new MainWindow { Title = "FillState" };
        try
        {
            window.WindowState = WindowState.Minimized;
            Assert.False(registry.IsFilled(window));

            window.WindowState = WindowState.FullScreen;
            Assert.False(registry.IsFilled(window));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task FillTogglesOffAndRestoresPreviousBoundsEvenWhenMaximized()
    {
        var registry = new WindowRegistryService();
        var window = new MainWindow
        {
            Title = "FillToggle",
            Position = new PixelPoint(40, 50),
            Width = 980,
            Height = 620
        };
        try
        {
            window.Show();
            var screen = window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary;
            Assert.NotNull(screen);
            var scaling = screen!.Scaling > 0 ? screen.Scaling : 1.0;
            var (fillPos, fillSize) = WindowRegistryService.ComputeFillBounds(screen.WorkingArea, scaling);
            var initialPosition = window.Position;
            var initialSize = window.ClientSize;

            registry.Fill(window);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(registry.IsFilled(window), $"pos={window.Position} size={window.ClientSize} expected=({fillPos}, {fillSize})");
            Assert.True(registry.CanReturnToPreviousSize(window));
            Assert.True(WindowRegistryService.AreBoundsApproximatelyEqual(
                window.Position, window.ClientSize, fillPos, fillSize));

            window.WindowState = WindowState.Maximized;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            await Task.Delay(200);

            registry.Fill(window);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal(WindowState.Normal, window.WindowState);
            Assert.False(registry.IsFilled(window));
            Assert.False(registry.CanReturnToPreviousSize(window));
            Assert.True(WindowRegistryService.AreBoundsApproximatelyEqual(
                window.Position, window.ClientSize, initialPosition, initialSize),
                $"Expected ({initialPosition}, {initialSize}) but got ({window.Position}, {window.ClientSize})");
        }
        finally
        {
            window.Close();
        }
    }
}
