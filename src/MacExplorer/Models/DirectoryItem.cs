using System;
using System.IO;

namespace MacExplorer.Models;

/// <summary>
/// Represents a directory/folder in the file system
/// </summary>
public class DirectoryItem : FileSystemObject
{
    public DirectoryItem(string path)
    {
        Path = path;
        IsFolder = true;
        IsFile = false;
        Type = "Folder";
        Icon = "folder";
        Name = new DirectoryInfo(path).Name;
        LoadDirectoryInfo();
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

    private void LoadDirectoryInfo()
    {
        try
        {
            if (string.IsNullOrEmpty(Path))
                return;

            if (!Directory.Exists(Path))
                return;

            var directoryInfo = new DirectoryInfo(Path);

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

    private int CalculateChildCount()
    {
        try
        {
            if (string.IsNullOrEmpty(Path) || !Directory.Exists(Path))
                return 0;

            var files = Directory.GetFiles(Path);
            var directories = Directory.GetDirectories(Path);
            return files.Length + directories.Length;
        }
        catch
        {
            return 0;
        }
    }

    private bool HasSubfolders()
    {
        try
        {
            if (string.IsNullOrEmpty(Path) || !Directory.Exists(Path))
                return false;

            return Directory.GetDirectories(Path).Length > 0;
        }
        catch
        {
            return false;
        }
    }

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
