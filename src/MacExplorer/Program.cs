using System;
using Avalonia;

namespace MacExplorer;

class Program
{
    // Dev diagnostic: path written by --screenshot=<file>, exit controlled by --exit-after-capture.
    public static string? ScreenshotPath { get; private set; }
    public static bool ExitAfterCapture { get; private set; }
    public static bool DiagnosticDualPane { get; private set; }
    public static string[] StartPaths { get; private set; } = [];

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        foreach (var arg in args)
        {
            if (arg.StartsWith("--screenshot=", StringComparison.Ordinal))
                ScreenshotPath = arg["--screenshot=".Length..];
            else if (arg == "--exit-after-capture")
                ExitAfterCapture = true;
            else if (arg == "--dual-pane")
                DiagnosticDualPane = true;
        }
        StartPaths = Services.OpenRequestService.PathsFrom(args);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
