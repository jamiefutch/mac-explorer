using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace MacExplorer.Services;

/// <summary>Lists browsable volumes from the mount table. Only free space touches the volumes themselves.</summary>
internal static class VolumeReader
{
    // Darwin's 64-bit-inode struct statfs, identical on x64 and arm64.
    internal const int StatfsSize = 2168;
    internal const int FlagsOffset = 64;
    internal const int MountPathOffset = 88;
    internal const int MountPathLength = 1024;
    internal const int SourceOffset = 1112;
    internal const uint DontBrowse = 0x00100000;
    private const int NoWait = 2;
    private const int MaxMounts = 1 << 16;
    private static int s_fallbackLogged;

    /// <summary>One entry of the macOS mount table.</summary>
    internal readonly record struct MacMount(string Path, string Source, uint Flags, long? FreeBytes);

    /// <summary>A reader for one caller, which must not call it concurrently.</summary>
    public static Func<IReadOnlyList<VolumeInfo>> CreateReader()
    {
        var space = new FreeSpaceReader();
        return () => space.Fill(Read());
    }

    public static IReadOnlyList<VolumeInfo> Read()
    {
        if (OperatingSystem.IsMacOS()) return MacVolumes(ReadMacMounts());
        if (OperatingSystem.IsLinux()) return LinuxVolumes(Directory.GetLogicalDrives());
        if (OperatingSystem.IsWindows())
            return WindowsVolumes(DriveInfo.GetDrives().Select(drive =>
                (drive.Name, drive.DriveType, (Func<bool>)(() => drive.IsReady))), Path.GetPathRoot(Environment.SystemDirectory));
        return Array.Empty<VolumeInfo>();
    }

    internal static IReadOnlyList<VolumeInfo> MacVolumes(IReadOnlyList<MacMount> mounts)
    {
        var systemDisk = DiskOf(mounts.FirstOrDefault(mount => mount.Path == "/").Source);
        return Normalize(from mount in mounts
            where (mount.Flags & DontBrowse) == 0
            let segments = SegmentsBelow(mount.Path, "/Volumes/")
            where segments.Length == 1 && !segments[0].StartsWith('.')
            let disk = DiskOf(mount.Source)
            // The kernel's cached value goes stale for disks, but probing a network share may hang.
            select new VolumeInfo(segments[0], mount.Path, disk is null ? mount.FreeBytes : null,
                mount.Source.Length == 0 || (disk is not null && disk == systemDisk) ? DriveEjection.None
                    : disk is not null ? DriveEjection.DiskutilEject : DriveEjection.DiskutilUnmount, disk));

        static string? DiskOf(string? source) =>
            Regex.Match(source ?? string.Empty, @"^/dev/(disk\d+)") is { Success: true } match ? match.Groups[1].Value : null;
    }

    // Desktops mount at /media/<drive>, /media/<user>/<drive>, or /run/media/<user>/<drive>.
    internal static IReadOnlyList<VolumeInfo> LinuxVolumes(IEnumerable<string> mounts) =>
        Normalize(from path in mounts
            let segments = SegmentsBelow(path, "/media/").Concat(SegmentsBelow(path, "/run/media/")).ToArray()
            where segments.Length is 1 or 2
            select new VolumeInfo(segments[^1], path, Ejection: DriveEjection.Umount));

    internal static IReadOnlyList<VolumeInfo> WindowsVolumes(
        IEnumerable<(string Root, DriveType Type, Func<bool> IsReady)> drives, string? systemRoot) =>
        // Readiness of a disconnected network drive can block for a long time, so it is never queried.
        Normalize(drives.Where(drive => !string.Equals(drive.Root, systemRoot, StringComparison.OrdinalIgnoreCase)
                && (drive.Type == DriveType.Network || drive.IsReady()))
            .Select(drive => new VolumeInfo(drive.Root, drive.Root)));

    /// <summary>Parses consecutive Darwin statfs records.</summary>
    internal static List<MacMount> ParseStatfs(ReadOnlySpan<byte> records)
    {
        var mounts = new List<MacMount>();
        for (; records.Length >= StatfsSize; records = records[StatfsSize..])
        {
            var blockSize = BinaryPrimitives.ReadUInt32LittleEndian(records);
            var blocks = BinaryPrimitives.ReadUInt64LittleEndian(records[8..]);
            var free = (UInt128)blockSize * BinaryPrimitives.ReadUInt64LittleEndian(records[24..]);
            mounts.Add(new MacMount(ReadPath(records[MountPathOffset..]), ReadPath(records[SourceOffset..]),
                BinaryPrimitives.ReadUInt32LittleEndian(records[FlagsOffset..]),
                blocks == 0 || free > long.MaxValue ? null : (long)free));
        }
        return mounts;

        static string ReadPath(ReadOnlySpan<byte> field)
        {
            field = field[..MountPathLength];
            var end = field.IndexOf((byte)0);
            return Encoding.UTF8.GetString(end < 0 ? field : field[..end]);
        }
    }

    private static string[] SegmentsBelow(string path, string root) => path.StartsWith(root, StringComparison.Ordinal)
        ? path[root.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();

    private static VolumeInfo[] Normalize(IEnumerable<VolumeInfo> volumes) => volumes
        .DistinctBy(volume => volume.Path, PathSafety.Comparer)
        .OrderBy(volume => volume.Name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(volume => volume.Path, StringComparer.Ordinal).ToArray();

    private static IReadOnlyList<MacMount> ReadMacMounts()
    {
        Exception? error = null;
        try
        {
            var mounts = ParseStatfs(ReadStatfs());
            // The root is always mounted; its absence means the native layout was not what we expect.
            if (mounts.Any(mount => mount.Path == "/")) return mounts;
        }
        catch (Exception ex) { error = ex; }
        if (Interlocked.Exchange(ref s_fallbackLogged, 1) == 0)
            Serilog.Log.Warning(error, "Unable to use getfsstat; listing drives without mount flags");
        return Directory.GetLogicalDrives().Select(path => new MacMount(path, string.Empty, 0, null)).ToArray();
    }

    private static byte[] ReadStatfs()
    {
        // Volumes can appear between the two calls, so a full buffer may be truncated.
        for (var capacity = Checked(GetFsStat(null, 0)) + 8; capacity <= MaxMounts; capacity *= 2)
        {
            var buffer = new byte[capacity * StatfsSize];
            var count = Checked(GetFsStat(buffer, buffer.Length));
            if (count < capacity) return buffer[..(count * StatfsSize)];
        }
        throw new IOException("The mount table is too large.");

        static int Checked(int count) => count >= 0 ? count : throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    // NoWait returns cached data, so an unreachable network share cannot stall the call.
    private static int GetFsStat(byte[]? buffer, int size) => RuntimeInformation.ProcessArchitecture == Architecture.X64
        ? GetFsStatX64(buffer, size, NoWait) : GetFsStatArm64(buffer, size, NoWait);

    [DllImport("libSystem.B.dylib", EntryPoint = "getfsstat$INODE64", SetLastError = true)]
    private static extern int GetFsStatX64([Out] byte[]? buffer, int size, int flags);

    [DllImport("libSystem.B.dylib", EntryPoint = "getfsstat", SetLastError = true)]
    private static extern int GetFsStatArm64([Out] byte[]? buffer, int size, int flags);
}
