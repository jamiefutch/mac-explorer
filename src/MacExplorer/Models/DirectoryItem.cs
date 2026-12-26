using System;
using System.IO;

namespace MacExplorer.Models;

/// <summary>
/// Represents a directory/folder in the file system
/// </summary>
public class DirectoryItem : FileSystemObject
{
    public DirectoryItem(string path) : this(path, new DirectoryInfo(path)) { }

    public DirectoryItem(DirectoryInfo info) : this(info.FullName, info) { }

    private DirectoryItem(string path, DirectoryInfo info)
    {
        Path = path;
        IsFolder = true;
        IsFile = false;
        Type = "Folder";
        Icon = "folder";
        Name = info.Name;
        LoadDirectoryInfo(info);
    }

    public DirectoryItem(string name, string path, DateTime dateModified, DateTime dateCreated, DateTime dateAccessed, FileAttributes attributes)
    {
        Name = name;
        Path = path;
        DateModified = dateModified;
        DateCreated = dateCreated;
        DateAccessed = dateAccessed;
        Attributes = attributes;
        IsFile = false;
        IsFolder = true;
        LoadDirectoryInfo();
    }

    private void LoadDirectoryInfo(DirectoryInfo? listed = null)
    {
        try
        {
            if (string.IsNullOrEmpty(Path))
                return;

            var directoryInfo = listed ?? new DirectoryInfo(Path);
            if (!directoryInfo.Exists)
                return;

            Name = directoryInfo.Name;
            DateModified = directoryInfo.LastWriteTime;
            DateCreated = directoryInfo.CreationTime;
            DateAccessed = directoryInfo.LastAccessTime;
            Attributes = directoryInfo.Attributes;
            IsHidden = (Attributes & FileAttributes.Hidden) == FileAttributes.Hidden || Name.StartsWith('.');
            IsSystem = (Attributes & FileAttributes.System) == FileAttributes.System;

            // Child metadata is deliberately lazy; listing a folder must not enumerate every child folder.
            ChildCount = 0;
            HasSubdirectories = false;
            IsRoot = IsRootDirectory(Path);
            IsPackage = Services.MacPackages.IsPackage(directoryInfo);
            Type = IsPackage ? PackageType(directoryInfo.Extension) : "Folder";
            if (IsPackage) Extension = directoryInfo.Extension.ToLowerInvariant();
            CanPreview = false;
            Icon = IsPackage ? "file_generic" : "folder";
        }
        catch
        {
            // If we can't read directory info, use defaults
            Name = System.IO.Path.GetFileName(Path);
            Type = "Folder";
            CanPreview = false;
            Icon = "folder";
        }
    }

    public static string PackageType(string extension) =>
        extension.Equals(".app", StringComparison.OrdinalIgnoreCase) ? "Application" : "Package";

    public int ChildCount { get; private set; }
    public bool HasSubdirectories { get; private set; }
    public bool IsRoot { get; private set; }

    private bool IsRootDirectory(string path)
    {
        if (string.IsNullOrEmpty(path))
            return false;

        var fullPath = System.IO.Path.GetFullPath(path);
        var normalizedPath = System.IO.Path.TrimEndingDirectorySeparator(fullPath);
        var root = System.IO.Path.GetPathRoot(fullPath);
        return string.Equals(normalizedPath, root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    public string[] GetDirectories()
    {
        try
        {
            return Directory.GetDirectories(Path);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public string[] GetFiles(string? searchPattern = null)
    {
        try
        {
            return string.IsNullOrEmpty(searchPattern)
                ? Directory.GetFiles(Path)
                : Directory.GetFiles(Path, searchPattern);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }
}
