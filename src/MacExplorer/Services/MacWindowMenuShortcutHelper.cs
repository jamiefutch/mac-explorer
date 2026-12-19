using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Serilog;

namespace MacExplorer.Services;

public static class MacWindowMenuShortcutHelper
{
    private const string ObjCLibrary = "/usr/lib/libobjc.A.dylib";
    private const string AppKitLibrary = "/System/Library/Frameworks/AppKit.framework/AppKit";

    internal const ulong ModifierShift = 1UL << 17;
    internal const ulong ModifierControl = 1UL << 18;
    internal const ulong ModifierFunction = 1UL << 23;

    internal const string UpArrowKey = "\uF700";
    internal const string DownArrowKey = "\uF701";
    internal const string LeftArrowKey = "\uF702";
    internal const string RightArrowKey = "\uF703";

    internal static IReadOnlyDictionary<string, (string KeyEquivalent, ulong ModifierMask)> WindowItemShortcuts { get; } =
        new Dictionary<string, (string, ulong)>(StringComparer.Ordinal)
        {
            ["Fill"] = ("f", ModifierControl | ModifierFunction),
            ["Center"] = ("c", ModifierControl | ModifierFunction)
        };

    internal static IReadOnlyDictionary<string, (string KeyEquivalent, ulong ModifierMask)> MoveAndResizeShortcuts { get; } =
        new Dictionary<string, (string, ulong)>(StringComparer.Ordinal)
        {
            ["Left"] = (LeftArrowKey, ModifierControl | ModifierFunction),
            ["Right"] = (RightArrowKey, ModifierControl | ModifierFunction),
            ["Top"] = (UpArrowKey, ModifierControl | ModifierFunction),
            ["Bottom"] = (DownArrowKey, ModifierControl | ModifierFunction),
            ["Left & Right"] = (LeftArrowKey, ModifierControl | ModifierFunction | ModifierShift),
            ["Right & Left"] = (RightArrowKey, ModifierControl | ModifierFunction | ModifierShift),
            ["Top & Bottom"] = (UpArrowKey, ModifierControl | ModifierFunction | ModifierShift),
            ["Bottom & Top"] = (DownArrowKey, ModifierControl | ModifierFunction | ModifierShift),
            ["Return to Previous Size"] = ("r", ModifierControl | ModifierFunction)
        };

    public static bool TryApplyFinderWindowShortcuts()
    {
        if (!OperatingSystem.IsMacOS()) return false;

        try
        {
            NativeLibrary.Load(AppKitLibrary);

            var nsAppClass = ObjCGetClass("NSApplication");
            var nsStringClass = ObjCGetClass("NSString");
            if (nsAppClass == IntPtr.Zero || nsStringClass == IntPtr.Zero) return false;

            var app = Send(nsAppClass, ObjCSelector("sharedApplication"));
            if (app == IntPtr.Zero) return false;

            var mainMenu = Send(app, ObjCSelector("mainMenu"));
            if (mainMenu == IntPtr.Zero)
            {
                Log.Debug("NSApplication.mainMenu is not ready yet; Finder Window shortcuts deferred.");
                return false;
            }

            var windowItem = FindMenuItemByTitle(mainMenu, "Window");
            if (windowItem == IntPtr.Zero)
            {
                Log.Debug("Window menu item not found in NSApplication.mainMenu.");
                return false;
            }

            var windowMenu = Send(windowItem, ObjCSelector("submenu"));
            if (windowMenu == IntPtr.Zero)
            {
                Log.Debug("Window submenu is nil.");
                return false;
            }

            ApplyShortcutsToMenu(windowMenu, nsStringClass, WindowItemShortcuts);

            var moveAndResizeItem = FindMenuItemByTitle(windowMenu, "Move & Resize");
            if (moveAndResizeItem != IntPtr.Zero)
            {
                var moveAndResizeMenu = Send(moveAndResizeItem, ObjCSelector("submenu"));
                if (moveAndResizeMenu != IntPtr.Zero)
                    ApplyShortcutsToMenu(moveAndResizeMenu, nsStringClass, MoveAndResizeShortcuts);
            }

            return true;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to apply Finder Window menu shortcuts via AppKit.");
            return false;
        }
    }

    private static void ApplyShortcutsToMenu(
        IntPtr menu,
        IntPtr nsStringClass,
        IReadOnlyDictionary<string, (string KeyEquivalent, ulong ModifierMask)> shortcuts)
    {
        var setKeySel = ObjCSelector("setKeyEquivalent:");
        var setMaskSel = ObjCSelector("setKeyEquivalentModifierMask:");
        var stringWithUtf8Sel = ObjCSelector("stringWithUTF8String:");

        foreach (var (title, spec) in shortcuts)
        {
            var item = FindMenuItemByTitle(menu, title);
            if (item == IntPtr.Zero) continue;

            var utf8 = Marshal.StringToCoTaskMemUTF8(spec.KeyEquivalent);
            try
            {
                var nsKey = Send(nsStringClass, stringWithUtf8Sel, utf8);
                if (nsKey == IntPtr.Zero) continue;
                SendVoid(item, setKeySel, nsKey);
                SendVoidMask(item, setMaskSel, (nuint)spec.ModifierMask);
            }
            finally
            {
                Marshal.FreeCoTaskMem(utf8);
            }
        }
    }

    private static IntPtr FindMenuItemByTitle(IntPtr menu, string expectedTitle)
    {
        var itemArray = Send(menu, ObjCSelector("itemArray"));
        if (itemArray == IntPtr.Zero) return IntPtr.Zero;

        var count = (int)SendCount(itemArray, ObjCSelector("count"));
        var objectAtIndexSel = ObjCSelector("objectAtIndex:");
        var titleSel = ObjCSelector("title");
        var utf8Sel = ObjCSelector("UTF8String");

        for (var i = 0; i < count; i++)
        {
            var item = SendIndex(itemArray, objectAtIndexSel, (nuint)i);
            if (item == IntPtr.Zero) continue;
            var nsTitle = Send(item, titleSel);
            if (nsTitle == IntPtr.Zero) continue;
            var utf8Ptr = Send(nsTitle, utf8Sel);
            if (utf8Ptr == IntPtr.Zero) continue;
            var title = Marshal.PtrToStringUTF8(utf8Ptr);
            if (string.Equals(title, expectedTitle, StringComparison.Ordinal))
                return item;
        }

        return IntPtr.Zero;
    }

    [DllImport(ObjCLibrary, EntryPoint = "objc_getClass")]
    private static extern IntPtr ObjCGetClass(string className);

    [DllImport(ObjCLibrary, EntryPoint = "sel_registerName")]
    private static extern IntPtr ObjCSelector(string selectorName);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr arg1);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern nuint SendCount(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendIndex(IntPtr receiver, IntPtr selector, nuint index);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid(IntPtr receiver, IntPtr selector, IntPtr arg1);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern void SendVoidMask(IntPtr receiver, IntPtr selector, nuint mask);
}
