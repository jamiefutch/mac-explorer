using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace MacExplorer.Services;

public sealed record BatchRenameOptions(string Find = "", string Replace = "", string Prefix = "", string Suffix = "",
    bool Number = false, int NumberStart = 1);

public sealed record BatchRenameItem(string Path, string NewName, string? Error)
{
    public string OldName => System.IO.Path.GetFileName(Path);
    public bool IsChanged => !string.Equals(OldName, NewName, StringComparison.Ordinal);
}

/// <summary>Plans and applies a rename of several items. File extensions are never changed.</summary>
public static class BatchRename
{
    public static IReadOnlyList<BatchRenameItem> Plan(IReadOnlyList<string> paths, BatchRenameOptions options)
    {
        var digits = Math.Max(1, (options.NumberStart + (long)paths.Count - 1).ToString().Length);
        var names = paths.Select((path, index) =>
        {
            var name = Path.GetFileName(path);
            // ".gitignore" is all stem; treating it as an extension would leave nothing to rename.
            var extension = Directory.Exists(path) || name.LastIndexOf('.') <= 0 ? string.Empty : Path.GetExtension(name);
            var stem = name[..(name.Length - extension.Length)];
            if (options.Find.Length > 0) stem = stem.Replace(options.Find, options.Replace, StringComparison.Ordinal);
            var number = options.Number ? $" {(options.NumberStart + (long)index).ToString().PadLeft(digits, '0')}" : string.Empty;
            return options.Prefix + stem + options.Suffix + number + extension;
        }).ToArray();

        // Most Mac volumes ignore case, so names differing only in case count as the same name.
        var targets = paths.Select((path, index) => Path.Combine(Path.GetDirectoryName(path)!, names[index])).ToArray();
        var duplicates = targets.GroupBy(target => target, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sources = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return paths.Select((path, index) =>
        {
            string? error = null;
            try { PathSafety.ValidateName(names[index]); }
            catch (ArgumentException) { error = "Not a valid name"; }
            if (error is null && duplicates.Contains(targets[index])) error = "Same name as another item";
            if (error is null && !sources.Contains(targets[index]) && Path.Exists(targets[index])) error = "Name already exists";
            return new BatchRenameItem(path, names[index], error);
        }).ToArray();
    }

    /// <summary>
    /// Renames everything or nothing: a failure reverses the renames already made. Completed steps are added to <paramref name="steps"/>.
    /// </summary>
    public static async Task ApplyAsync(IFileSystemService fileSystem,
        IReadOnlyList<BatchRenameItem> plan, List<UndoableOperation> steps)
    {
        if (plan.FirstOrDefault(item => item.Error is not null) is { } invalid)
            throw new ArgumentException($"“{invalid.OldName}” cannot be renamed: {invalid.Error}.");
        var changes = plan.Where(item => item.IsChanged).ToArray();
        var sources = changes.Select(item => item.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        async Task RenameAsync(string path, string name)
        {
            var target = Path.Combine(Path.GetDirectoryName(path)!, name);
            await fileSystem.RenameAsync(path, name);
            steps.Add(new UndoableOperation
            {
                OperationType = "rename", SourcePath = path, DestinationPath = target, Timestamp = DateTime.UtcNow
            });
        }
        try
        {
            // Deepest folders first: search results can include a folder and something inside it.
            foreach (var group in changes.GroupBy(item => Path.GetDirectoryName(item.Path)!, StringComparer.Ordinal)
                         .OrderByDescending(group => group.Key.Count(c => c == Path.DirectorySeparatorChar)))
            {
                // When a new name is another item's current name (a → b, b → a), step aside first.
                var plain = new List<(string Path, string Name)>();
                var setAside = new List<(string Path, string Name)>();
                foreach (var item in group)
                {
                    var target = Path.Combine(group.Key, item.NewName);
                    var taken = sources.Contains(target) && !string.Equals(target, item.Path, StringComparison.OrdinalIgnoreCase);
                    if (!taken) { plain.Add((item.Path, item.NewName)); continue; }
                    var temporary = ".macexplorer-" + Guid.NewGuid().ToString("N");
                    await RenameAsync(item.Path, temporary);
                    setAside.Add((Path.Combine(group.Key, temporary), item.NewName));
                }
                // Plain renames vacate the names that the set-aside items are waiting for.
                foreach (var (path, name) in plain.Concat(setAside)) await RenameAsync(path, name);
            }
        }
        catch
        {
            while (steps.Count > 0)
            {
                var step = steps[^1];
                await fileSystem.RenameAsync(step.DestinationPath, Path.GetFileName(step.SourcePath));
                steps.RemoveAt(steps.Count - 1);
            }
            throw;
        }
    }
}
