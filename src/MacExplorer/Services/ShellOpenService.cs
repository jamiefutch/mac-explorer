using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace MacExplorer.Services;

public sealed class ShellOpenService : IShellOpenService
{
    public Task OpenAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.Exists(path))
            throw new FileNotFoundException("The item no longer exists.", path);
        // The path is passed as a file name, never interpolated into a shell command.
        Process.Start(new ProcessStartInfo { FileName = Path.GetFullPath(path), UseShellExecute = true });
        return Task.CompletedTask;
    }
}
