using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;

namespace MacExplorer.Services;

public sealed class WindowRegistryService
{
    private readonly List<MainWindow> _windows = new();
    private readonly Dictionary<MainWindow, EventHandler<AvaloniaPropertyChangedEventArgs>> _propertyHandlers = new();
    private readonly Dictionary<MainWindow, EventHandler> _activatedHandlers = new();
    private readonly Dictionary<MainWindow, EventHandler> _closedHandlers = new();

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
        };
        EventHandler closed = (_, _) => Unregister(window);

        _activatedHandlers[window] = activated;
        _propertyHandlers[window] = propertyChanged;
        _closedHandlers[window] = closed;

        window.Activated += activated;
        window.PropertyChanged += propertyChanged;
        window.Closed += closed;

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
}
