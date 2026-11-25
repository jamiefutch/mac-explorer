using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MacExplorer.Services;

public enum ArchiveFormat
{
    SevenZip,
    Zip
}

public sealed record ArchiveEntry(
    string Path,
    long Size,
    bool IsDirectory,
    bool IsEncrypted,
    DateTime? Modified,
    string? Attributes);

public sealed record ArchiveInfo(string ArchivePath, IReadOnlyList<ArchiveEntry> Entries);

public interface IArchiveService
{
    string? ExecutablePath { get; }
    bool IsAvailable { get; }
    string? DetectionMessage { get; }
    Task<ArchiveInfo> ListAsync(string archivePath, CancellationToken cancellationToken = default);
    Task ExtractAsync(string archivePath, IReadOnlyList<string>? entryPaths, string destination,
        bool overwrite, IProgress<ArchiveProgress>? progress = null, CancellationToken cancellationToken = default);
    Task CreateAsync(string archivePath, IReadOnlyList<string> sourcePaths, ArchiveFormat format,
        IProgress<ArchiveProgress>? progress = null, CancellationToken cancellationToken = default);
    Task AddAsync(string archivePath, IReadOnlyList<string> sourcePaths,
        IProgress<ArchiveProgress>? progress = null, CancellationToken cancellationToken = default);
    Task DeleteAsync(string archivePath, IReadOnlyList<string> entryPaths,
        IProgress<ArchiveProgress>? progress = null, CancellationToken cancellationToken = default);
    Task UpdateAsync(string archivePath, IReadOnlyList<string> sourcePaths,
        IProgress<ArchiveProgress>? progress = null, CancellationToken cancellationToken = default);
    Task<ArchiveInstallResult> InstallAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default);
}

public sealed record ArchiveProgress(int Completed, int Total, string Message);

public sealed record ArchiveInstallResult(bool Success, string Message);
