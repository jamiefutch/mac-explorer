using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MacExplorer.Services;

public sealed class ArchiveService : IArchiveService
{
    private readonly IArchiveProcessRunner _runner;

    private readonly Func<string?> _findExecutable;

    public ArchiveService(IArchiveProcessRunner? runner = null) : this(runner, FindExecutable) { }

    internal ArchiveService(IArchiveProcessRunner? runner, Func<string?> findExecutable)
    {
        _findExecutable = findExecutable;
        _runner = runner ?? new ArchiveProcessRunner();
        DetectExecutable();
    }

    public string? ExecutablePath { get; private set; }
    public bool IsAvailable => ExecutablePath is not null;
    public string? DetectionMessage { get; private set; }

    private bool UsesBuiltInZip(string archive) => !IsAvailable && ArchiveFormats.IsZip(archive);

    private void DetectExecutable()
    {
        ExecutablePath = _findExecutable();
        DetectionMessage = IsAvailable ? null : "7-Zip is not installed or not available on PATH.";
    }

    private static string? FindExecutable()
    {
        foreach (var candidate in new[]
                 {
                     "7zz", "7z",
                     "/opt/homebrew/bin/7zz", "/opt/homebrew/bin/7z",
                     "/usr/local/bin/7zz", "/usr/local/bin/7z"
                 })
        {
            var resolved = Path.IsPathRooted(candidate) ? (File.Exists(candidate) ? candidate : null) : ResolveFromPath(candidate);
            if (resolved is not null) return resolved;
        }
        return null;
    }

    private static string? ResolveFromPath(string name)
    {
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory, name);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    public async Task<ArchiveInfo> ListAsync(string archivePath, CancellationToken cancellationToken = default,
        ArchivePassword? password = null)
    {
        var fullArchive = PathSafety.FullPath(archivePath);
        RequireAvailable(fullArchive);
        RequireExistingFile(fullArchive);
        var entries = await WithContentsAsync(fullArchive, contents => ListCoreAsync(contents, password, cancellationToken), null, cancellationToken);
        if (entries.Count == 0) throw new InvalidOperationException("The archive is empty or could not be parsed.");
        return new ArchiveInfo(fullArchive, entries);
    }

    private async Task<IReadOnlyList<ArchiveEntry>> ListCoreAsync(string archive, ArchivePassword? password, CancellationToken cancellationToken)
    {
        if (UsesBuiltInZip(archive)) return await Task.Run(() => ZipArchiveTool.List(archive, cancellationToken), cancellationToken);
        var result = await RunAsync(["l", "-slt", "--", archive], null, password, cancellationToken);
        ThrowForFailure("Could not read archive", result);
        return ParseListing(result.StandardOutput);
    }

    private async Task<TResult> WithContentsAsync<TResult>(string archive, Func<string, Task<TResult>> action, IProgress<string>? output,
        CancellationToken cancellationToken)
    {
        if (!ArchiveFormats.IsCompressedTar(archive)) return await action(archive);
        var folder = Directory.CreateTempSubdirectory("MacExplorer-archive-").FullName;
        try
        {
            var result = await _runner.RunAsync(ExecutablePath!, new[] { "x", "-y", "-bsp1", "-tgzip", $"-o{folder}", "--", archive }, output, cancellationToken);
            ThrowForFailure("Could not read archive", result);
            var contents = Directory.GetFiles(folder);
            if (contents.Length != 1) throw new InvalidOperationException("The archive is empty or could not be read.");
            return await action(contents[0]);
        }
        finally
        {
            try { Directory.Delete(folder, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Serilog.Log.Warning(ex, "Unable to delete the temporary folder {Folder}", folder);
            }
        }
    }

    public async Task<ArchiveExtraction> ExtractAsync(string archivePath, IReadOnlyList<string>? entryPaths, string destination,
        ArchiveConflictResolver? resolveConflicts, IProgress<ArchiveProgress>? progress = null, CancellationToken cancellationToken = default,
        ArchivePassword? password = null)
    {
        var fullArchive = PathSafety.FullPath(archivePath);
        RequireAvailable(fullArchive);
        var fullDestination = PathSafety.FullPath(destination);
        RequireExistingFile(fullArchive);
        ValidateEntryPaths(entryPaths);
        Directory.CreateDirectory(fullDestination);

        var split = ArchiveFormats.IsCompressedTar(fullArchive) ? 50 : 0;
        var unpacking = progress is null ? null : new SevenZipProgress(progress, "Reading", 0, split);
        var output = progress is null ? null : new SevenZipProgress(progress, "Extracting", split);
        var extraction = await WithContentsAsync(fullArchive, async contents =>
        {
            var entries = await ListCoreAsync(contents, password, cancellationToken);
            var files = FilesToExtract(entries, entryPaths);
            if (!UsesBuiltInZip(contents)) await VerifyPasswordAsync(contents, entries, entryPaths, password, cancellationToken);
            var existing = files.Where(file => ArchivePaths.IsTaken(Path.Combine(fullDestination, file))).ToArray();
            var action = existing.Length > 0 && resolveConflicts is not null
                ? await resolveConflicts(existing, cancellationToken) : PasteConflictAction.Skip;
            cancellationToken.ThrowIfCancellationRequested();
            if (action == PasteConflictAction.Cancel) throw new OperationCanceledException("Extraction cancelled");
            if (UsesBuiltInZip(contents))
                return await Task.Run(() => ZipArchiveTool.Extract(contents, entryPaths, fullDestination, action, progress, cancellationToken), cancellationToken);
            var mode = action switch
            {
                PasteConflictAction.Replace => "-aoa",
                PasteConflictAction.KeepBoth => "-aou",
                _ => "-aos"
            };
            var started = DateTime.UtcNow;
            ArchiveProcessResult result;
            try
            {
                result = await _runner.RunAsync(ExecutablePath!,
                    ["x", mode, "-bsp1", $"-o{fullDestination}", "-spd", "--", contents, .. entryPaths ?? []], output, cancellationToken, password?.Value);
            }
            catch (OperationCanceledException)
            {
                DeleteUnfinishedFiles(entries, entryPaths, fullDestination, started);
                throw;
            }
            ThrowForFailure("Could not extract archive", result);
            var skipped = action == PasteConflictAction.Skip ? existing.Length : 0;
            return new ArchiveExtraction(files.Count - skipped, skipped);
        }, unpacking, cancellationToken);
        return extraction;
    }

    /// <summary>Asks until the password is right.</summary>
    private async Task<ArchiveProcessResult> RunAsync(IReadOnlyList<string> arguments, IProgress<string>? output, ArchivePassword? password,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            var result = await _runner.RunAsync(ExecutablePath!, arguments, output, cancellationToken, password?.Value);
            var needsPassword = result.ExitCode != 0 && (password?.Value is null
                ? result.StandardOutput.Contains("Enter password", StringComparison.Ordinal)
                : result.StandardError.Contains("Wrong password", StringComparison.Ordinal));
            if (!needsPassword) return result;
            if (password is null) throw new InvalidOperationException("The archive has a password.");
            await password.AskAsync(cancellationToken);
        }
    }

    /// <summary>With a wrong password, 7-Zip would replace files with empty ones. So one entry is tested before anything is written.</summary>
    private async Task VerifyPasswordAsync(string archive, IReadOnlyList<ArchiveEntry> entries, IReadOnlyList<string>? selected,
        ArchivePassword? password, CancellationToken cancellationToken)
    {
        if (password is { IsVerified: true }) return;
        var smallest = entries.Where(entry => entry is { IsEncrypted: true, IsDirectory: false, Size: > 0 } && ArchivePaths.IsSelected(entry.Path, selected))
            .MinBy(entry => entry.Size);
        if (smallest is null) return;
        var result = await RunAsync(["t", "-spd", "--", archive, smallest.Path], null, password, cancellationToken);
        ThrowForFailure("Could not extract archive", result);
        if (password is not null) password.IsVerified = true;
    }

    /// <summary>7-Zip leaves the file it was writing. It is new and shorter than the entry; an older file is never touched.</summary>
    private static void DeleteUnfinishedFiles(IReadOnlyList<ArchiveEntry> entries, IReadOnlyList<string>? selected, string destination, DateTime started)
    {
        foreach (var entry in entries.Where(entry => !entry.IsDirectory && entry.Size > 0 && ArchivePaths.IsSelected(entry.Path, selected)))
        {
            try
            {
                var file = new FileInfo(Path.Combine(destination, ArchivePaths.Relative(entry.Path)));
                if (file.Exists && file.LinkTarget is null && file.Length < entry.Size && file.CreationTimeUtc >= started) file.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Serilog.Log.Warning(ex, "Unable to delete an unfinished file of {Entry}", entry.Path);
            }
        }
    }

    /// <summary>Runs a change and removes what an interrupted 7-Zip may leave next to the archive.</summary>
    private async Task<ArchiveProcessResult> ChangeAsync(string archive, IReadOnlyList<string> arguments, string verb,
        IProgress<ArchiveProgress>? progress, ArchivePassword? password, CancellationToken cancellationToken)
    {
        var before = Leftovers(archive).ToHashSet(StringComparer.Ordinal);
        try
        {
            return await RunAsync(arguments, progress is null ? null : new SevenZipProgress(progress, verb), password, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            foreach (var file in Leftovers(archive).Where(file => !before.Contains(file)))
            {
                try { File.Delete(file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Serilog.Log.Warning(ex, "Unable to delete the unfinished archive {File}", file);
                }
            }
            throw;
        }
    }

    private static string[] Leftovers(string archive)
    {
        var name = Path.GetFileName(archive);
        return Directory.EnumerateFiles(Path.GetDirectoryName(archive)!)
            .Where(file => Path.GetFileName(file) is var other && (other == name || other.StartsWith(name + ".tmp", StringComparison.Ordinal))).ToArray();
    }

    private static IReadOnlyList<string> FilesToExtract(IReadOnlyList<ArchiveEntry> entries, IReadOnlyList<string>? selected) =>
        entries.Where(entry => !entry.IsDirectory && ArchivePaths.IsSelected(entry.Path, selected))
            .Select(entry => ArchivePaths.Relative(entry.Path))
            .Where(path => path.Length > 0).Distinct(StringComparer.Ordinal).ToArray();

    public Task CreateAsync(string archivePath, IReadOnlyList<string> sourcePaths, ArchiveFormat format,
        IProgress<ArchiveProgress>? progress = null, CancellationToken cancellationToken = default) =>
        AddCoreAsync(archivePath, sourcePaths, format, progress, null, cancellationToken);

    public Task AddAsync(string archivePath, IReadOnlyList<string> sourcePaths,
        IProgress<ArchiveProgress>? progress = null, CancellationToken cancellationToken = default, ArchivePassword? password = null)
    {
        RequireEditable(archivePath);
        return AddCoreAsync(archivePath, sourcePaths, null, progress, password, cancellationToken);
    }

    public async Task DeleteAsync(string archivePath, IReadOnlyList<string> entryPaths,
        IProgress<ArchiveProgress>? progress = null, CancellationToken cancellationToken = default, ArchivePassword? password = null)
    {
        RequireAvailable(archivePath);
        RequireEditable(archivePath);
        var fullArchive = PathSafety.FullPath(archivePath);
        RequireExistingFile(fullArchive);
        ValidateEntryPaths(entryPaths);
        if (UsesBuiltInZip(fullArchive))
        {
            await Task.Run(() => ZipArchiveTool.Delete(fullArchive, entryPaths, progress, cancellationToken), cancellationToken);
            return;
        }
        var arguments = new List<string> { "d", "-y", "-bsp1", "--", fullArchive };
        arguments.AddRange(entryPaths);
        var result = await ChangeAsync(fullArchive, arguments, "Keeping", progress, password, cancellationToken);
        ThrowForFailure("Could not delete archive entries", result);
    }

    private async Task AddCoreAsync(string archivePath, IReadOnlyList<string> sourcePaths, ArchiveFormat? format,
        IProgress<ArchiveProgress>? progress, ArchivePassword? password, CancellationToken cancellationToken)
    {
        if (sourcePaths.Count == 0) throw new ArgumentException("Select at least one file or folder.", nameof(sourcePaths));
        var fullArchive = PathSafety.FullPath(archivePath);
        var parent = Path.GetDirectoryName(fullArchive);
        if (parent is null) throw new InvalidOperationException("The archive destination must have a parent folder.");
        Directory.CreateDirectory(parent);

        var target = format switch
        {
            ArchiveFormat.SevenZip => Path.ChangeExtension(fullArchive, ".7z"),
            ArchiveFormat.Zip => Path.ChangeExtension(fullArchive, ".zip"),
            _ => fullArchive
        };

        RequireAvailable(target);
        var sources = sourcePaths.Select(PathSafety.FullPath).ToArray();
        if (UsesBuiltInZip(target))
        {
            await Task.Run(() => ZipArchiveTool.Add(target, sources, progress, cancellationToken), cancellationToken);
            return;
        }
        var arguments = new List<string> { "a", "-y", "-bsp1", $"-t{(target.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? "zip" : "7z")}", "--", target };
        arguments.AddRange(sources);

        var result = await ChangeAsync(target, arguments, "Adding", progress, password, cancellationToken);
        ThrowForFailure(format is null ? "Could not update archive" : "Could not create archive", result);
    }

    public async Task<ArchiveInstallResult> InstallAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var brew = FindBrew();
        if (brew is null)
            return new ArchiveInstallResult(false, "Homebrew was not found. Install it from https://brew.sh, then run: brew install sevenzip");

        progress?.Report("Installing 7-Zip with Homebrew…");
        var result = await _runner.RunAsync(brew, new[] { "install", "sevenzip" }, progress, cancellationToken);
        if (result.ExitCode != 0)
            return new ArchiveInstallResult(false, $"Homebrew could not install 7-Zip: {FirstError(result)}");

        DetectExecutable();
        return IsAvailable
            ? new ArchiveInstallResult(true, "7-Zip installed successfully.")
            : new ArchiveInstallResult(false, "Homebrew completed, but 7-Zip was not found. Open a new terminal or add 7-Zip to PATH.");
    }

    private static string? FindBrew()
    {
        foreach (var candidate in new[] { "/opt/homebrew/bin/brew", "/usr/local/bin/brew" })
            if (File.Exists(candidate)) return candidate;
        return ResolveFromPath("brew");
    }

    private void RequireAvailable(string archive)
    {
        if (!IsAvailable && !ArchiveFormats.IsZip(archive))
            throw new ArchiveToolRequiredException(DetectionMessage ?? "7-Zip is not available.");
    }

    private static void RequireEditable(string path)
    {
        if (!ArchiveFormats.CanEdit(path)) throw new NotSupportedException("Only .7z and .zip archives can be changed.");
    }

    private static void RequireExistingFile(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("The archive no longer exists.", path);
    }

    private static void ValidateEntryPaths(IReadOnlyList<string>? entryPaths)
    {
        if (entryPaths is null) return;
        foreach (var entryPath in entryPaths)
        {
            var normalized = entryPath.Replace('\\', '/').TrimStart('/');
            if (normalized.Length == 0 || normalized.Contains("../", StringComparison.Ordinal)
                || normalized.Equals("..", StringComparison.Ordinal)
                || normalized.StartsWith("../", StringComparison.Ordinal))
                throw new InvalidOperationException($"Unsafe archive entry: {entryPath}");
        }
    }

    private static void ThrowForFailure(string action, ArchiveProcessResult result)
    {
        if (result.ExitCode == 0) return;
        throw new InvalidOperationException($"{action}: {FirstError(result)} (exit code {result.ExitCode}).");
    }

    private static string FirstError(ArchiveProcessResult result)
    {
        var message = result.StandardError.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(message)) return message.Trim();
        message = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        return string.IsNullOrWhiteSpace(message) ? "Unknown archive tool error" : message.Trim();
    }

    private static IReadOnlyList<ArchiveEntry> ParseListing(string output)
    {
        var entries = new List<ArchiveEntry>();
        output = output.Replace("\r\n", "\n");
        var header = output.IndexOf("\n----------\n", StringComparison.Ordinal);
        if (header >= 0) output = output[(header + 12)..];
        var blocks = output.Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        foreach (var block in blocks)
        {
            string? path = null;
            long size = 0;
            bool encrypted = false;
            bool directory = false;
            string? attributes = null;
            DateTime? modified = null;
            foreach (var line in block.Split('\n'))
            {
                var separator = line.IndexOf('=');
                if (separator < 1) continue;
                var key = line[..separator].Trim();
                var value = line[(separator + 1)..].Trim();
                switch (key)
                {
                    case "Path": path = value; break;
                    case "Size": long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out size); break;
                    case "Encrypted": encrypted = value is "+" or "1" || value.Equals("yes", StringComparison.OrdinalIgnoreCase); break;
                    case "Folder": directory = value == "+" || value == "1"; break;
                    case "Attributes": attributes = value; break;
                    case "Modified":
                        if (DateTime.TryParse(value, CultureInfo.InvariantCulture,
                            DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out var parsed))
                            modified = parsed;
                        break;
                }
            }
            if (!string.IsNullOrWhiteSpace(path))
                entries.Add(new ArchiveEntry(path, size, directory || path.EndsWith('/'), encrypted, modified, attributes));
        }
        return entries;
    }
}
