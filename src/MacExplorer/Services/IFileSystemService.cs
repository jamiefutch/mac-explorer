using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace MacExplorer.Services;

/// <summary>
/// Interface for file system operations
/// </summary>
public interface IFileSystemService
{
    /// <summary>Get file system objects in a directory.</summary>
    /// <param name="path">The directory to enumerate.</param>
    Task<IEnumerable<object>> GetFileSystemObjectsAsync(string path);

    /// <summary>Get file system objects in a directory, with cancellation support.</summary>
    /// <param name="path">The directory to enumerate.</param>
    /// <param name="cancellationToken">A token that cancels enumeration.</param>
    Task<IEnumerable<object>> GetFileSystemObjectsAsync(string path, CancellationToken cancellationToken);

    IEnumerable<FileSystemEntry> EnumerateEntries(string path, CancellationToken cancellationToken);

    /// <summary>
    /// Copy files or directories
    /// </summary>
    Task CopyAsync(string sourcePath, string destinationPath, bool overwrite = false,
        IProgress<TransferProgress>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Move files or directories
    /// </summary>
    Task MoveAsync(string sourcePath, string destinationPath,
        IProgress<TransferProgress>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Move a file or directory to the operating system trash/recycle bin.
    /// </summary>
    Task<string?> MoveToTrashAsync(string path);

    /// <summary>
    /// Delete files or directories permanently. Callers must obtain explicit confirmation.
    /// </summary>
    Task DeleteAsync(string path, bool permanently = false);

    /// <summary>
    /// Rename a file or directory
    /// </summary>
    Task RenameAsync(string path, string newName);

    /// <summary>
    /// Create a new directory
    /// </summary>
    Task CreateFolderAsync(string parentPath, string folderName);

    /// <summary>
    /// Create an empty file; fails if anything already exists at the path
    /// </summary>
    Task CreateFileAsync(string path);

    /// <summary>
    /// Check if a path exists
    /// </summary>
    Task<bool> ExistsAsync(string path);

    /// <summary>
    /// Check if a path is a directory
    /// </summary>
    Task<bool> IsDirectoryAsync(string path);

    /// <summary>
    /// Check if a path is a file
    /// </summary>
    Task<bool> IsFileAsync(string path);

    /// <summary>
    /// Get file system object for a path
    /// </summary>
    Task<object> GetFileSystemObjectAsync(string path);

    /// <summary>
    /// Get parent directory path
    /// </summary>
    string? GetParentPath(string path);
}
