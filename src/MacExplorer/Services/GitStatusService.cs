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
        // Merely opening a folder must never run a command that a downloaded repository names in its own configuration.
        var filters = await RunAsync(root, Array.Empty<string>(), cancellationToken,
            "config", "--show-scope", "--includes", "--name-only", "-z", "--get-regexp", @"^filter\.");
        var output = filters is null ? null : await RunAsync(root, RepositoryFilters(filters), cancellationToken,
            "status", "--porcelain=v1", "-z", "--branch",
            "--untracked-files=normal", "--ignored=matching", "--ignore-submodules=all", "--", folder);
        return output is null ? null : Parse(output, root, folder);
    }

    /// <summary>Filters the repository defines itself; those from the user's or system's configuration are trusted.</summary>
    internal static string[] RepositoryFilters(string output)
    {
        var fields = output.Split('\0');
        var filters = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i + 1 < fields.Length; i += 2)
            if (fields[i] is not ("system" or "global")) filters.Add(fields[i + 1][..fields[i + 1].LastIndexOf('.')]);
        return filters.ToArray();
    }

    /// <summary>Returns the output, or null when Git is missing or reports a failure.</summary>
    private static async Task<string?> RunAsync(string root, IReadOnlyList<string> disabledFilters,
        CancellationToken cancellationToken, params string[] arguments)
    {
        var info = new ProcessStartInfo(s_git!, arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, WorkingDirectory = root
        };
        // Settings meant for the shell that started this app describe some other repository.
        foreach (var name in info.Environment.Keys.Where(name => name.StartsWith("GIT_", StringComparison.Ordinal)).ToArray())
            info.Environment.Remove(name);
        info.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        // Folders can be called "[id]" or "*".
        info.Environment["GIT_LITERAL_PATHSPECS"] = "1";
        // Status never needs the network; a partial clone would otherwise fetch with the repository's own commands.
        info.Environment["GIT_NO_LAZY_FETCH"] = "1";
        info.Environment["GIT_ALLOW_PROTOCOL"] = "none";
        // Set through the environment because "-c name=value" cannot express a name containing "=".
        var overrides = disabledFilters.SelectMany(filter => new[]
            { (filter + ".clean", ""), (filter + ".process", ""), (filter + ".required", "false") })
            .Append(("core.fsmonitor", "false")).ToArray();
        info.Environment["GIT_CONFIG_COUNT"] = overrides.Length.ToString();
        for (var i = 0; i < overrides.Length; i++)
            (info.Environment[$"GIT_CONFIG_KEY_{i}"], info.Environment[$"GIT_CONFIG_VALUE_{i}"]) = overrides[i];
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
                // "git config" exits with 1 when nothing matches.
                return process.ExitCode == 0 ? output : arguments[0] == "config" && process.ExitCode == 1 ? string.Empty : null;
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
