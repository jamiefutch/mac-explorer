using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MacExplorer.Services;

public sealed class ArchiveProcessRunner : IArchiveProcessRunner
{
    private const int Interrupt = 2;
    private static readonly TimeSpan InterruptTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan KillTimeout = TimeSpan.FromSeconds(5);

    public async Task<ArchiveProcessResult> RunAsync(string executable, IReadOnlyList<string> arguments,
        IProgress<string>? output, CancellationToken cancellationToken, string? input = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
            throw new InvalidOperationException($"Could not start archive tool: {executable}");
        try
        {
            if (input is not null) process.StandardInput.Write(input + "\n");
            process.StandardInput.Close();
        }
        catch (IOException) { }

        var stdout = new ConsoleText(output);
        var stderr = new ConsoleText(null);
        var readOutput = ReadAsync(process.StandardOutput, stdout);
        var readError = ReadAsync(process.StandardError, stderr);
        var readAll = Task.WhenAll(readOutput, readError);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
            await readAll.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await StopAsync(process);
            if (!await HasFinishedAsync(process, readAll)) throw;
        }
        return new ArchiveProcessResult(process.ExitCode, stdout.ToString(), stderr.ToString());
    }

    /// <summary>A tool that was done before it could be stopped has made its changes, so its work was not cancelled.</summary>
    private static async Task<bool> HasFinishedAsync(Process process, Task readAll)
    {
        if (!process.HasExited || process.ExitCode != 0) return false;
        try { await readAll.WaitAsync(KillTimeout); }
        catch (Exception ex) when (ex is TimeoutException or IOException) { return false; }
        return true;
    }

    private static async Task ReadAsync(StreamReader reader, ConsoleText text)
    {
        var buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer)) > 0) text.Append(buffer.AsSpan(0, read));
        text.Complete();
    }

    /// <summary>7-Zip removes an unfinished archive when it is interrupted, but not when it is killed.</summary>
    private static async Task StopAsync(Process process)
    {
        try
        {
            if (!OperatingSystem.IsWindows() && !process.HasExited)
            {
                _ = SendSignal(process.Id, Interrupt);
                try { await process.WaitForExitAsync(CancellationToken.None).WaitAsync(InterruptTimeout, CancellationToken.None); }
                catch (TimeoutException) { }
            }
            if (process.HasExited) return;
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None).WaitAsync(KillTimeout, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Unable to stop {Tool}", process.StartInfo.FileName);
        }
    }

    [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static extern int SendSignal(int processId, int signal);
}

/// <summary>Keeps the lines a tool prints and reports each part, also parts that are overwritten with backspaces or returns.</summary>
internal sealed class ConsoleText(IProgress<string>? parts)
{
    private readonly StringBuilder _lines = new();
    private readonly StringBuilder _part = new();
    private char _overwrite;

    public void Append(ReadOnlySpan<char> text)
    {
        foreach (var character in text)
        {
            if (character == '\n')
            {
                if (_overwrite == '\b') _part.Clear();
                EndLine();
            }
            else if (character is '\b' or '\r')
            {
                if (_overwrite == default) Report();
                _overwrite = character;
            }
            else
            {
                if (_overwrite != default) _part.Clear();
                _overwrite = default;
                _part.Append(character);
            }
        }
    }

    public void Complete()
    {
        if (_overwrite != '\b' && _part.Length > 0) EndLine();
    }

    public override string ToString() => _lines.ToString();

    private void EndLine()
    {
        if (_overwrite == default) Report();
        _lines.Append(_part).AppendLine();
        _part.Clear();
        _overwrite = default;
    }

    private void Report()
    {
        if (parts is null) return;
        var part = _part.ToString();
        if (!string.IsNullOrWhiteSpace(part)) parts.Report(part);
    }
}
