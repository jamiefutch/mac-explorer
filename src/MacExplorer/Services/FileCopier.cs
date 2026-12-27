using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace MacExplorer.Services;

/// <summary>Bytes and files copied since the last report.</summary>
public readonly record struct TransferProgress(long Bytes, int Files);

/// <summary>Copies files and folder trees. A large file gets its name only when it is complete.</summary>
internal sealed class FileCopier(Func<string, string, int> copyFolderAttributes, Func<string, string, bool>? cloneFile = null)
{
    private const int BlockSize = 1024 * 1024;
    private const long LargeFile = 4 * BlockSize;
    private readonly Func<string, string, bool> _cloneFile = cloneFile ?? CloneFile;

    public void Copy(string source, string destination, bool overwrite, IProgress<TransferProgress>? progress, CancellationToken cancellationToken) =>
        CopyTree(source, destination, new Job(source, destination, overwrite, progress, cancellationToken));

    /// <summary>Copies a folder that is moved to another drive. Cancelling removes the copy, because the source is still complete.</summary>
    public void CopyForMove(string source, string destination, IProgress<TransferProgress>? progress, CancellationToken cancellationToken)
    {
        var job = new Job(source, destination, false, progress, cancellationToken);
        try { CopyTree(source, destination, job); }
        catch (OperationCanceledException) when (job.CreatedFolders.Count > 0)
        {
            try
            {
                FolderProtection.MakeTreeRemovable(destination);
                RemoveCopies(source, destination);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Serilog.Log.Warning(ex, "Unable to remove the cancelled copy {Destination}", destination);
            }
            throw;
        }
    }

    public void MoveFile(string source, string destination, IProgress<TransferProgress>? progress, CancellationToken cancellationToken)
    {
        CopyFile(new FileInfo(source), destination, new Job(source, destination, false, progress, cancellationToken));
        try { File.Delete(source); }
        catch
        {
            File.Delete(destination);
            throw;
        }
    }

    private void CopyTree(string source, string destination, Job job)
    {
        try { CopyItem(source, destination, job); }
        catch
        {
            foreach (var folder in job.CreatedFolders)
                if (Directory.Exists(folder)) FolderProtection.TrySetMode(folder, FolderMetadata.OwnerOnly);
            throw;
        }
    }

    private void CopyItem(string source, string destination, Job job)
    {
        job.CancellationToken.ThrowIfCancellationRequested();
        FileSystemInfo info = Directory.Exists(source) ? new DirectoryInfo(source) : new FileInfo(source);
        var attributes = info.Attributes;
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            var target = info.LinkTarget;
            if (string.IsNullOrEmpty(target))
                throw new IOException($"Cannot resolve link target for symbolic link: {source}");

            if (Path.Exists(destination) || File.Exists(destination) || Directory.Exists(destination))
            {
                if (!job.Overwrite)
                    throw new IOException($"Destination already exists: {destination}");
                DeleteExistingDestination(destination);
            }

            if ((attributes & FileAttributes.Directory) != 0)
                Directory.CreateSymbolicLink(destination, target);
            else
                File.CreateSymbolicLink(destination, target);
            return;
        }

        if (info is FileInfo file)
        {
            CopyFile(file, destination, job);
            return;
        }

        if (!job.Overwrite && (Directory.Exists(destination) || File.Exists(destination)))
            throw new IOException($"Destination already exists: {destination}");

        var created = !Directory.Exists(destination);
        if (created)
        {
            FolderMetadata.CreateOwnerOnly(destination);
            job.CreatedFolders.Add(destination);
        }
        var folder = new DirectoryInfo(source);
        var companions = new AttributeCompanions(source);
        foreach (var item in folder.EnumerateFiles().Where(entry => !companions.Contains(entry)).Concat<FileSystemInfo>(folder.EnumerateDirectories()))
            CopyItem(item.FullName, Path.Combine(destination, item.Name), job);
        if (!created) return;
        try { FolderMetadata.Copy(source, destination, copyFolderAttributes); }
        catch (IOException ex) when (Directory.Exists(job.Source) && Directory.Exists(job.Destination)
            && (!Directory.Exists(source) || !Directory.Exists(destination)))
        {
            Serilog.Log.Information(ex, "Folder {Source} or its copy was moved or removed during the copy", source);
        }
    }

    private void CopyFile(FileInfo source, string destination, Job job)
    {
        var length = source.Length;
        if (File.Exists(destination))
        {
            if (!job.Overwrite) throw new IOException($"Destination already exists: {destination}");
            var staged = StagedName(destination);
            if (TryClone(source.FullName, staged)) Rename(staged, destination, true);
            else CopyData(source, destination, length, job);
        }
        else if (!TryClone(source.FullName, destination))
        {
            CopyData(source, destination, length, job);
        }
        else job.Progress?.Report(new TransferProgress(length, 0));
        job.Progress?.Report(new TransferProgress(0, 1));
    }

    private static void CopyData(FileInfo source, string destination, long length, Job job)
    {
        if (length < LargeFile)
        {
            File.Copy(source.FullName, destination, job.Overwrite);
            job.Progress?.Report(new TransferProgress(length, 0));
            return;
        }
        var staged = StagedName(destination);
        try
        {
            CopyBlocks(source.FullName, staged, job);
            job.CancellationToken.ThrowIfCancellationRequested();
        }
        catch
        {
            TryDelete(staged);
            throw;
        }
        Rename(staged, destination, job.Overwrite);
        FolderMetadata.CopyFile(source.FullName, destination);
    }

    private static void CopyBlocks(string source, string staged, Job job)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, BufferSize = 0 };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 0, FileOptions.SequentialScan);
        using var output = new FileStream(staged, options);
        var block = new byte[BlockSize];
        while (true)
        {
            job.CancellationToken.ThrowIfCancellationRequested();
            var count = input.Read(block);
            if (count == 0) return;
            output.Write(block, 0, count);
            job.Progress?.Report(new TransferProgress(count, 0));
        }
    }

    private static string StagedName(string destination) =>
        Path.Combine(Path.GetDirectoryName(destination)!, ".macexplorer-" + Guid.NewGuid().ToString("N"));

    private static void Rename(string staged, string destination, bool overwrite)
    {
        try { File.Move(staged, destination, overwrite); }
        catch
        {
            TryDelete(staged);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Serilog.Log.Warning(ex, "Unable to remove the incomplete file {Path}", path);
        }
    }

    private static void RemoveCopies(string source, string destination)
    {
        foreach (var item in new DirectoryInfo(source).EnumerateFileSystemInfos())
        {
            var copy = Path.Combine(destination, item.Name);
            if (item is DirectoryInfo { LinkTarget: null })
            {
                if (Directory.Exists(copy)) RemoveCopies(item.FullName, copy);
            }
            else if (item is DirectoryInfo)
            {
                if (Directory.Exists(copy)) Directory.Delete(copy);
            }
            else File.Delete(copy);
        }
        Directory.Delete(destination);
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

    private bool TryClone(string source, string destination)
    {
        try { return _cloneFile(source, destination); }
        catch (Exception ex)
        {
            Serilog.Log.Debug(ex, "Unable to clone {Source}", source);
            return false;
        }
    }

    private static bool CloneFile(string source, string destination) =>
        OperatingSystem.IsMacOS() && CloneFileNative(source, destination, 0) == 0;

    [DllImport("libSystem.B.dylib", EntryPoint = "clonefile", SetLastError = true)]
    private static extern int CloneFileNative(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string src,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string dst,
        uint flags);

    private sealed record Job(string Source, string Destination, bool Overwrite, IProgress<TransferProgress>? Progress, CancellationToken CancellationToken)
    {
        public List<string> CreatedFolders { get; } = [];
    }
}
