using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MacExplorer.Services;

public sealed class ArchiveProcessRunner : IArchiveProcessRunner
{
    public async Task<ArchiveProcessResult> RunAsync(string executable, IReadOnlyList<string> arguments,
        IProgress<string>? output, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        if (!process.Start())
            throw new InvalidOperationException($"Could not start archive tool: {executable}");

        var readOutput = ReadLinesAsync(process.StandardOutput, stdout, output, cancellationToken);
        var readError = ReadLinesAsync(process.StandardError, stderr, null, cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            try { await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None); }
            catch (TimeoutException) { }
            throw;
        }
        await Task.WhenAll(readOutput, readError);
        return new ArchiveProcessResult(process.ExitCode, stdout.ToString(), stderr.ToString());
    }

    private static async Task ReadLinesAsync(System.IO.StreamReader reader, StringBuilder target,
        IProgress<string>? output, CancellationToken cancellationToken)
    {
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            target.AppendLine(line);
            output?.Report(line);
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Cancellation is best-effort; process disposal releases the handles.
        }
    }
}
