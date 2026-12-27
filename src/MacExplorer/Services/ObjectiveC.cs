using System;
using System.Runtime.InteropServices;

namespace MacExplorer.Services;

/// <summary>The few Objective-C calls that Quick Look needs.</summary>
internal static class ObjectiveC
{
    private const string Library = "/usr/lib/libobjc.A.dylib";

    public static bool Load(string framework) => NativeLibrary.TryLoad($"/System/Library/Frameworks/{framework}.framework/{framework}", out _);

    public static T InPool<T>(Func<T> action)
    {
        var pool = PushPool();
        try { return action(); }
        finally { PopPool(pool); }
    }

    public static IntPtr FileUrl(string path) => Send(GetClass("NSURL"), "fileURLWithPath:", Text(path));

    public static IntPtr Text(string value)
    {
        var utf8 = Marshal.StringToCoTaskMemUTF8(value);
        try { return Send(GetClass("NSString"), "stringWithUTF8String:", utf8); }
        finally { Marshal.FreeCoTaskMem(utf8); }
    }

    public static string? ReadText(IntPtr text) => text == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Send(text, "UTF8String"));

    public static bool RespondsTo(IntPtr target, string selector) => SendBool(target, GetSelector("respondsToSelector:"), GetSelector(selector)) != 0;
    public static bool Is(IntPtr target, string question) => SendBool(target, GetSelector(question), IntPtr.Zero) != 0;
    public static IntPtr Send(IntPtr target, string selector) => Send(target, GetSelector(selector));
    public static IntPtr Send(IntPtr target, string selector, IntPtr argument) => Send(target, GetSelector(selector), argument);
    public static IntPtr Send(IntPtr target, string selector, IntPtr first, IntPtr second, IntPtr third, IntPtr fourth) =>
        Send(target, GetSelector(selector), first, second, third, fourth);
    public static IntPtr SendThumbnailRequest(IntPtr target, IntPtr url, double side, double scale, nuint types) =>
        Send(target, GetSelector("initWithFileAtURL:size:scale:representationTypes:"), url, new Size(side, side), scale, types);

    [DllImport(Library, EntryPoint = "objc_getClass")] public static extern IntPtr GetClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Library, EntryPoint = "sel_registerName")] public static extern IntPtr GetSelector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Library, EntryPoint = "objc_allocateClassPair")] public static extern IntPtr CreateClass(IntPtr parent, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, nint extraBytes);
    [DllImport(Library, EntryPoint = "objc_registerClassPair")] public static extern void RegisterClass(IntPtr type);
    [DllImport(Library, EntryPoint = "class_addMethod")] public static extern byte AddMethod(IntPtr type, IntPtr selector, IntPtr implementation, [MarshalAs(UnmanagedType.LPUTF8Str)] string signature);
    [DllImport(Library, EntryPoint = "objc_autoreleasePoolPush")] private static extern IntPtr PushPool();
    [DllImport(Library, EntryPoint = "objc_autoreleasePoolPop")] private static extern void PopPool(IntPtr pool);
    [DllImport(Library, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr target, IntPtr selector);
    [DllImport(Library, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr target, IntPtr selector, IntPtr argument);
    [DllImport(Library, EntryPoint = "objc_msgSend")] private static extern byte SendBool(IntPtr target, IntPtr selector, IntPtr argument);
    [DllImport(Library, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr target, IntPtr selector, IntPtr first, IntPtr second, IntPtr third, IntPtr fourth);
    [DllImport(Library, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr target, IntPtr selector, IntPtr url, Size size, double scale, nuint types);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Size(double Width, double Height);
}
