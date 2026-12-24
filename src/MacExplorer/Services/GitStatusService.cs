using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MacExplorer.Services;

public enum GitFileStatus { None, Ignored, Untracked, Added, Modified, Conflicted }

/// <param name="Items">Status by full path of the items directly inside the folder.</param>
public sealed record GitFolderStatus(string Branch, IReadOnlyDictionary<string, GitFileStatus> Items);

public interface IGitStatusService
{
    /// <summary>Null when the folder is not in a repository or Git is unavailable.</summary>
    Task<GitFolderStatus?> GetStatusAsync(string folder, CancellationToken cancellationToken);
}

public sealed class GitStatusService : IGitStatusService
{
    // /usr/bin/git on a Mac without developer tools only opens an installer prompt, so it is never used.
    private static readonly string[] s_macCandidates =
    {
        "/opt/homebrew/bin/git", "/usr/local/bin/git", "/Library/Developer/CommandLineTools/usr/bin/git",
        "/Applications/Xcode.app/Contents/Developer/usr/bin/git"
    };
    private static readonly string? s_git = OperatingSystem.IsMacOS() ? s_macCandidates.FirstOrDefault(File.Exists) : "git";

    public async Task<GitFolderStatus?> GetStatusAsync(string folder, CancellationToken cancellationToken)
    {
        if (s_git is null || await Task.Run(() => FindRoot(folder), cancellationToken) is not { } root) return null;
        var info = new ProcessStartInfo(s_git)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, WorkingDirectory = root
        };
        // Reading status must not take locks, and must not start a monitor named by the repository's own configuration.
        info.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        foreach (var argument in new[] { "-c", "core.fsmonitor=false", "status", "--porcelain=v1", "-z", "--branch",
            "--untracked-files=normal", "--ignored=matching", "--ignore-submodules=all", "--", folder })
            info.ArgumentList.Add(argument);
        Process process;
        try { process = Process.Start(info)!; }
        catch (System.ComponentModel.Win32Exception) { return null; }
        using (process)
        {
            try
            {
                var errors = process.StandardError.ReadToEndAsync(cancellationToken);
                var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
                await errors;
                await process.WaitForExitAsync(cancellationToken);
                return process.ExitCode == 0 ? Parse(output, root, folder) : null;
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                throw;
            }
        }
    }

    internal static string? FindRoot(string folder)
    {
        for (var current = folder; current is not null; current = Path.GetDirectoryName(current))
            if (Path.Exists(Path.Combine(current, ".git"))) return current;
        return null;
    }

    internal static GitFolderStatus Parse(string output, string root, string folder)
    {
        var items = new Dictionary<string, GitFileStatus>(PathSafety.Comparer);
        var branch = string.Empty;
        var fields = output.Split('\0');
        for (var i = 0; i < fields.Length; i++)
        {
            var field = fields[i];
            if (field.Length < 4) continue;
            var (x, y) = (field[0], field[1]);
            if (field.StartsWith("## ", StringComparison.Ordinal))
            {
                branch = field[3..];
                const string Unborn = "No commits yet on ";
                if (branch.StartsWith(Unborn, StringComparison.Ordinal)) branch = branch[Unborn.Length..];
                if (branch.StartsWith("HEAD (", StringComparison.Ordinal)) branch = "detached HEAD";
                else if (branch.IndexOf("...", StringComparison.Ordinal) is > 0 and var end) branch = branch[..end];
                continue;
            }
            // A rename or copy is followed by its original path.
            if (x is 'R' or 'C' || y is 'R' or 'C') i++;
            var status = (x, y) switch
            {
                ('!', _) => GitFileStatus.Ignored, ('?', _) => GitFileStatus.Untracked,
                ('U', _) or (_, 'U') or ('A', 'A') or ('D', 'D') => GitFileStatus.Conflicted,
                ('A', _) => GitFileStatus.Added, _ => GitFileStatus.Modified
            };
            var relative = Path.GetRelativePath(folder, Path.Combine(root, field[3..].TrimEnd('/')));
            // The whole folder being untracked or ignored covers everything in it.
            var isInside = relative.Contains(Path.DirectorySeparatorChar);
            if (relative == "." || relative.StartsWith("..", StringComparison.Ordinal)) { items[folder] = status; continue; }
            var child = Path.Combine(folder, relative.Split(Path.DirectorySeparatorChar)[0]);
            // Ignored files do not make their folder interesting; any other change shows it as modified.
            if (isInside && status == GitFileStatus.Ignored) continue;
            if (isInside && status != GitFileStatus.Conflicted) status = GitFileStatus.Modified;
            items[child] = items.TryGetValue(child, out var existing) && existing > status ? existing : status;
        }
        return new GitFolderStatus(branch, items);
    }
}
