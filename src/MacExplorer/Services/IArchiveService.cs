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

public sealed record ArchiveExtraction(int Extracted, int Skipped)
{
    public string Message => $"Extracted {Extracted} {(Extracted == 1 ? "file" : "files")}"
        + (Skipped > 0 ? $", skipped {Skipped} that already existed" : string.Empty);
}

public delegate Task<PasteConflictAction> ArchiveConflictResolver(IReadOnlyList<string> existing, CancellationToken cancellationToken);

public interface IArchiveService
{
    string? ExecutablePath { get; }
    bool IsAvailable { get; }
    string? DetectionMessage { get; }
    Task<ArchiveInfo> ListAsync(string archivePath, CancellationToken cancellationToken = default,
        ArchivePassword? password = null);
    Task<ArchiveExtraction> ExtractAsync(string archivePath, IReadOnlyList<string>? entryPaths, string destination,
        ArchiveConflictResolver? resolveConflicts, IProgress<ArchiveProgress>? progress = null, CancellationToken cancellationToken = default,
        ArchivePassword? password = null);
    Task CreateAsync(string archivePath, IReadOnlyList<string> sourcePaths, ArchiveFormat format,
        IProgress<ArchiveProgress>? progress = null, CancellationToken cancellationToken = default);
    Task AddAsync(string archivePath, IReadOnlyList<string> sourcePaths,
        IProgress<ArchiveProgress>? progress = null, CancellationToken cancellationToken = default,
        ArchivePassword? password = null);
    Task DeleteAsync(string archivePath, IReadOnlyList<string> entryPaths,
        IProgress<ArchiveProgress>? progress = null, CancellationToken cancellationToken = default,
        ArchivePassword? password = null);
    Task<ArchiveInstallResult> InstallAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default);
}

public sealed record ArchiveInstallResult(bool Success, string Message);
