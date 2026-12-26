using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using MacExplorer.Models;

namespace MacExplorer.Services;

public sealed record SelectionSize(int Files, int Folders, FolderSize Size);

public static class ItemProperties
{
    private static readonly Lock s_names = new();

    public static string FormatSize(long bytes) => bytes < 1024
        ? $"{bytes:N0} {(bytes == 1 ? "byte" : "bytes")}" : $"{FileSystemObject.FormatBytes(bytes)} ({bytes:N0} bytes)";

    public static string FormatFolderSize(FolderSize size) =>
        $"{(size.UnreadableFolders > 0 ? "≥ " : string.Empty)}{FormatSize(size.Bytes)}, {size.Items:N0} {(size.Items == 1 ? "item" : "items")}";

    public static string? FormatUnreadable(FolderSize size) => size.UnreadableFolders switch
    {
        0 => null,
        1 => "1 folder could not be read",
        var count => $"{count:N0} folders could not be read"
    };

    public static string FormatMode(UnixFileMode mode)
    {
        Span<char> text = stackalloc char[9];
        const string letters = "rwxrwxrwx";
        for (var index = 0; index < 9; index++) text[index] = ((int)mode & (256 >> index)) != 0 ? letters[index] : '-';
        Special(ref text[2], UnixFileMode.SetUser, 's');
        Special(ref text[5], UnixFileMode.SetGroup, 's');
        Special(ref text[8], UnixFileMode.StickyBit, 't');
        return $"{text} ({Convert.ToString((int)mode, 8).PadLeft(3, '0')})";

        void Special(ref char letter, UnixFileMode flag, char mark)
        {
            if (mode.HasFlag(flag)) letter = letter == '-' ? char.ToUpperInvariant(mark) : mark;
        }
    }

    public static (UnixFileMode Mode, uint User, uint Group)? ReadStatus(string path)
    {
        if (ReadRecord(path) is not { } record) return null;
        return ((UnixFileMode)(BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(4)) & 0xFFF),
            BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(16)), BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(20)));
    }

    /// <summary>True for a cloud file that is not downloaded. Reading it would start the download.</summary>
    public static bool IsOnlyInCloud(string path)
    {
        const uint dataless = 0x40000000;
        return ReadRecord(path) is { } record && (BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(116)) & dataless) != 0;
    }

    private static byte[]? ReadRecord(string path)
    {
        if (!OperatingSystem.IsMacOS()) return null;
        var record = new byte[256];
        var result = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? LStatX64(path, record) : LStatArm64(path, record);
        return result == 0 ? record : null;
    }

    public static string UserName(uint id) => ReadName(GetPwUid, id);
    public static string GroupName(uint id) => ReadName(GetGrGid, id);

    private static string ReadName(Func<uint, IntPtr> read, uint id)
    {
        lock (s_names)
        {
            var record = read(id);
            return (record == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(record))) ?? id.ToString();
        }
    }

    public static SelectionSize Measure(IReadOnlyList<string> paths, IProgress<SelectionSize>? progress, CancellationToken cancellationToken)
    {
        var (files, folders) = (0, 0);
        var total = new FolderSize(0, 0);
        var selected = paths.ToHashSet(PathSafety.Comparer);
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FileAttributes attributes;
            try { attributes = File.GetAttributes(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            var isFolder = attributes.HasFlag(FileAttributes.Directory);
            if (isFolder) folders++; else files++;
            if (IsInsideSelection(path)) continue;
            if (!isFolder) total = total with { Bytes = total.Bytes + Length(path), Items = total.Items + 1 };
            else if (attributes.HasFlag(FileAttributes.ReparsePoint)) total = total with { Items = total.Items + 1 };
            else
            {
                var before = total;
                total = Add(before, FolderSizeService.Measure(path, cancellationToken,
                    progress is null ? null : size => progress.Report(new SelectionSize(files, folders, Add(before, size)))));
            }
        }
        return new SelectionSize(files, folders, total);

        static FolderSize Add(FolderSize a, FolderSize b) =>
            new(a.Bytes + b.Bytes, a.UnreadableFolders + b.UnreadableFolders, a.Items + b.Items + 1);

        static long Length(string path)
        {
            try { return new FileInfo(path).Length; }
            catch (IOException) { return 0; }
        }

        bool IsInsideSelection(string path)
        {
            for (var parent = Path.GetDirectoryName(path); parent is not null; parent = Path.GetDirectoryName(parent))
                if (selected.Contains(parent)) return true;
            return false;
        }
    }

    [DllImport("libSystem.B.dylib", EntryPoint = "lstat$INODE64", SetLastError = true)]
    private static extern int LStatX64([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [Out] byte[] record);

    [DllImport("libSystem.B.dylib", EntryPoint = "lstat", SetLastError = true)]
    private static extern int LStatArm64([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [Out] byte[] record);

    [DllImport("libSystem.B.dylib", EntryPoint = "getpwuid")]
    private static extern IntPtr GetPwUid(uint id);

    [DllImport("libSystem.B.dylib", EntryPoint = "getgrgid")]
    private static extern IntPtr GetGrGid(uint id);
}
