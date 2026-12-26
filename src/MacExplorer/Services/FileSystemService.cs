using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MacExplorer.Models;

namespace MacExplorer.Services;

/// <summary>Blocking filesystem work always runs outside the UI thread. Read failures propagate.</summary>
public class FileSystemService : IFileSystemService
{
    private readonly Action<string, string> _moveDirectory;
    private readonly Action<string, string, bool> _copyCore;
    private readonly Func<string, string, int> _copyFolderAttributes;

    private readonly TrashService? _trash;

    public FileSystemService() : this(Directory.Move) { }
    public FileSystemService(TrashService trash) : this() => _trash = trash;

    // Narrow test seam for EXDEV without requiring an external volume. All copy
    // and delete work still uses the real filesystem and production safety checks.
    internal FileSystemService(Action<string, string> moveDirectory, Action<string, string, bool>? copyCore = null,
        Func<string, string, int>? copyFolderAttributes = null)
    {
        _moveDirectory = moveDirectory;
        _copyCore = copyCore ?? CopyCore;
        _copyFolderAttributes = copyFolderAttributes ?? FolderMetadata.CopyAttributes;
    }

    public Task<IEnumerable<object>> GetFileSystemObjectsAsync(string path) =>
        GetFileSystemObjectsAsync(path, CancellationToken.None);

    public IEnumerable<FileSystemEntry> EnumerateEntries(string path, CancellationToken cancellationToken)
    {
        var fullPath = PathSafety.FullPath(path);
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = false,
            RecurseSubdirectories = false,
            AttributesToSkip = 0,
            ReturnSpecialDirectories = false
        };
        var entries = new FileSystemEnumerable<FileSystemEntry>(fullPath,
            (ref System.IO.Enumeration.FileSystemEntry entry) =>
            {
                var name = entry.FileName.ToString();
                var isDirectory = entry.IsDirectory;
                var isReparsePoint = isDirectory && IsLink(System.IO.Path.Combine(fullPath, name));
                return new FileSystemEntry(fullPath, name, isDirectory, isReparsePoint);
            }, options);
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return entry;
        }
    }

    private static bool IsLink(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public Task<IEnumerable<object>> GetFileSystemObjectsAsync(string path, CancellationToken cancellationToken)
        => Task.Run<IEnumerable<object>>(() =>
    {
        var directory = new DirectoryInfo(PathSafety.FullPath(path));
        var items = new List<(FileSystemObject Item, bool IsDirectory, int Index)>();
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            cancellationToken.ThrowIfCancellationRequested();
            FileSystemObject item = entry is DirectoryInfo folder ? new DirectoryItem(folder) : new FileItem((FileInfo)entry);
            items.Add((item, item.OpensAsFolder, items.Count));
        }

        items.Sort((left, right) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directoryOrder = right.IsDirectory.CompareTo(left.IsDirectory);
            if (directoryOrder != 0) return directoryOrder;
            var nameOrder = NaturalOrder.Instance.Compare(left.Item.Name, right.Item.Name);
            return nameOrder != 0 ? nameOrder : left.Index.CompareTo(right.Index);
        });
        cancellationToken.ThrowIfCancellationRequested();
        return items.Select(item => (object)item.Item).ToArray();
    }, cancellationToken);

    public Task CopyAsync(string sourcePath, string destinationPath, bool overwrite = false) => Task.Run(() =>
    {
        try
        {
            var source = PathSafety.FullPath(sourcePath);
            var destination = PathSafety.FullPath(destinationPath);
            PathSafety.EnsureNotRoot(source);
            PathSafety.EnsureOutside(source, destination);
            _copyCore(source, destination, overwrite);
        }
        finally
        {
            PathSafety.ClearCanonicalCache();
        }
    });

    private void CopyCore(string source, string destination, bool overwrite)
    {
        var createdFolders = new List<string>();
        try { CopyContents(source, destination, overwrite, (source, destination), createdFolders); }
        catch
        {
            foreach (var folder in createdFolders)
                if (Directory.Exists(folder)) FolderProtection.TrySetMode(folder, FolderMetadata.OwnerOnly);
            throw;
        }
    }

    private void CopyContents(string source, string destination, bool overwrite,
        (string Source, string Destination) root, List<string> createdFolders)
    {
        FileSystemInfo info = Directory.Exists(source) ? new DirectoryInfo(source) : new FileInfo(source);
        var attributes = info.Attributes;
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            var target = info.LinkTarget;
            if (string.IsNullOrEmpty(target))
                throw new IOException($"Cannot resolve link target for symbolic link: {source}");

            if (Path.Exists(destination) || File.Exists(destination) || Directory.Exists(destination))
            {
                if (!overwrite)
                    throw new IOException($"Destination already exists: {destination}");
                DeleteExistingDestination(destination);
            }

            if ((attributes & FileAttributes.Directory) != 0)
                Directory.CreateSymbolicLink(destination, target);
            else
                File.CreateSymbolicLink(destination, target);
            return;
        }

        if ((attributes & FileAttributes.Directory) == 0)
        {
            if (TryCloneFile(source, destination, overwrite))
                return;
            File.Copy(source, destination, overwrite);
            return;
        }

        if (!overwrite && (Directory.Exists(destination) || File.Exists(destination)))
            throw new IOException($"Destination already exists: {destination}");

        var created = !Directory.Exists(destination);
        if (created)
        {
            FolderMetadata.CreateOwnerOnly(destination);
            createdFolders.Add(destination);
        }
        var folder = new DirectoryInfo(source);
        var companions = new AttributeCompanions(source);
        foreach (var item in folder.EnumerateFiles().Where(file => !companions.Contains(file)).Concat<FileSystemInfo>(folder.EnumerateDirectories()))
            CopyContents(item.FullName, Path.Combine(destination, item.Name), overwrite, root, createdFolders);
        if (!created) return;
        try { FolderMetadata.Copy(source, destination, _copyFolderAttributes); }
        catch (IOException ex) when (Directory.Exists(root.Source) && Directory.Exists(root.Destination)
            && (!Directory.Exists(source) || !Directory.Exists(destination)))
        {
            Serilog.Log.Information(ex, "Folder {Source} or its copy was moved or removed during the copy", source);
        }
    }

    private static void DeleteExistingDestination(string destination)
    {
        try
        {
            var attr = File.GetAttributes(destination);
            if ((attr & FileAttributes.ReparsePoint) != 0)
            {
                if ((attr & FileAttributes.Directory) != 0) Directory.Delete(destination);
                else File.Delete(destination);
            }
            else if ((attr & FileAttributes.Directory) != 0)
            {
                Directory.Delete(destination, recursive: true);
            }
            else
            {
                File.Delete(destination);
            }
        }
        catch
        {
            if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
            else if (File.Exists(destination) || Path.Exists(destination)) File.Delete(destination);
        }
    }

    private static bool TryCloneFile(string source, string destination, bool overwrite)
    {
        if (!OperatingSystem.IsMacOS()) return false;
        try
        {
            if (File.Exists(destination))
            {
                if (!overwrite) return false;
                File.Delete(destination);
            }
            if (CloneFileNative(source, destination, 0) == 0)
                return true;
        }
        catch
        {
            // Fall back to standard File.Copy
        }
        return false;
    }

    [DllImport("libSystem.B.dylib", EntryPoint = "clonefile", SetLastError = true)]
    private static extern int CloneFileNative(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string src,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string dst,
        uint flags);

    public Task MoveAsync(string sourcePath, string destinationPath) => Task.Run(() =>
    {
        try
        {
            var source = PathSafety.FullPath(sourcePath);
            var destination = PathSafety.FullPath(destinationPath);
            PathSafety.EnsureNotRoot(source);
            PathSafety.EnsureOutside(source, destination);
            if ((File.GetAttributes(source) & FileAttributes.Directory) == 0)
            {
                File.Move(source, destination);
                return;
            }
            try { _moveDirectory(source, destination); }
            catch (IOException ex) when (IsCrossDeviceMove(ex) || AreOnDifferentVolumes(source, destination))
            {
                // Never fall back for permissions, collisions, or other IO failures. CopyCore
                // refuses links and existing targets and propagates incomplete-copy failures.
                // The source must remain untouched until the entire copy has succeeded.
                _copyCore(source, destination, false);
                Directory.Delete(source, recursive: true);
            }
        }
        finally
        {
            PathSafety.ClearCanonicalCache();
        }
    });

    private static bool AreOnDifferentVolumes(string source, string destination)
    {
        var volumes = new VolumeLocator();
        return volumes.VolumeOf(source) is { } from && Path.GetDirectoryName(destination) is { } parent
            && volumes.VolumeOf(parent) is { } to && !PathSafety.Comparer.Equals(from, to);
    }

    private static bool IsCrossDeviceMove(IOException error)
    {
        // .NET 8 Unix IO exceptions preserve raw errno (EXDEV=18 on macOS/Linux).
        // Windows preserves HRESULT_FROM_WIN32(ERROR_NOT_SAME_DEVICE=17).
        // Unknown platforms fail closed: no destructive, blanket IOException fallback.
        return OperatingSystem.IsWindows() ? error.HResult == unchecked((int)0x80070011)
            : (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()) && error.HResult == 18;
    }

    public async Task<string?> MoveToTrashAsync(string path)
    {
        try
        {
            path = PathSafety.FullPath(path);
            PathSafety.EnsureNotRoot(path);
            if (!File.Exists(path) && !Directory.Exists(path))
                throw new FileNotFoundException("The selected item no longer exists.", path);

            if (OperatingSystem.IsWindows())
            {
                await Task.Run(() =>
                {
                    if ((File.GetAttributes(path) & FileAttributes.Directory) != 0)
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    else
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                });
                return null;
            }

            if (OperatingSystem.IsMacOS())
                return await Task.Run(() =>
                {
                    var trashed = MoveToMacTrash(path);
                    _trash?.Record(path, trashed);
                    return trashed;
                });

            throw new PlatformNotSupportedException("Moving items to the system trash is not supported on this platform.");
        }
        finally
        {
            PathSafety.ClearCanonicalCache();
        }
    }

    private static string MoveToMacTrash(string path)
    {
        const string Foundation = "/System/Library/Frameworks/Foundation.framework/Foundation";
        var foundation = NativeLibrary.Load(Foundation);
        var pool = IntPtr.Zero;
        var nativePath = IntPtr.Zero;
        try
        {
            var poolClass = GetClass("NSAutoreleasePool");
            pool = Send(Send(poolClass, Selector("alloc")), Selector("init"));
            var pathClass = GetClass("NSString");
            var pathBytes = Encoding.UTF8.GetBytes(path + "\0");
            var pathPointer = Marshal.AllocHGlobal(pathBytes.Length);
            try
            {
                Marshal.Copy(pathBytes, 0, pathPointer, pathBytes.Length);
                nativePath = Send(Send(pathClass, Selector("alloc")),
                    Selector("initWithUTF8String:"), pathPointer);
            }
            finally { Marshal.FreeHGlobal(pathPointer); }

            var url = Send(GetClass("NSURL"), Selector("fileURLWithPath:"), nativePath);
            var fileManager = Send(GetClass("NSFileManager"), Selector("defaultManager"));
            var destination = IntPtr.Zero;
            var error = IntPtr.Zero;
            var succeeded = SendBool(fileManager, Selector("trashItemAtURL:resultingItemURL:error:"),
                url, ref destination, ref error);
            if (succeeded == 0)
            {
                var description = error == IntPtr.Zero ? null
                    : Marshal.PtrToStringUTF8(Send(Send(error, Selector("localizedDescription")), Selector("UTF8String")));
                throw new IOException($"Unable to move item to Trash: {description ?? "macOS did not provide an error."}");
            }

            var nativeResultPath = Send(destination, Selector("path"));
            var resultPointer = Send(nativeResultPath, Selector("UTF8String"));
            return Marshal.PtrToStringUTF8(resultPointer)
                ?? throw new IOException("macOS moved the item to Trash but did not return its new path.");
        }
        finally
        {
            if (nativePath != IntPtr.Zero) Send(nativePath, Selector("release"));
            if (pool != IntPtr.Zero) Send(pool, Selector("drain"));
            NativeLibrary.Free(foundation);
        }
    }

    private static IntPtr GetClass(string name) => ObjCGetClass(name);
    private static IntPtr Selector(string name) => ObjCSelector(name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass")]
    private static extern IntPtr ObjCGetClass([MarshalAs(UnmanagedType.LPStr)] string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")]
    private static extern IntPtr ObjCSelector([MarshalAs(UnmanagedType.LPStr)] string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern byte SendBool(IntPtr receiver, IntPtr selector, IntPtr firstArgument,
        ref IntPtr secondArgument, ref IntPtr thirdArgument);

    public Task DeleteAsync(string path, bool permanently = false) => Task.Run(() =>
    {
        try
        {
            if (!permanently) throw new NotSupportedException("Trash is unavailable; permanent deletion requires confirmation.");
            path = PathSafety.FullPath(path);
            PathSafety.EnsureNotRoot(path);
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.Directory) != 0)
                Directory.Delete(path, (attributes & FileAttributes.ReparsePoint) == 0);
            else File.Delete(path);
        }
        finally
        {
            PathSafety.ClearCanonicalCache();
        }
    });

    public Task CreateFileAsync(string path) => Task.Run(() =>
    {
        path = PathSafety.FullPath(path);
        using var _ = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
    });

    public Task RenameAsync(string path, string newName)
    {
        path = PathSafety.FullPath(path);
        PathSafety.EnsureNotRoot(path);
        PathSafety.ValidateName(newName);
        var destination = Path.Combine(Path.GetDirectoryName(path)!, newName);
        if (string.Equals(path, destination, StringComparison.Ordinal)) return Task.CompletedTask;
        // A rename stays in one parent, so it cannot descend into the source. Let the filesystem
        // decide case-only renames rather than treating every Unix volume as case-insensitive.
        return Task.Run(() =>
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.Directory) != 0) Directory.Move(path, destination);
                else File.Move(path, destination);
            }
            finally
            {
                PathSafety.ClearCanonicalCache();
            }
        });
    }

    public Task CreateFolderAsync(string parentPath, string folderName) => Task.Run(() =>
    {
        try
        {
            var parent = PathSafety.FullPath(parentPath);
            PathSafety.ValidateName(folderName);
            if (!Directory.Exists(parent)) throw new DirectoryNotFoundException(parent);
            var destination = Path.Combine(parent, folderName);
            if (Directory.Exists(destination) || File.Exists(destination)) throw new IOException("An item with that name already exists.");
            Directory.CreateDirectory(destination);
        }
        finally
        {
            PathSafety.ClearCanonicalCache();
        }
    });

    public Task<bool> ExistsAsync(string path) => Task.Run(() => File.Exists(path) || Directory.Exists(path));
    public Task<bool> IsDirectoryAsync(string path) => Task.Run(() => Directory.Exists(path));
    public Task<bool> IsFileAsync(string path) => Task.Run(() => File.Exists(path));
    public Task<object> GetFileSystemObjectAsync(string path) => Task.Run<object>(() =>
    {
        path = PathSafety.FullPath(path);
        return (File.GetAttributes(path) & FileAttributes.Directory) != 0 ? (object)new DirectoryItem(path) : new FileItem(path);
    });
    public string? GetParentPath(string path) => string.IsNullOrWhiteSpace(path) ? null : Directory.GetParent(PathSafety.FullPath(path))?.FullName;
}

/// <summary>Comparison follows the host, resolving links and existing spelling before ancestry checks.</summary>
internal static class PathSafety
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> s_canonicalCache = new(Comparer);

    public static void ClearCanonicalCache() => s_canonicalCache.Clear();

    public static StringComparer Comparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    public static string FullPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Path cannot be empty.", nameof(path));
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }
    public static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || name.Contains('/') || name.Contains('\\') || Path.IsPathRooted(name))
            throw new ArgumentException("Name must be a single valid path segment.", nameof(name));
        if (OperatingSystem.IsWindows())
        {
            var stem = name.Split('.')[0].ToUpperInvariant();
            if (name.EndsWith(' ') || name.EndsWith('.') || stem is "CON" or "PRN" or "AUX" or "NUL"
                || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
                    && stem[3] is >= '1' and <= '9'))
                throw new ArgumentException("That name is reserved by Windows.", nameof(name));
        }
    }
    public static void EnsureNotRoot(string path)
    {
        if (Comparer.Equals(FullPath(path), Path.GetPathRoot(FullPath(path)))) throw new IOException("Operations on a filesystem root are not allowed.");
    }
    public static string Canonical(string path)
    {
        var full = FullPath(path);
        if (s_canonicalCache.TryGetValue(full, out var cached))
            return cached;

        var root = Path.GetPathRoot(full)!;
        var current = root;
        foreach (var segment in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            var next = Path.Combine(current, segment);
            if (File.Exists(next) || Directory.Exists(next))
            {
                // On case-insensitive volumes recover actual spelling without assuming all macOS volumes ignore case.
                try
                {
                    var matches = Directory.EnumerateFileSystemEntries(current, segment,
                        new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).ToArray();
                    var exact = matches.FirstOrDefault(x => Comparer.Equals(Path.GetFileName(x), segment))
                        ?? matches.FirstOrDefault(x => string.Equals(Path.GetFileName(x), segment, StringComparison.OrdinalIgnoreCase));
                    next = exact ?? next;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    // Ancestor directories may allow traversal (+x) without listing (+r).
                }
                FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) next = info.ResolveLinkTarget(true)?.FullName ?? throw new IOException("Cannot resolve symbolic link.");
            }
            current = next;
        }
        var result = FullPath(current);
        if (s_canonicalCache.Count > 4096) s_canonicalCache.Clear();
        s_canonicalCache[full] = result;
        return result;
    }
    public static bool IsWithin(string path, string parent)
    {
        path = Canonical(path);
        parent = Canonical(parent);
        return Comparer.Equals(path, parent) || path.StartsWith(Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
    public static void EnsureOutside(string source, string destination)
    {
        if (IsWithin(destination, source)) throw new IOException("Destination cannot be the source or one of its descendants.");
    }
}
