using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MacExplorer.Services;

public static class MacPackages
{
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private static readonly Lazy<IntPtr> IsPackageKey = new(() =>
        Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(CoreFoundation), "kCFURLIsPackageKey")));

    public static bool IsPackage(DirectoryInfo folder)
    {
        if (!OperatingSystem.IsMacOS() || folder.Extension.Length < 2 || folder.Name.StartsWith('.') && folder.Name.LastIndexOf('.') == 0) return false;
        try
        {
            var target = folder.LinkTarget is null ? folder.FullName : folder.ResolveLinkTarget(true)?.FullName;
            return target is not null && Ask(target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool Ask(string path)
    {
        var bytes = Encoding.UTF8.GetBytes(path);
        var url = CreateUrl(IntPtr.Zero, bytes, bytes.Length, 1);
        if (url == IntPtr.Zero) return false;
        try
        {
            if (CopyProperty(url, IsPackageKey.Value, out var value, IntPtr.Zero) == 0 || value == IntPtr.Zero) return false;
            try { return GetBoolean(value) != 0; }
            finally { Release(value); }
        }
        finally { Release(url); }
    }

    [DllImport(CoreFoundation, EntryPoint = "CFURLCreateFromFileSystemRepresentation")]
    private static extern IntPtr CreateUrl(IntPtr allocator, byte[] path, nint length, byte isDirectory);

    [DllImport(CoreFoundation, EntryPoint = "CFURLCopyResourcePropertyForKey")]
    private static extern byte CopyProperty(IntPtr url, IntPtr key, out IntPtr value, IntPtr error);

    [DllImport(CoreFoundation, EntryPoint = "CFBooleanGetValue")]
    private static extern byte GetBoolean(IntPtr value);

    [DllImport(CoreFoundation, EntryPoint = "CFRelease")]
    private static extern void Release(IntPtr value);
}
