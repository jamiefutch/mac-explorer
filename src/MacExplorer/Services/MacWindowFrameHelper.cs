using System;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Serilog;

namespace MacExplorer.Services;

[StructLayout(LayoutKind.Sequential)]
public readonly record struct NativePoint(double X, double Y);

[StructLayout(LayoutKind.Sequential)]
public readonly record struct NativeSize(double Width, double Height);

[StructLayout(LayoutKind.Sequential)]
public readonly record struct NativeRect(NativePoint Origin, NativeSize Size);

public static class MacWindowFrameHelper
{
    private const string ObjCLibrary = "/usr/lib/libobjc.A.dylib";
    private const string AppKitLibrary = "/System/Library/Frameworks/AppKit.framework/AppKit";

    public static bool TryGetVisibleFrame(Window window, out NativeRect visibleFrame)
    {
        visibleFrame = default;
        if (!TryGetNSWindow(window, out var nsWindow)) return false;

        try
        {
            var screen = Send(nsWindow, ObjCSelector("screen"));
            if (screen == IntPtr.Zero)
            {
                var nsScreenClass = ObjCGetClass("NSScreen");
                if (nsScreenClass != IntPtr.Zero)
                    screen = Send(nsScreenClass, ObjCSelector("mainScreen"));
            }
            if (screen == IntPtr.Zero) return false;

            visibleFrame = GetRect(screen, ObjCSelector("visibleFrame"));
            return visibleFrame.Size.Width > 0 && visibleFrame.Size.Height > 0;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to read macOS NSScreen.visibleFrame.");
            return false;
        }
    }

    public static bool TryGetFrame(Window window, out NativeRect frame)
    {
        frame = default;
        if (!TryGetNSWindow(window, out var nsWindow)) return false;

        try
        {
            frame = GetRect(nsWindow, ObjCSelector("frame"));
            return frame.Size.Width > 0 && frame.Size.Height > 0;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to read macOS NSWindow.frame.");
            return false;
        }
    }

    public static bool TrySetFrame(Window window, NativeRect frame)
    {
        if (!TryGetNSWindow(window, out var nsWindow)) return false;
        if (frame.Size.Width <= 0 || frame.Size.Height <= 0) return false;

        try
        {
            SendSetFrame(nsWindow, ObjCSelector("setFrame:display:animate:"), frame, true, false);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to apply macOS NSWindow frame.");
            return false;
        }
    }

    internal static NativeRect ComputeFillRect(NativeRect visibleFrame) => visibleFrame;

    internal static NativeRect ComputeCenterRect(NativeRect visibleFrame, NativeSize currentSize)
    {
        var width = Math.Min(currentSize.Width, visibleFrame.Size.Width);
        var height = Math.Min(currentSize.Height, visibleFrame.Size.Height);
        var x = visibleFrame.Origin.X + Math.Round((visibleFrame.Size.Width - width) / 2.0);
        var y = visibleFrame.Origin.Y + Math.Round((visibleFrame.Size.Height - height) / 2.0);
        return new NativeRect(new NativePoint(x, y), new NativeSize(width, height));
    }

    internal static NativeRect ComputeTileRect(NativeRect visibleFrame, WindowTileRegion region)
    {
        var x = visibleFrame.Origin.X;
        var y = visibleFrame.Origin.Y;
        var w = visibleFrame.Size.Width;
        var h = visibleFrame.Size.Height;
        var halfW = Math.Floor(w / 2.0);
        var rightW = w - halfW;
        var halfH = Math.Floor(h / 2.0);
        var topH = h - halfH;

        return region switch
        {
            WindowTileRegion.LeftHalf => new NativeRect(new NativePoint(x, y), new NativeSize(halfW, h)),
            WindowTileRegion.RightHalf => new NativeRect(new NativePoint(x + halfW, y), new NativeSize(rightW, h)),
            WindowTileRegion.BottomHalf => new NativeRect(new NativePoint(x, y), new NativeSize(w, halfH)),
            WindowTileRegion.TopHalf => new NativeRect(new NativePoint(x, y + halfH), new NativeSize(w, topH)),
            WindowTileRegion.BottomLeftQuarter => new NativeRect(new NativePoint(x, y), new NativeSize(halfW, halfH)),
            WindowTileRegion.BottomRightQuarter => new NativeRect(new NativePoint(x + halfW, y), new NativeSize(rightW, halfH)),
            WindowTileRegion.TopLeftQuarter => new NativeRect(new NativePoint(x, y + halfH), new NativeSize(halfW, topH)),
            WindowTileRegion.TopRightQuarter => new NativeRect(new NativePoint(x + halfW, y + halfH), new NativeSize(rightW, topH)),
            _ => visibleFrame
        };
    }

    private static bool TryGetNSWindow(Window window, out IntPtr nsWindow)
    {
        nsWindow = IntPtr.Zero;
        if (!OperatingSystem.IsMacOS()) return false;

        var handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero) return false;

        try
        {
            NativeLibrary.Load(AppKitLibrary);
            var nsWindowClass = ObjCGetClass("NSWindow");
            if (nsWindowClass == IntPtr.Zero) return false;

            if (SendBool(handle, ObjCSelector("isKindOfClass:"), nsWindowClass))
            {
                nsWindow = handle;
                return true;
            }

            var fromView = Send(handle, ObjCSelector("window"));
            if (fromView != IntPtr.Zero)
            {
                nsWindow = fromView;
                return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to resolve macOS NSWindow handle.");
            return false;
        }
    }

    [DllImport(ObjCLibrary, EntryPoint = "objc_getClass")]
    private static extern IntPtr ObjCGetClass(string className);

    [DllImport(ObjCLibrary, EntryPoint = "sel_registerName")]
    private static extern IntPtr ObjCSelector(string selectorName);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SendBool(IntPtr receiver, IntPtr selector, IntPtr arg1);

    private static NativeRect GetRect(IntPtr receiver, IntPtr selector)
    {
        if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
        {
            SendRectStret(out var rect, receiver, selector);
            return rect;
        }
        return SendRect(receiver, selector);
    }

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern NativeRect SendRect(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend_stret")]
    private static extern void SendRectStret(out NativeRect retval, IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern void SendSetFrame(
        IntPtr receiver,
        IntPtr selector,
        NativeRect frame,
        [MarshalAs(UnmanagedType.I1)] bool display,
        [MarshalAs(UnmanagedType.I1)] bool animate);
}
