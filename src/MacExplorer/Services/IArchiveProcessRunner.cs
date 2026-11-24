using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MacExplorer.Services;

public interface IArchiveProcessRunner
{
    Task<ArchiveProcessResult> RunAsync(string executable, IReadOnlyList<string> arguments,
        IProgress<string>? output, CancellationToken cancellationToken);
}

public sealed record ArchiveProcessResult(int ExitCode, string StandardOutput, string StandardError);
