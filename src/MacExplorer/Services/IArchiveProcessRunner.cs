using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MacExplorer.Services;

public interface IArchiveProcessRunner
{
    /// <summary>The input is one line for the tool, such as a password. Without it, the tool finds its input closed.</summary>
    Task<ArchiveProcessResult> RunAsync(string executable, IReadOnlyList<string> arguments,
        IProgress<string>? output, CancellationToken cancellationToken, string? input = null);
}

public sealed record ArchiveProcessResult(int ExitCode, string StandardOutput, string StandardError);
