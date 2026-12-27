using System;
using System.IO;
using System.Text.RegularExpressions;

namespace MacExplorer.Services;

/// <summary>The percentage is null while it is unknown.</summary>
public sealed record ArchiveProgress(int? Percent, string Message);

/// <summary>Turns the progress that 7-Zip prints into percentages that never go back.</summary>
internal sealed partial class SevenZipProgress(IProgress<ArchiveProgress> target, string verb, int from = 0, int to = 100) : IProgress<string>
{
    private int _percent = -1;
    private string _message = string.Empty;

    public void Report(string value)
    {
        if (Pattern().Match(value) is not { Success: true } match) return;
        var printed = Math.Min(int.Parse(match.Groups["percent"].ValueSpan), 100);
        var percent = Math.Max(_percent, from + printed * (to - from) / 100);
        var name = match.Groups["name"].Value.Trim();
        var message = name.Length > 0 ? $"{verb} {Path.GetFileName(name)}" : _message;
        if (percent == _percent && message == _message) return;
        (_percent, _message) = (percent, message);
        target.Report(new ArchiveProgress(percent, message));
    }

    [GeneratedRegex(@"^\s*(?<percent>\d{1,3})%(\s+\d+)?(\s+[-+=.UTRD]\s+(?<name>.+))?")]
    private static partial Regex Pattern();
}
