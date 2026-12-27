using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;

namespace MacExplorer.Services;

/// <summary>The archive can only be handled by 7-Zip, which is not installed.</summary>
public sealed class ArchiveToolRequiredException(string message) : InvalidOperationException(message);

/// <summary>Reads and writes ZIP files when 7-Zip is not installed.</summary>
internal static class ZipArchiveTool
{
    private const int BlockSize = 128 * 1024;
    private const int MaxLinkLength = 4096;
    private const int TypeMask = 0xF000;
    private const int FileType = 0x8000;
    private const int FolderType = 0x4000;
    private const int LinkType = 0xA000;
    private const int PermissionMask = 0x1FF;
    private static readonly uint[] CrcTable = CreateCrcTable();

    public static IReadOnlyList<ArchiveEntry> List(string archive, CancellationToken cancellationToken)
    {
        using var zip = Open(archive);
        return zip.Entries.Select(entry =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new ArchiveEntry(entry.FullName.TrimEnd('/'), entry.Length, IsFolder(entry), entry.IsEncrypted, entry.LastWriteTime.DateTime, null);
        }).ToArray();
    }

    public static ArchiveExtraction Extract(string archive, IReadOnlyList<string>? selected, string destination, PasteConflictAction action,
        IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken)
    {
        using var zip = Open(archive);
        var items = zip.Entries.Where(entry => ArchivePaths.IsSelected(entry.FullName, selected))
            .Select(entry => (Entry: entry, Path: ArchivePaths.Relative(entry.FullName))).Where(item => item.Path.Length > 0).ToArray();
        RequireReadable(items.Select(item => item.Entry));
        var links = items.Where(item => IsLink(item.Entry)).Select(item => (item.Path, Target: ReadLink(item.Entry, item.Path))).ToArray();
        var folders = items.Where(item => IsFolder(item.Entry)).ToArray();
        var files = items.Where(item => !IsFolder(item.Entry) && !IsLink(item.Entry)).ToArray();
        var meter = new Meter(files.Sum(item => item.Entry.Length), "Extracting", progress, cancellationToken);
        var created = new HashSet<string>(StringComparer.Ordinal);
        var (extracted, skipped) = (0, 0);

        foreach (var folder in folders) CreateFolder(destination, folder.Path, created);
        foreach (var (entry, path) in files)
        {
            meter.Begin(path);
            if (TargetFor(path) is not { } target) { skipped++; continue; }
            WriteThenMove(target, temporary =>
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                    Copy(entry, output, meter);
                if (Permissions(entry) is { } mode && !OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, mode);
                File.SetLastWriteTime(temporary, entry.LastWriteTime.DateTime);
            });
            extracted++;
        }
        foreach (var (path, link) in links)
        {
            meter.Begin(path);
            if (TargetFor(path) is not { } target) { skipped++; continue; }
            WriteThenMove(target, temporary => File.CreateSymbolicLink(temporary, link));
            extracted++;
        }
        foreach (var (entry, path) in folders.OrderByDescending(folder => folder.Path.Length))
        {
            var folder = Path.Combine(destination, path);
            if (Permissions(entry) is { } mode && !OperatingSystem.IsWindows()) File.SetUnixFileMode(folder, mode | UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Directory.SetLastWriteTime(folder, entry.LastWriteTime.DateTime);
        }
        return new ArchiveExtraction(extracted, skipped);

        string? TargetFor(string path)
        {
            CreateFolder(destination, Path.GetDirectoryName(path) ?? string.Empty, created);
            var target = Path.Combine(destination, path);
            if (!ArchivePaths.IsTaken(target)) return target;
            if (action == PasteConflictAction.Skip) return null;
            if (action == PasteConflictAction.KeepBoth) return FileTransfer.UniquePath(Path.GetDirectoryName(target)!, Path.GetFileName(target), false);
            if (Directory.Exists(target) && new DirectoryInfo(target).LinkTarget is null)
                throw new IOException($"A folder with the name “{path}” already exists.");
            return target;
        }
    }

    public static void Add(string archive, IReadOnlyList<string> sources, IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken)
    {
        var added = new List<(string Name, FileSystemInfo Item)>();
        foreach (var source in sources) Collect(source, Path.GetFileName(source));
        var names = added.Select(item => item.Name.TrimEnd('/')).ToHashSet(StringComparer.Ordinal);
        Rewrite(archive, entry => !names.Contains(entry.FullName.TrimEnd('/')), added, progress, cancellationToken);

        void Collect(string path, string name)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (PathSafety.Comparer.Equals(path, archive)) return;
            var isFolder = File.GetAttributes(path).HasFlag(FileAttributes.Directory);
            FileSystemInfo item = isFolder ? new DirectoryInfo(path) : new FileInfo(path);
            if (!isFolder || item.LinkTarget is not null)
            {
                added.Add((name, item));
                return;
            }
            added.Add((name + "/", item));
            foreach (var child in Directory.EnumerateFileSystemEntries(path).Order(StringComparer.Ordinal))
                Collect(child, $"{name}/{Path.GetFileName(child)}");
        }
    }

    public static void Delete(string archive, IReadOnlyList<string> paths, IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken) =>
        Rewrite(archive, entry => !ArchivePaths.IsSelected(entry.FullName, paths), [], progress, cancellationToken);

    private static void Rewrite(string archive, Func<ZipArchiveEntry, bool> keep, IReadOnlyList<(string Name, FileSystemInfo Item)> added,
        IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken)
    {
        using var original = File.Exists(archive) ? Open(archive) : null;
        var kept = original?.Entries.Where(keep).ToArray() ?? [];
        RequireReadable(kept);
        var total = kept.Sum(entry => entry.Length) + added.Sum(item => item.Item is FileInfo { LinkTarget: null } file ? file.Length : 0);
        var meter = new Meter(total, original is null ? "Adding" : "Updating", progress, cancellationToken);
        WriteThenMove(archive, temporary =>
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite))
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
            {
                if (original is not null) zip.Comment = original.Comment;
                foreach (var entry in kept)
                {
                    meter.Begin(entry.FullName);
                    var copy = zip.CreateEntry(entry.FullName, entry.CompressedLength == entry.Length ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
                    copy.LastWriteTime = Within(entry.LastWriteTime);
                    copy.ExternalAttributes = entry.ExternalAttributes;
                    copy.Comment = entry.Comment;
                    using var target = copy.Open();
                    Copy(entry, target, meter);
                }
                foreach (var (name, item) in added)
                {
                    meter.Begin(name);
                    var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                    entry.LastWriteTime = Within(item.LastWriteTime);
                    entry.ExternalAttributes = AttributesOf(item);
                    if (item is DirectoryInfo { LinkTarget: null }) continue;
                    using var target = entry.Open();
                    if (item.LinkTarget is { } link) target.Write(System.Text.Encoding.UTF8.GetBytes(link));
                    else
                    {
                        using var source = new FileStream(item.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        Copy(source, target, meter);
                    }
                }
            }
            if (original is not null && !OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, File.GetUnixFileMode(archive));
        });
    }

    private static ZipArchive Open(string archive)
    {
        try { return ZipFile.OpenRead(archive); }
        catch (InvalidDataException ex) { throw new InvalidOperationException($"Could not read archive: “{Path.GetFileName(archive)}” is damaged or is not a ZIP file.", ex); }
    }

    private static void RequireReadable(IEnumerable<ZipArchiveEntry> entries)
    {
        if (entries.Any(entry => entry.IsEncrypted))
            throw new ArchiveToolRequiredException("This archive has a password, which needs 7-Zip. Open the archive to install it.");
    }

    private static Stream OpenEntry(ZipArchiveEntry entry)
    {
        try { return entry.Open(); }
        catch (InvalidDataException) { throw new ArchiveToolRequiredException($"“{entry.FullName}” can only be read with 7-Zip. Open the archive to install it."); }
    }

    private static void Copy(ZipArchiveEntry entry, Stream output, Meter meter)
    {
        using var input = OpenEntry(entry);
        try
        {
            var (length, crc) = Copy(input, output, meter, entry.Length);
            if (length == entry.Length && crc == entry.Crc32) return;
        }
        catch (InvalidDataException) { }
        throw new InvalidOperationException($"“{entry.FullName}” is damaged in the archive.");
    }

    private static (long Length, uint Crc) Copy(Stream input, Stream output, Meter meter, long limit = long.MaxValue)
    {
        var buffer = new byte[BlockSize];
        var length = 0L;
        var crc = uint.MaxValue;
        int read;
        while ((read = input.Read(buffer)) > 0)
        {
            length += read;
            if (length > limit) throw new InvalidDataException();
            foreach (var value in buffer.AsSpan(0, read)) crc = CrcTable[(byte)(crc ^ value)] ^ (crc >> 8);
            output.Write(buffer, 0, read);
            meter.Advance(read);
        }
        return (length, ~crc);
    }

    private static string ReadLink(ZipArchiveEntry entry, string path)
    {
        if (entry.Length > MaxLinkLength) throw new InvalidOperationException($"“{path}” is damaged in the archive.");
        using var content = new MemoryStream();
        Copy(entry, content, new Meter(0, string.Empty, null, CancellationToken.None));
        var target = System.Text.Encoding.UTF8.GetString(content.ToArray());
        var depth = path.Count(character => character == '/');
        foreach (var part in target.Split('/'))
        {
            if (part is "" or ".") continue;
            depth += part == ".." ? -1 : 1;
            if (depth < 0) break;
        }
        if (target.Length == 0 || Path.IsPathRooted(target) || depth < 0)
            throw new InvalidOperationException($"“{path}” links to a place outside the destination folder. Nothing was extracted.");
        return target;
    }

    private static void CreateFolder(string destination, string path, HashSet<string> created)
    {
        if (path.Length == 0 || created.Contains(path)) return;
        CreateFolder(destination, Path.GetDirectoryName(path) ?? string.Empty, created);
        var folder = new DirectoryInfo(Path.Combine(destination, path));
        if (folder.LinkTarget is not null) throw new IOException($"“{path}” is a link, so nothing was extracted into it.");
        folder.Create();
        created.Add(path);
    }

    private static void WriteThenMove(string target, Action<string> write)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(target)!, $".macexplorer-{Guid.NewGuid():N}");
        try
        {
            write(temporary);
            File.Move(temporary, target, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    private static bool IsFolder(ZipArchiveEntry entry) => entry.FullName.EndsWith('/') || Type(entry) == FolderType;
    private static bool IsLink(ZipArchiveEntry entry) => Type(entry) == LinkType;
    private static int Type(ZipArchiveEntry entry) => (entry.ExternalAttributes >> 16) & TypeMask;
    private static UnixFileMode? Permissions(ZipArchiveEntry entry) =>
        ((entry.ExternalAttributes >> 16) & PermissionMask) is var mode and not 0 ? (UnixFileMode)mode : null;

    private static int AttributesOf(FileSystemInfo item)
    {
        if (item.LinkTarget is not null) return (LinkType | PermissionMask) << 16;
        var type = item is DirectoryInfo ? FolderType : FileType;
        return OperatingSystem.IsWindows() ? (int)item.Attributes & 0xFF : (type | ((int)item.UnixFileMode & PermissionMask)) << 16;
    }

    private static DateTimeOffset Within(DateTimeOffset time) =>
        time.Year < 1980 ? new DateTime(1980, 1, 1) : time.Year > 2107 ? new DateTime(2107, 12, 31) : time;

    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];
        for (var index = 0u; index < table.Length; index++)
        {
            var value = index;
            for (var bit = 0; bit < 8; bit++) value = (value & 1) == 0 ? value >> 1 : 0xEDB88320 ^ (value >> 1);
            table[index] = value;
        }
        return table;
    }

    private sealed class Meter(long total, string verb, IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken)
    {
        private long _done;
        private int _percent = -1;
        private string _name = string.Empty;

        public void Begin(string path)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _name = Path.GetFileName(path.TrimEnd('/'));
        }

        public void Advance(int bytes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _done += bytes;
            var percent = total == 0 ? 100 : (int)Math.Clamp(_done * 100d / total, 0, 100);
            if (percent == _percent) return;
            _percent = percent;
            progress?.Report(new ArchiveProgress(percent, 100, $"{verb} {_name}"));
        }
    }
}
