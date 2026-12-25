using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace MacExplorer.Services;

public interface IVolumeLocator
{
    string? VolumeOf(string path);
}

internal sealed class VolumeLocator : IVolumeLocator
{
    public string? VolumeOf(string path)
    {
        var full = Path.GetFullPath(path);
        if (!OperatingSystem.IsMacOS()) return Path.GetPathRoot(full);
        var record = new byte[VolumeReader.StatfsSize];
        var result = RuntimeInformation.ProcessArchitecture == Architecture.X64
            ? StatFsX64(full, record) : StatFsArm64(full, record);
        if (result != 0) return null;
        var mount = VolumeReader.ParseStatfs(record).Single().Path;
        return mount.Length == 0 ? null : mount;
    }

    [DllImport("libSystem.B.dylib", EntryPoint = "statfs$INODE64", SetLastError = true)]
    private static extern int StatFsX64([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [Out] byte[] record);

    [DllImport("libSystem.B.dylib", EntryPoint = "statfs", SetLastError = true)]
    private static extern int StatFsArm64([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [Out] byte[] record);
}
