using System;
using System.IO;
using System.Runtime.InteropServices;

namespace MacExplorer.Services;

internal sealed class AttributeCompanions(string folder)
{
    private const string Prefix = "._";
    private const uint ExtendedAttributes = 0x4000;
    private bool? _storesAttributes;

    public bool Contains(FileInfo file)
    {
        if (!OperatingSystem.IsMacOS() || !file.Name.StartsWith(Prefix, StringComparison.Ordinal) || file.Name.Length == Prefix.Length) return false;
        if (!Path.Exists(Path.Combine(folder, file.Name[Prefix.Length..]))) return false;
        return !(_storesAttributes ??= StoresAttributes(folder)) && HasSignature(file.FullName);
    }

    private static bool HasSignature(string path)
    {
        Span<byte> start = stackalloc byte[4];
        using var stream = File.OpenRead(path);
        return stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) == start.Length
            && start.SequenceEqual<byte>([0x00, 0x05, 0x16, 0x07]);
    }

    private static bool StoresAttributes(string path)
    {
        var request = new AttributeList { Count = 5, Volume = 0x80000000 | 0x00020000 };
        var result = new uint[9];
        if (GetAttributes(path, ref request, result, (nuint)(result.Length * sizeof(uint)), 0) != 0) return true;
        return (result[6] & ExtendedAttributes) == 0 || (result[2] & ExtendedAttributes) != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AttributeList
    {
        public ushort Count;
        public ushort Reserved;
        public uint Common;
        public uint Volume;
        public uint Directory;
        public uint File;
        public uint Fork;
    }

    [DllImport("libSystem.B.dylib", EntryPoint = "getattrlist", SetLastError = true)]
    private static extern int GetAttributes([MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        ref AttributeList request, [Out] uint[] result, nuint size, uint options);
}
