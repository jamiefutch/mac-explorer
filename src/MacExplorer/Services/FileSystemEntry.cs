using System.IO;

namespace MacExplorer.Services;

public readonly record struct FileSystemEntry(string DirectoryPath, string Name, bool IsDirectory, bool IsReparsePoint)
{
    public string Path => System.IO.Path.Combine(DirectoryPath, Name);
}
