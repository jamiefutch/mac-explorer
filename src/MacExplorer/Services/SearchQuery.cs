using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Text;
using System.Threading;

namespace MacExplorer.Services;

/// <summary>
/// A search such as <c>*.pdf size:&gt;10mb modified:week content:"annual report"</c>. Words that are
/// not filters match part of the name, or the whole name when they contain * or ?.
/// </summary>
public sealed class SearchQuery
{
    private const long MaxContentBytes = 64 * 1024 * 1024;
    private static readonly Dictionary<string, string[]> s_types = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image"] = new[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".tiff", ".tif", ".svg", ".ico" },
        ["video"] = new[] { ".mp4", ".mov", ".avi", ".mkv", ".m4v", ".webm" },
        ["audio"] = new[] { ".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg", ".aiff" },
        ["document"] = new[] { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".pages", ".numbers", ".key", ".txt", ".md", ".rtf", ".csv" },
        ["archive"] = new[] { ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".dmg" }
    };

    private readonly string _name;
    private readonly bool _isPattern;
    private readonly List<Func<string, bool, bool>> _nameFilters = new();
    private readonly List<Func<FileSystemInfo, bool>> _infoFilters = new();
    private readonly List<string> _content = new();

    /// <summary>True when matching needs more than the name, so each candidate must be read from disk.</summary>
    public bool NeedsFile => _infoFilters.Count > 0 || _content.Count > 0;

    private SearchQuery(string name)
    {
        _name = name;
        _isPattern = name.AsSpan().IndexOfAny('*', '?') >= 0;
    }

    /// <exception cref="FormatException">A filter has a value that cannot be understood.</exception>
    public static SearchQuery Parse(string text, DateTime? now = null)
    {
        var name = new StringBuilder();
        var filters = new List<(string Key, string Value)>();
        foreach (var token in Tokens(text))
        {
            var colon = token.Text.IndexOf(':');
            var key = colon > 0 && !token.StartsQuoted ? token.Text[..colon].ToLowerInvariant() : string.Empty;
            if (key is "type" or "size" or "modified" or "content") filters.Add((key, token.Text[(colon + 1)..]));
            else name.Append(name.Length > 0 ? " " : string.Empty).Append(token.Text);
        }
        var query = new SearchQuery(name.ToString());
        // "size:" with nothing after it is a filter still being typed.
        foreach (var (key, value) in filters.Where(filter => filter.Value.TrimStart('<', '>').Length > 0))
        {
            switch (key)
            {
                case "type": query._nameFilters.Add(TypeFilter(value)); break;
                case "size": query._infoFilters.Add(SizeFilter(value)); break;
                case "modified": query._infoFilters.Add(ModifiedFilter(value, now ?? DateTime.Now)); break;
                case "content": query._content.Add(value); break;
            }
        }
        return query;
    }

    public bool MatchesName(string name, bool isDirectory) => (_name.Length == 0
            || (_isPattern ? FileSystemName.MatchesSimpleExpression(_name, name, ignoreCase: true)
                : name.Contains(_name, StringComparison.OrdinalIgnoreCase)))
        && _nameFilters.All(filter => filter(name, isDirectory));

    /// <summary>Checks size, date and content. Files that cannot be read do not match.</summary>
    public bool MatchesFile(string path, bool isDirectory, CancellationToken cancellationToken)
    {
        if (!NeedsFile) return true;
        try
        {
            FileSystemInfo info = isDirectory ? new DirectoryInfo(path) : new FileInfo(path);
            return info.Exists && _infoFilters.All(filter => filter(info))
                && (_content.Count == 0 || info is FileInfo file && ContainsAll(file, cancellationToken));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private bool ContainsAll(FileInfo file, CancellationToken cancellationToken)
    {
        // A length of zero also covers pipes and devices, which could block forever when opened.
        if (file.Length is 0 or > MaxContentBytes) return false;
        var missing = _content.ToList();
        using var reader = new StreamReader(file.FullName, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        // Overlap the blocks so a match on a boundary is still found.
        var overlap = missing.Max(text => text.Length) - 1;
        var buffer = new char[Math.Max(32 * 1024, overlap * 2)];
        var kept = 0;
        for (var first = true; ; first = false)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = reader.Read(buffer, kept, buffer.Length - kept);
            if (read == 0) return false;
            var block = buffer.AsSpan(0, kept + read);
            if (first && block.Contains('\0')) return false;
            for (var i = missing.Count - 1; i >= 0; i--)
                if (((ReadOnlySpan<char>)block).Contains(missing[i], StringComparison.OrdinalIgnoreCase)) missing.RemoveAt(i);
            if (missing.Count == 0) return true;
            kept = Math.Min(overlap, block.Length);
            block[^kept..].CopyTo(buffer);
        }
    }

    private static Func<string, bool, bool> TypeFilter(string value)
    {
        if (value.Equals("folder", StringComparison.OrdinalIgnoreCase)) return (_, isDirectory) => isDirectory;
        if (value.Equals("file", StringComparison.OrdinalIgnoreCase)) return (_, isDirectory) => !isDirectory;
        // A named extension also finds bundles: on macOS an .app is a folder.
        if (!s_types.TryGetValue(value, out var extensions))
            return (name, _) => string.Equals(Path.GetExtension(name), "." + value.TrimStart('.'), StringComparison.OrdinalIgnoreCase);
        return (name, isDirectory) => !isDirectory && extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);
    }

    private static Func<FileSystemInfo, bool> SizeFilter(string value)
    {
        var number = value.TrimStart('<', '>', '=');
        var digits = number.TrimEnd('b', 'B', 'k', 'K', 'm', 'M', 'g', 'G');
        long unit = number[digits.Length..].ToLowerInvariant() switch
        {
            "" or "b" => 1, "k" or "kb" => 1L << 10, "m" or "mb" => 1L << 20, "g" or "gb" => 1L << 30, _ => 0
        };
        if (unit == 0 || !double.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
            throw new FormatException($"“size:{value}” is not a size. Try size:>10mb.");
        var bytes = amount * unit;
        return value[0] == '<' ? info => info is FileInfo file && file.Length < bytes
            : info => info is FileInfo file && file.Length > bytes;
    }

    private static Func<FileSystemInfo, bool> ModifiedFilter(string value, DateTime now)
    {
        DateTime? since = value.ToLowerInvariant() switch
        {
            "today" => now.Date, "week" => now.Date.AddDays(-7), "month" => now.Date.AddMonths(-1), "year" => now.Date.AddYears(-1), _ => null
        };
        if (since is { } start) return info => info.LastWriteTime >= start;
        if (!DateTime.TryParseExact(value.TrimStart('<', '>'), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            throw new FormatException($"“modified:{value}” is not a date. Try modified:week or modified:>2026-01-31.");
        return value[0] switch
        {
            '<' => info => info.LastWriteTime < day,
            '>' => info => info.LastWriteTime >= day.AddDays(1),
            _ => info => info.LastWriteTime.Date == day
        };
    }

    private static IEnumerable<(string Text, bool StartsQuoted)> Tokens(string text)
    {
        var token = new StringBuilder();
        bool quoted = false, startsQuoted = false, any = false;
        foreach (var c in text)
        {
            if (c == '"')
            {
                if (!any) startsQuoted = true;
                quoted = !quoted;
                any = true;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (token.Length > 0) yield return (token.ToString(), startsQuoted);
                token.Clear();
                any = startsQuoted = false;
            }
            else
            {
                token.Append(c);
                any = true;
            }
        }
        if (token.Length > 0) yield return (token.ToString(), startsQuoted);
    }
}
