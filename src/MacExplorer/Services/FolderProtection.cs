using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace MacExplorer.Services;

internal sealed record FolderProtection(int Device, ulong FileId, UnixFileMode Mode)
{
    private const uint DeviceAttribute = 0x00000002;
    private const uint FileIdAttribute = 0x02000000;
    private const uint NoFollow = 0x00000001;

    public static FolderProtection? Capture(string path)
    {
        if (!OperatingSystem.IsMacOS() || !Directory.Exists(path) || new DirectoryInfo(path).LinkTarget is not null) return null;
        var request = new AttributeList { BitmapCount = 5, CommonAttributes = DeviceAttribute | FileIdAttribute };
        if (GetAttributeList(path, ref request, out var identity, (nuint)Marshal.SizeOf<Identity>(), NoFollow) != 0) return null;
        try { return new FolderProtection(identity.Device, identity.FileId, File.GetUnixFileMode(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public static async Task<string?> RelocateAsync(string path, FolderProtection? own, Func<Task<string?>> move)
    {
        if (own is null || (own.Mode & FolderMetadata.OwnerOnly) == FolderMetadata.OwnerOnly || own != Capture(path)
            || !TrySetMode(path, FolderMetadata.OwnerOnly)) return await move();
        string? moved = null;
        try
        {
            moved = await move();
            return moved;
        }
        finally { TrySetMode(moved ?? path, own.Mode); }
    }

    public static bool TrySetMode(string path, UnixFileMode mode)
    {
        if (OperatingSystem.IsWindows()) return false;
        try
        {
            File.SetUnixFileMode(path, mode);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Serilog.Log.Warning(ex, "Unable to set the permissions of {Path}", path);
            return false;
        }
    }

    public static void MakeTreeRemovable(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0) return;
        if (OperatingSystem.IsMacOS()) _ = ChangeFlags(path, 0);
        if ((attributes & FileAttributes.Directory) == 0) return;
        TrySetMode(path, FolderMetadata.OwnerOnly);
        foreach (var child in Directory.EnumerateFileSystemEntries(path)) MakeTreeRemovable(child);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AttributeList
    {
        public ushort BitmapCount;
        public ushort Reserved;
        public uint CommonAttributes;
        public uint VolumeAttributes;
        public uint DirectoryAttributes;
        public uint FileAttributes;
        public uint ForkAttributes;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct Identity
    {
        public uint Length;
        public int Device;
        public ulong FileId;
    }

    [DllImport("libSystem.B.dylib", EntryPoint = "getattrlist", SetLastError = true)]
    private static extern int GetAttributeList([MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        ref AttributeList attributes, out Identity result, nuint size, uint options);

    [DllImport("libSystem.B.dylib", EntryPoint = "lchflags", SetLastError = true)]
    private static extern int ChangeFlags([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint flags);
}
