using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Media;

namespace MacExplorer.Services;

/// <param name="Color">Finder's color number: 0 none, 1 gray, 2 green, 3 purple, 4 blue, 5 yellow, 6 red, 7 orange.</param>
public sealed record FinderTag(string Name, int Color)
{
    private static readonly string[] s_colors = { "#808080", "#8E8E93", "#34C759", "#AF52DE", "#007AFF", "#FFCC00", "#FF3B30", "#FF9500" };
    public IBrush Brush => Avalonia.Media.Brush.Parse(s_colors[Math.Clamp(Color, 0, 7)]);
    public static IReadOnlyList<FinderTag> Standard { get; } = new FinderTag[]
    {
        new("Red", 6), new("Orange", 7), new("Yellow", 5), new("Green", 2), new("Blue", 4), new("Purple", 3), new("Gray", 1)
    };
}

public interface IFinderTagService
{
    bool IsSupported { get; }
    IReadOnlyList<FinderTag> Read(string path);
    void Write(string path, IReadOnlyList<FinderTag> tags);
}

/// <summary>Finder keeps tags in an extended attribute: a binary property list holding "name\ncolor" strings.</summary>
public sealed class FinderTagService : IFinderTagService
{
    private const string Attribute = "com.apple.metadata:_kMDItemUserTags";
    // Holds the colour label, which macOS keeps in step with the tags, among unrelated flags.
    private const string FinderInfo = "com.apple.FinderInfo";
    private const int FinderInfoSize = 32;
    private const int NoSuchAttribute = 93;

    public bool IsSupported => OperatingSystem.IsMacOS();

    public IReadOnlyList<FinderTag> Read(string path)
    {
        if (!IsSupported) return Array.Empty<FinderTag>();
        var size = GetAttribute(path, Attribute, null, 0, 0, 0);
        if (size <= 0) return Array.Empty<FinderTag>();
        var data = new byte[size];
        size = GetAttribute(path, Attribute, data, data.Length, 0, 0);
        if (size <= 0) return Array.Empty<FinderTag>();
        try { return Decode(data.AsSpan(0, (int)size)); }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            Serilog.Log.Warning(ex, "Unable to read Finder tags of {Path}", path);
            return Array.Empty<FinderTag>();
        }
    }

    public void Write(string path, IReadOnlyList<FinderTag> tags)
    {
        if (!IsSupported) throw new PlatformNotSupportedException("Finder tags are only available on macOS.");
        Store(path, Attribute, tags.Count == 0 ? null : Encode(tags));

        var info = new byte[FinderInfoSize];
        if (GetAttribute(path, FinderInfo, info, info.Length, 0, 0) < 0) ThrowUnlessMissing();
        var updated = WithLabel(info, tags);
        if (!updated.AsSpan().SequenceEqual(info)) Store(path, FinderInfo, updated.All(value => value == 0) ? null : updated);
    }

    /// <summary>Sets the label to the last coloured tag, leaving flags such as "hidden" and "has a custom icon" alone.</summary>
    internal static byte[] WithLabel(byte[] finderInfo, IReadOnlyList<FinderTag> tags)
    {
        var color = tags.LastOrDefault(tag => tag.Color is > 0 and < 8)?.Color ?? 0;
        var updated = (byte[])finderInfo.Clone();
        // The flags are a big-endian 16-bit value at offset 8, for files and folders alike; bits 1 to 3 are the label.
        updated[9] = (byte)(updated[9] & ~0x0E | color << 1);
        return updated;
    }

    private static void Store(string path, string name, byte[]? value)
    {
        if (value is null) { if (RemoveAttribute(path, name, 0) != 0) ThrowUnlessMissing(); }
        else if (SetAttribute(path, name, value, value.Length, 0, 0) != 0) Throw(Marshal.GetLastPInvokeError());
    }

    private static void ThrowUnlessMissing()
    {
        var error = Marshal.GetLastPInvokeError();
        if (error != NoSuchAttribute) Throw(error);
    }

    private static void Throw(int error) => throw new IOException($"Could not change tags: {Marshal.GetPInvokeErrorMessage(error)}");

    internal static byte[] Encode(IReadOnlyList<FinderTag> tags)
    {
        var objects = tags.Select(tag => EncodeString(tag.Color == 0 ? tag.Name : $"{tag.Name}\n{tag.Color}"))
            .Prepend(Header(0xA0, tags.Count).Concat(Enumerable.Range(1, tags.Count).SelectMany(index => Number(index, 2))).ToArray());
        using var stream = new MemoryStream();
        stream.Write("bplist00"u8);
        var offsets = new List<int>();
        foreach (var data in objects)
        {
            offsets.Add((int)stream.Position);
            stream.Write(data);
        }
        var table = stream.Position;
        foreach (var offset in offsets) stream.Write(Number(offset, 4));
        // Trailer: padding, offset size, reference size, object count, root object, offset table position.
        stream.Write(new byte[] { 0, 0, 0, 0, 0, 0, 4, 2 });
        foreach (var value in new[] { offsets.Count, 0, table }) stream.Write(Number(value, 8));
        return stream.ToArray();
    }

    private static byte[] EncodeString(string text) => Ascii.IsValid(text)
        ? Header(0x50, text.Length).Concat(Encoding.ASCII.GetBytes(text)).ToArray()
        : Header(0x60, text.Length).Concat(Encoding.BigEndianUnicode.GetBytes(text)).ToArray();

    // Lengths of 15 or more follow as a separate integer.
    private static byte[] Header(int type, int length) => length < 15 ? new[] { (byte)(type | length) }
        : new[] { (byte)(type | 15), (byte)0x12 }.Concat(Number(length, 4)).ToArray();

    private static byte[] Number(long value, int size)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        return bytes[(8 - size)..];
    }

    internal static IReadOnlyList<FinderTag> Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < 40 || !data.StartsWith("bplist00"u8)) throw new InvalidDataException("Not a binary property list.");
        var trailer = data[^32..];
        int offsetSize = trailer[6], referenceSize = trailer[7];
        var count = ReadNumber(trailer[8..16]);
        var table = ReadNumber(trailer[24..32]);
        var root = Object(data, ReadNumber(trailer[16..24]));
        if (root[0] >> 4 != 0xA) throw new InvalidDataException("Tags are not a list.");
        var (length, start) = Length(root);
        var tags = new List<FinderTag>();
        for (var i = 0; i < length; i++)
        {
            var item = Object(data, ReadNumber(root.Slice(start + i * referenceSize, referenceSize)));
            var (characters, textStart) = Length(item);
            var text = (item[0] >> 4) switch
            {
                5 => Encoding.ASCII.GetString(item.Slice(textStart, characters)),
                6 => Encoding.BigEndianUnicode.GetString(item.Slice(textStart, checked(characters * 2))),
                _ => throw new InvalidDataException("A tag is not text.")
            };
            var parts = text.Split('\n');
            tags.Add(new FinderTag(parts[0], parts.Length > 1 && int.TryParse(parts[1], out var color) ? color : 0));
        }
        return tags;

        ReadOnlySpan<byte> Object(ReadOnlySpan<byte> all, int index)
        {
            if (index >= count) throw new InvalidDataException("Bad object reference.");
            return all[ReadNumber(all.Slice(checked(table + index * offsetSize), offsetSize))..];
        }
    }

    private static (int Length, int Start) Length(ReadOnlySpan<byte> item)
    {
        var length = item[0] & 15;
        if (length < 15) return (length, 1);
        var size = 1 << (item[1] & 15);
        return (ReadNumber(item.Slice(2, size)), 2 + size);
    }

    private static int ReadNumber(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is 0 or > 8) throw new InvalidDataException("Bad integer size.");
        long value = 0;
        foreach (var b in bytes) value = value << 8 | b;
        return checked((int)value);
    }

    [DllImport("libSystem.B.dylib", EntryPoint = "getxattr", SetLastError = true)]
    private static extern nint GetAttribute([MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [Out] byte[]? value, nint size, uint position, int options);
    [DllImport("libSystem.B.dylib", EntryPoint = "setxattr", SetLastError = true)]
    private static extern int SetAttribute([MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name, byte[] value, nint size, uint position, int options);
    [DllImport("libSystem.B.dylib", EntryPoint = "removexattr", SetLastError = true)]
    private static extern int RemoveAttribute([MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int options);
}
