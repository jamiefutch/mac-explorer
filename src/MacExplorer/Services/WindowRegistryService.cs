using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using MacExplorer.ViewModels;

namespace MacExplorer.Services;

public enum WindowTileRegion
{
    LeftHalf,
    RightHalf,
    TopHalf,
    BottomHalf,
    TopLeftQuarter,
    TopRightQuarter,
    BottomLeftQuarter,
    BottomRightQuarter
}

public sealed class WindowRegistryService
{
    private readonly List<MainWindow> _windows = new();
    private readonly Dictionary<MainWindow, EventHandler<AvaloniaPropertyChangedEventArgs>> _propertyHandlers = new();
    private readonly Dictionary<MainWindow, EventHandler> _activatedHandlers = new();
    private readonly Dictionary<MainWindow, EventHandler> _closedHandlers = new();
    private readonly Dictionary<MainWindow, (MainWindowViewModel ViewModel, PropertyChangedEventHandler Handler)> _viewModelHandlers = new();
    private readonly Dictionary<Window, (PixelPoint Position, Size ClientSize)> _previousBounds = new();
    private readonly Dictionary<Window, NativeRect> _previousNativeFrames = new();
    private readonly Dictionary<Window, long> _lastFillToggleTick = new();
    private const long FillToggleCooldownMs = 150;

    public IReadOnlyList<MainWindow> Windows => _windows.ToList();
    public MainWindow? ActiveWindow { get; private set; }
    public event EventHandler? Changed;

    public void Register(MainWindow window)
    {
        if (window is null || _windows.Contains(window)) return;
        _windows.Add(window);
        if (ActiveWindow is null || window.IsActive) ActiveWindow = window;

        EventHandler activated = (_, _) =>
        {
            if (ReferenceEquals(ActiveWindow, window)) return;
            ActiveWindow = window;
            Changed?.Invoke(this, EventArgs.Empty);
        };
        EventHandler<AvaloniaPropertyChangedEventArgs> propertyChanged = (_, args) =>
        {
            if (args.Property == Window.TitleProperty)
                Changed?.Invoke(this, EventArgs.Empty);
            else if (args.Property == StyledElement.DataContextProperty)
                AttachViewModel(window);
        };
        EventHandler closed = (_, _) => Unregister(window);

        _activatedHandlers[window] = activated;
        _propertyHandlers[window] = propertyChanged;
        _closedHandlers[window] = closed;

        window.Activated += activated;
        window.PropertyChanged += propertyChanged;
        window.Closed += closed;
        AttachViewModel(window);

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Unregister(MainWindow window)
    {
        if (!_windows.Remove(window)) return;

        if (_activatedHandlers.Remove(window, out var activated))
            window.Activated -= activated;
        if (_propertyHandlers.Remove(window, out var propertyChanged))
            window.PropertyChanged -= propertyChanged;
        if (_closedHandlers.Remove(window, out var closed))
            window.Closed -= closed;
        DetachViewModel(window);

        _previousBounds.Remove(window);
        _previousNativeFrames.Remove(window);
        _lastFillToggleTick.Remove(window);

        if (ReferenceEquals(ActiveWindow, window))
            ActiveWindow = _windows.LastOrDefault();

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Activate(MainWindow window)
    {
        if (!_windows.Contains(window)) return;
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        ActiveWindow = window;
        window.Activate();
        window.Focus();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void BringAllToFront()
    {
        var previousActive = ActiveWindow;
        foreach (var window in _windows.ToList())
        {
            if (window.WindowState == WindowState.Minimized || ReferenceEquals(window, previousActive))
                continue;
            window.Activate();
        }
        if (previousActive is not null && _windows.Contains(previousActive))
        {
            if (previousActive.WindowState == WindowState.Minimized)
                previousActive.WindowState = WindowState.Normal;
            previousActive.Activate();
            previousActive.Focus();
        }
    }

    public void CycleWindows(MainWindow current)
    {
        if (_windows.Count < 2) return;
        var index = _windows.IndexOf(current);
        var next = _windows[(index + 1 + _windows.Count) % _windows.Count];
        Activate(next);
    }

    public static void Minimize(Window window)
    {
        if (window.WindowState is WindowState.Minimized or WindowState.FullScreen) return;
        window.WindowState = WindowState.Minimized;
    }

    public static void ToggleZoom(Window window)
    {
        window.WindowState = window.WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    public static void ToggleFullScreen(Window window)
    {
        window.WindowState = window.WindowState == WindowState.FullScreen
            ? WindowState.Normal
            : WindowState.FullScreen;
    }

    public bool CanMergeAllWindows(MainWindow target) =>
        _windows.Count > 1 && _windows.Contains(target);

    public IReadOnlyList<MainWindow> GetOtherWindows(MainWindow target) =>
        _windows.Where(w => !ReferenceEquals(w, target)).ToList();

    public bool CanReturnToPreviousSize(Window window) =>
        (_previousBounds.ContainsKey(window) || _previousNativeFrames.ContainsKey(window))
        && window.WindowState is not (WindowState.FullScreen or WindowState.Minimized);

    public bool IsFilled(Window window)
    {
        if (window.WindowState is WindowState.FullScreen or WindowState.Minimized) return false;
        if (MacWindowFrameHelper.TryGetVisibleFrame(window, out var visibleFrame)
            && MacWindowFrameHelper.TryGetFrame(window, out var currentFrame))
            return AreFramesApproximatelyEqual(currentFrame, MacWindowFrameHelper.ComputeFillRect(visibleFrame));

        var screen = window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary;
        if (screen is null) return false;
        var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
        var (fillPos, fillSize) = ComputeFillBounds(screen.WorkingArea, scaling);
        return AreBoundsApproximatelyEqual(window.Position, window.ClientSize, fillPos, fillSize);
    }

    public void Fill(Window window)
    {
        if (window.WindowState is WindowState.FullScreen or WindowState.Minimized) return;

        var now = Environment.TickCount64;
        if (_lastFillToggleTick.TryGetValue(window, out var lastTick) && now - lastTick < FillToggleCooldownMs)
            return;

        if (IsFilled(window) && CanReturnToPreviousSize(window))
        {
            _lastFillToggleTick[window] = now;
            ReturnToPreviousSize(window);
            return;
        }

        if (window.WindowState == WindowState.Maximized)
            window.WindowState = WindowState.Normal;

        if (MacWindowFrameHelper.TryGetVisibleFrame(window, out var visibleFrame))
        {
            SavePreviousNativeFrame(window);
            MacWindowFrameHelper.TrySetFrame(window, MacWindowFrameHelper.ComputeFillRect(visibleFrame));
            _lastFillToggleTick[window] = now;
            Changed?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (!TryPrepareResizable(window, out var workingArea, out var scaling)) return;
        SavePreviousBounds(window);
        var (position, size) = ComputeFillBounds(workingArea, scaling);
        ApplyBounds(window, position, size);
        _lastFillToggleTick[window] = now;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal static bool AreFramesApproximatelyEqual(NativeRect a, NativeRect b, double tolerance = 2.0) =>
        Math.Abs(a.Origin.X - b.Origin.X) <= tolerance
        && Math.Abs(a.Origin.Y - b.Origin.Y) <= tolerance
        && Math.Abs(a.Size.Width - b.Size.Width) <= tolerance
        && Math.Abs(a.Size.Height - b.Size.Height) <= tolerance;

    internal static bool AreBoundsApproximatelyEqual(
        PixelPoint posA, Size sizeA, PixelPoint posB, Size sizeB, double tolerance = 2.0) =>
        Math.Abs(posA.X - posB.X) <= tolerance
        && Math.Abs(posA.Y - posB.Y) <= tolerance
        && Math.Abs(sizeA.Width - sizeB.Width) <= tolerance
        && Math.Abs(sizeA.Height - sizeB.Height) <= tolerance;

    public void Center(Window window)
    {
        if (window.WindowState is WindowState.FullScreen or WindowState.Minimized) return;
        if (window.WindowState == WindowState.Maximized)
            window.WindowState = WindowState.Normal;

        if (MacWindowFrameHelper.TryGetVisibleFrame(window, out var visibleFrame)
            && MacWindowFrameHelper.TryGetFrame(window, out var currentFrame))
        {
            SavePreviousNativeFrame(window);
            MacWindowFrameHelper.TrySetFrame(window, MacWindowFrameHelper.ComputeCenterRect(visibleFrame, currentFrame.Size));
            Changed?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (!TryPrepareResizable(window, out var workingArea, out var scaling)) return;
        SavePreviousBounds(window);
        var position = ComputeCenterBounds(workingArea, window.ClientSize, scaling);
        window.Position = position;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void MoveAndResize(Window window, WindowTileRegion region)
    {
        if (window.WindowState is WindowState.FullScreen or WindowState.Minimized) return;
        if (window.WindowState == WindowState.Maximized)
            window.WindowState = WindowState.Normal;

        if (MacWindowFrameHelper.TryGetVisibleFrame(window, out var visibleFrame))
        {
            SavePreviousNativeFrame(window);
            MacWindowFrameHelper.TrySetFrame(window, MacWindowFrameHelper.ComputeTileRect(visibleFrame, region));
            Changed?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (!TryPrepareResizable(window, out var workingArea, out var scaling)) return;
        SavePreviousBounds(window);
        var (position, size) = ComputeTileBounds(workingArea, region, scaling);
        ApplyBounds(window, position, size);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ArrangeTwoWindows(MainWindow primary, WindowTileRegion primaryRegion)
    {
        var secondary = _windows.FirstOrDefault(w =>
            !ReferenceEquals(w, primary) && w.WindowState is not (WindowState.Minimized or WindowState.FullScreen));
        if (secondary is null) return;

        var secondaryRegion = primaryRegion switch
        {
            WindowTileRegion.LeftHalf => WindowTileRegion.RightHalf,
            WindowTileRegion.RightHalf => WindowTileRegion.LeftHalf,
            WindowTileRegion.TopHalf => WindowTileRegion.BottomHalf,
            WindowTileRegion.BottomHalf => WindowTileRegion.TopHalf,
            _ => WindowTileRegion.RightHalf
        };

        if (primary.WindowState is WindowState.FullScreen or WindowState.Minimized) return;
        if (primary.WindowState == WindowState.Maximized)
            primary.WindowState = WindowState.Normal;
        if (secondary.WindowState == WindowState.Maximized)
            secondary.WindowState = WindowState.Normal;

        if (MacWindowFrameHelper.TryGetVisibleFrame(primary, out var visibleFrame))
        {
            SavePreviousNativeFrame(primary);
            SavePreviousNativeFrame(secondary);
            MacWindowFrameHelper.TrySetFrame(primary, MacWindowFrameHelper.ComputeTileRect(visibleFrame, primaryRegion));
            MacWindowFrameHelper.TrySetFrame(secondary, MacWindowFrameHelper.ComputeTileRect(visibleFrame, secondaryRegion));
            Activate(primary);
            Changed?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (!TryPrepareResizable(primary, out var workingArea, out var scaling)) return;
        SavePreviousBounds(primary);
        SavePreviousBounds(secondary);

        var (primaryPos, primarySize) = ComputeTileBounds(workingArea, primaryRegion, scaling);
        var (secondaryPos, secondarySize) = ComputeTileBounds(workingArea, secondaryRegion, scaling);
        ApplyBounds(primary, primaryPos, primarySize);
        ApplyBounds(secondary, secondaryPos, secondarySize);
        Activate(primary);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ReturnToPreviousSize(Window window)
    {
        if (window.WindowState is WindowState.FullScreen or WindowState.Minimized) return;

        if (_previousNativeFrames.Remove(window, out var frame))
        {
            _previousBounds.Remove(window);
            MacWindowFrameHelper.TrySetFrame(window, frame);
            Changed?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (window.WindowState == WindowState.Maximized)
            window.WindowState = WindowState.Normal;

        if (!_previousBounds.Remove(window, out var bounds)) return;
        ApplyBounds(window, bounds.Position, bounds.ClientSize);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public static (PixelPoint Position, Size ClientSize) ComputeFillBounds(PixelRect workingArea, double scaling)
    {
        var scale = scaling > 0 ? scaling : 1.0;
        var width = Math.Max(1.0, workingArea.Width / scale);
        var height = Math.Max(1.0, workingArea.Height / scale);
        return (workingArea.Position, new Size(width, height));
    }

    public static PixelPoint ComputeCenterBounds(PixelRect workingArea, Size currentSize, double scaling)
    {
        var scale = scaling > 0 ? scaling : 1.0;
        var pixelWidth = (int)Math.Round(currentSize.Width * scale);
        var pixelHeight = (int)Math.Round(currentSize.Height * scale);
        var x = workingArea.X + (workingArea.Width - pixelWidth) / 2;
        var y = workingArea.Y + (workingArea.Height - pixelHeight) / 2;
        return new PixelPoint(x, y);
    }

    public static (PixelPoint Position, Size ClientSize) ComputeTileBounds(
        PixelRect workingArea, WindowTileRegion region, double scaling)
    {
        var scale = scaling > 0 ? scaling : 1.0;
        var halfWidth = workingArea.Width / 2;
        var rightWidth = workingArea.Width - halfWidth;
        var halfHeight = workingArea.Height / 2;
        var bottomHeight = workingArea.Height - halfHeight;

        var rect = region switch
        {
            WindowTileRegion.LeftHalf => new PixelRect(workingArea.X, workingArea.Y, halfWidth, workingArea.Height),
            WindowTileRegion.RightHalf => new PixelRect(workingArea.X + halfWidth, workingArea.Y, rightWidth, workingArea.Height),
            WindowTileRegion.TopHalf => new PixelRect(workingArea.X, workingArea.Y, workingArea.Width, halfHeight),
            WindowTileRegion.BottomHalf => new PixelRect(workingArea.X, workingArea.Y + halfHeight, workingArea.Width, bottomHeight),
            WindowTileRegion.TopLeftQuarter => new PixelRect(workingArea.X, workingArea.Y, halfWidth, halfHeight),
            WindowTileRegion.TopRightQuarter => new PixelRect(workingArea.X + halfWidth, workingArea.Y, rightWidth, halfHeight),
            WindowTileRegion.BottomLeftQuarter => new PixelRect(workingArea.X, workingArea.Y + halfHeight, halfWidth, bottomHeight),
            WindowTileRegion.BottomRightQuarter => new PixelRect(workingArea.X + halfWidth, workingArea.Y + halfHeight, rightWidth, bottomHeight),
            _ => workingArea
        };

        return (rect.Position, new Size(Math.Max(1.0, rect.Width / scale), Math.Max(1.0, rect.Height / scale)));
    }

    internal void SavePreviousBounds(Window window)
    {
        _previousBounds[window] = (window.Position, window.ClientSize);
    }

    private void SavePreviousNativeFrame(Window window)
    {
        if (MacWindowFrameHelper.TryGetFrame(window, out var frame))
            _previousNativeFrames[window] = frame;
        else
            SavePreviousBounds(window);
    }

    private void AttachViewModel(MainWindow window)
    {
        DetachViewModel(window);
        if (window.DataContext is not MainWindowViewModel vm) return;
        PropertyChangedEventHandler handler = (_, args) =>
        {
            if (args.PropertyName is nameof(MainWindowViewModel.HasBusyTab) or nameof(MainWindowViewModel.HasRunningOperation))
                Changed?.Invoke(this, EventArgs.Empty);
        };
        vm.PropertyChanged += handler;
        _viewModelHandlers[window] = (vm, handler);
    }

    private void DetachViewModel(MainWindow window)
    {
        if (!_viewModelHandlers.Remove(window, out var entry)) return;
        entry.ViewModel.PropertyChanged -= entry.Handler;
    }

    private static bool TryPrepareResizable(Window window, out PixelRect workingArea, out double scaling)
    {
        workingArea = default;
        scaling = 1.0;
        if (window.WindowState is WindowState.FullScreen or WindowState.Minimized) return false;
        var screen = window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary;
        if (screen is null) return false;
        if (window.WindowState == WindowState.Maximized)
            window.WindowState = WindowState.Normal;
        workingArea = screen.WorkingArea;
        scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
        return workingArea.Width > 0 && workingArea.Height > 0;
    }

    private static void ApplyBounds(Window window, PixelPoint position, Size clientSize)
    {
        window.Position = position;
        window.Width = clientSize.Width;
        window.Height = clientSize.Height;
    }
}
