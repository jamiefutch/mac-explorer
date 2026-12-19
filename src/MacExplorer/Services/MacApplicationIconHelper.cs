using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia.Platform;
using Serilog;

namespace MacExplorer.Services;

/// <summary>
/// Helper to set the application icon on macOS so that the native icon appears
/// in the macOS Dock and Application Switcher (Cmd + Tab task list) rather than
/// the default terminal icon.
/// </summary>
public static class MacApplicationIconHelper
{
    private const string ObjCLibrary = "/usr/lib/libobjc.A.dylib";
    private const string AppKitLibrary = "/System/Library/Frameworks/AppKit.framework/AppKit";

    private static bool _iconSet;

    public static bool TrySetApplicationIcon()
    {
        if (_iconSet) return true;
        if (!OperatingSystem.IsMacOS()) return false;
        if (!ShouldOverrideDockIcon(AppContext.BaseDirectory))
        {
            Log.Information("Running inside a packaged app bundle with native icon resources; skipping Dock icon override.");
            _iconSet = true;
            return true;
        }

        try
        {
            try
            {
                NativeLibrary.Load(AppKitLibrary);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to load AppKit framework for macOS application icon.");
                return false;
            }

            var iconBytes = LoadIconBytes();
            if (iconBytes == null || iconBytes.Length == 0)
            {
                Log.Warning("No icon data found to set macOS application icon.");
                return false;
            }

            var pool = Send(Send(ObjCGetClass("NSAutoreleasePool"), ObjCSelector("alloc")), ObjCSelector("init"));
            try
            {
                var nsDataClass = ObjCGetClass("NSData");
                var nsImageClass = ObjCGetClass("NSImage");
                var nsAppClass = ObjCGetClass("NSApplication");

                if (nsDataClass == IntPtr.Zero || nsImageClass == IntPtr.Zero || nsAppClass == IntPtr.Zero)
                {
                    Log.Warning("Required Objective-C classes for macOS application icon not found.");
                    return false;
                }

                var dataWithBytesLengthSel = ObjCSelector("dataWithBytes:length:");
                var allocSel = ObjCSelector("alloc");
                var initWithDataSel = ObjCSelector("initWithData:");
                var sharedAppSel = ObjCSelector("sharedApplication");
                var setIconSel = ObjCSelector("setApplicationIconImage:");
                var releaseSel = ObjCSelector("release");
                var dockTileSel = ObjCSelector("dockTile");
                var displaySel = ObjCSelector("display");

                var handle = GCHandle.Alloc(iconBytes, GCHandleType.Pinned);
                IntPtr nsData;
                try
                {
                    nsData = SendDataWithBytes(nsDataClass, dataWithBytesLengthSel, handle.AddrOfPinnedObject(), (nuint)iconBytes.Length);
                }
                finally
                {
                    handle.Free();
                }

                if (nsData == IntPtr.Zero)
                {
                    Log.Warning("Failed to create NSData for macOS application icon.");
                    return false;
                }

                var uninitializedImage = Send(nsImageClass, allocSel);
                if (uninitializedImage == IntPtr.Zero)
                {
                    Log.Warning("Failed to allocate NSImage for macOS application icon.");
                    return false;
                }

                var image = Send(uninitializedImage, initWithDataSel, nsData);
                if (image == IntPtr.Zero)
                {
                    Log.Warning("Failed to initialize NSImage with icon data for macOS application icon.");
                    return false;
                }

                try
                {
                    var app = Send(nsAppClass, sharedAppSel);
                    if (app == IntPtr.Zero)
                    {
                        Log.Warning("NSApplication.sharedApplication returned nil.");
                        return false;
                    }

                    SendVoid(app, setIconSel, image);

                    var dockTile = Send(app, dockTileSel);
                    if (dockTile != IntPtr.Zero)
                    {
                        Send(dockTile, displaySel);
                    }

                    _iconSet = true;
                    Log.Information("Successfully set macOS application icon ({ByteCount} bytes).", iconBytes.Length);
                    return true;
                }
                finally
                {
                    Send(image, releaseSel);
                }
            }
            finally
            {
                if (pool != IntPtr.Zero)
                {
                    Send(pool, ObjCSelector("drain"));
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to set macOS application icon.");
            return false;
        }
    }

    /// <summary>
    /// Returns false when running inside a packaged macOS .app bundle that already supplies
    /// native icon resources (Assets.car or MacExplorer.icns) in Contents/Resources, so macOS
    /// can render adaptive / Liquid Glass icons without being overridden by a flat NSImage.
    /// </summary>
    internal static bool ShouldOverrideDockIcon(string baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory)) return true;

        var trimmed = Path.TrimEndingDirectorySeparator(baseDirectory);
        const string macOsSuffix = ".app/Contents/MacOS";
        var normalized = trimmed.Replace('\\', '/');
        if (!normalized.EndsWith(macOsSuffix, StringComparison.OrdinalIgnoreCase))
            return true;

        var resourcesDir = Path.GetFullPath(Path.Combine(trimmed, "..", "Resources"));
        return !File.Exists(Path.Combine(resourcesDir, "Assets.car"))
            && !File.Exists(Path.Combine(resourcesDir, "MacExplorer.icns"));
    }

    private static byte[]? LoadIconBytes()
    {
        // 1. Preferred: High-resolution multi-size MacExplorer.icns from embedded Avalonia resources
        var icnsUri = new Uri("avares://MacExplorer/Assets/MacExplorer.icns");
        var icnsBytes = ReadResourceBytes(icnsUri);
        if (icnsBytes is { Length: > 0 }) return icnsBytes;

        // 2. Fallback: ExplorerIcon.png from embedded Avalonia resources
        var pngUri = new Uri("avares://MacExplorer/Assets/ExplorerIcon.png");
        var pngBytes = ReadResourceBytes(pngUri);
        if (pngBytes is { Length: > 0 }) return pngBytes;

        // 3. Fallback: Disk locations (loose files, app bundle Resources, repo assets)
        string[] candidatePaths =
        [
            Path.Combine(AppContext.BaseDirectory, "..", "Resources", "MacExplorer.icns"),
            Path.Combine(AppContext.BaseDirectory, "Assets", "MacExplorer.icns"),
            Path.Combine(AppContext.BaseDirectory, "Assets", "ExplorerIcon.png"),
            Path.Combine(Environment.CurrentDirectory, "src", "MacExplorer", "Assets", "MacExplorer.icns"),
            Path.Combine(Environment.CurrentDirectory, "src", "MacExplorer", "Assets", "ExplorerIcon.png")
        ];

        foreach (var candidate in candidatePaths)
        {
            try
            {
                var fullPath = Path.GetFullPath(candidate);
                if (File.Exists(fullPath))
                {
                    var bytes = File.ReadAllBytes(fullPath);
                    if (bytes.Length > 0) return bytes;
                }
            }
            catch { }
        }

        return null;
    }

    private static byte[]? ReadResourceBytes(Uri uri)
    {
        try
        {
            using var stream = AssetLoader.Open(uri);
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            var bytes = ms.ToArray();
            return bytes.Length > 0 ? bytes : null;
        }
        catch
        {
            return null;
        }
    }

    [DllImport(ObjCLibrary, EntryPoint = "objc_getClass")]
    private static extern IntPtr ObjCGetClass([MarshalAs(UnmanagedType.LPStr)] string name);

    [DllImport(ObjCLibrary, EntryPoint = "sel_registerName")]
    private static extern IntPtr ObjCSelector([MarshalAs(UnmanagedType.LPStr)] string name);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr arg);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid(IntPtr receiver, IntPtr selector, IntPtr arg);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendDataWithBytes(IntPtr receiver, IntPtr selector, IntPtr bytes, nuint length);
}
