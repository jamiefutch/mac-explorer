using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace MacExplorer.Services;

public enum HostPlatform { MacOS, Windows, Other }
public sealed record ExternalCommand(string FileName, IReadOnlyList<string> Arguments, string? WorkingDirectory = null);

/// <summary>Hands items to other applications.</summary>
public interface IExternalAppService
{
    bool CanOpenWith { get; }
    void Reveal(string path);
    void OpenTerminal(string folder);
    /// <param name="application">The chosen app; null lets the operating system ask.</param>
    void OpenWith(string path, string? application);
    void OpenInFinder(string folder) { }
    void OpenFullDiskAccessSettings() { }
}

public sealed class ExternalAppService : IExternalAppService
{
    public static HostPlatform Platform => OperatingSystem.IsMacOS() ? HostPlatform.MacOS
        : OperatingSystem.IsWindows() ? HostPlatform.Windows : HostPlatform.Other;

    public bool CanOpenWith => Platform != HostPlatform.Other;
    public void Reveal(string path) => Start(RevealCommand(Platform, Path.GetFullPath(path)));
    public void OpenTerminal(string folder) => Start(TerminalCommand(Platform, Path.GetFullPath(folder)));
    public void OpenWith(string path, string? application) =>
        Start(OpenWithCommand(Platform, Path.GetFullPath(path), application));

    public void OpenInFinder(string folder) => Start(new("/usr/bin/open", ["-a", "Finder", Path.GetFullPath(folder)]));
    public void OpenFullDiskAccessSettings() =>
        Start(new("/usr/bin/open", ["x-apple.systempreferences:com.apple.preference.security?Privacy_AllFiles"]));

    // Absolute paths are passed as separate arguments, so no name is ever read as an option or by a shell.
    internal static ExternalCommand RevealCommand(HostPlatform platform, string path) => platform switch
    {
        HostPlatform.MacOS => new("/usr/bin/open", new[] { "-R", path }),
        HostPlatform.Windows => new("explorer.exe", new[] { "/select,", path }),
        _ => new("xdg-open", new[] { Path.GetDirectoryName(path) ?? path })
    };

    internal static ExternalCommand TerminalCommand(HostPlatform platform, string folder) => platform switch
    {
        HostPlatform.MacOS => new("/usr/bin/open", new[] { "-a", "Terminal", folder }),
        HostPlatform.Windows => new("cmd.exe", new[] { "/c", "start", "cmd.exe" }, folder),
        _ => new("x-terminal-emulator", Array.Empty<string>(), folder)
    };

    internal static ExternalCommand OpenWithCommand(HostPlatform platform, string path, string? application) => platform switch
    {
        HostPlatform.MacOS => new("/usr/bin/open", new[] { "-a",
            application ?? throw new ArgumentException("Choose an application.", nameof(application)), path }),
        HostPlatform.Windows => new("rundll32.exe", new[] { "shell32.dll,OpenAs_RunDLL", path }),
        _ => throw new PlatformNotSupportedException("Open With is not available on this platform.")
    };

    private static void Start(ExternalCommand command)
    {
        var info = new ProcessStartInfo(command.FileName) { UseShellExecute = false };
        foreach (var argument in command.Arguments) info.ArgumentList.Add(argument);
        if (command.WorkingDirectory is { } folder) info.WorkingDirectory = folder;
        using var _ = Process.Start(info);
    }
}
