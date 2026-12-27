using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using MacExplorer.ViewModels;
using MacExplorer.Services;
using MacExplorer.Views;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using System;
using System.Reflection;
using System.Threading.Tasks;

namespace MacExplorer;

public partial class App : Application
{
    public static ThemeService? Themes { get; internal set; }
    /// <summary>Null where the system has no Quick Look.</summary>
    public static IQuickLook? QuickLook { get; internal set; }
    public static WindowRegistryService? Windows { get; private set; }
    private SettingsViewModel? _settings;
    private SettingsWindow? _settingsWindow;
    // Native backends inspect identity before Initialize loads XAML.
    public App() => Name = "Mac Explorer";

    public override void Initialize()
    {
        Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var logDirectory = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacExplorer", "logs");
        var loggerConfiguration = new LoggerConfiguration().WriteTo.Console();
        try
        {
            System.IO.Directory.CreateDirectory(logDirectory);
            loggerConfiguration = loggerConfiguration.WriteTo.File(
                System.IO.Path.Combine(logDirectory, "mac-explorer-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7);
        }
        catch
        {
            // Logging must never prevent startup.
        }
        Log.Logger = loggerConfiguration.CreateLogger();
        AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Fatal(e.ExceptionObject as Exception, "Unhandled exception");
        TaskScheduler.UnobservedTaskException += (s, e) => Log.Error(e.Exception, "Unobserved task exception");

        var services = new ServiceCollection();
        ConfigureServices(services);
        var provider = services.BuildServiceProvider();

        Themes = new ThemeService(this, provider.GetRequiredService<ExplorerLocations>(), provider.GetRequiredService<SettingsService>());
        if (OperatingSystem.IsMacOS()) QuickLook = new MacQuickLook();
        Windows = provider.GetRequiredService<WindowRegistryService>();
        provider.GetRequiredService<IFileOperationQueue>().OpenDialogs = () => Windows.ActiveWindow is { IsVisible: true } window ? window.Dialogs : null;
        Windows.Changed += (_, _) => { if (Windows.Windows.Count == 0) _settingsWindow?.Close(); };
        _settings = new SettingsViewModel(provider.GetRequiredService<ExplorerLocations>(), provider.GetRequiredService<SettingsService>(), Themes);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            MacApplicationIconHelper.TrySetApplicationIcon();
            var vm = provider.GetRequiredService<MainWindowViewModel>();
            desktop.MainWindow = new MainWindow(vm);
            desktop.Exit += (_, _) => provider.GetRequiredService<SettingsService>().Flush();
            var quit = new QuitConfirmation(() => Windows.Windows, () => desktop.TryShutdown());
            desktop.ShutdownRequested += quit.OnShutdownRequested;
            var requests = new OpenRequestService(async paths =>
            {
                // Without a window the app is quitting.
                if (Windows.ActiveWindow is not { } window) return;
                if (window.IsVisible) Windows.Activate(window);
                if (window.DataContext is MainWindowViewModel model) await model.OpenPathsAsync(paths);
            });
            if (this.TryGetFeature<IActivatableLifetime>() is { } activation) activation.Activated += requests.OnActivated;
            _ = requests.OpenStartPathsAsync(Program.StartPaths);
        }

        base.OnFrameworkInitializationCompleted();
    }

    internal static string GetDisplayVersion(Assembly? assembly = null)
    {
        var target = assembly ?? typeof(App).Assembly;
        var informational = target.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plusIndex = informational.IndexOf('+');
            return plusIndex >= 0 ? informational[..plusIndex] : informational;
        }

        var version = target.GetName().Version;
        return version is null ? "0.0.0" : $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
    }

    internal static string FormatAboutMessage(string version) =>
        $"Mac Explorer\nVersion {version}\nA keyboard-friendly, dual-pane file manager.";

    private void OnSettingsClick(object? sender, EventArgs e) => ShowSettings();

    internal void ShowSettings()
    {
        if (_settings is null || Windows is not { Windows.Count: > 0 }) return;
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_settings);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        _settingsWindow.Activate();
    }

    private async void OnAboutClick(object? sender, EventArgs e)
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner }) return;
        try
        {
            await new Dialogs.ExplorerDialogService(owner).ShowMessageAsync("About Mac Explorer",
                FormatAboutMessage(GetDisplayVersion()));
        }
        catch (Exception ex) { Log.Error(ex, "Unable to show About dialog"); }
    }

    private void ConfigureServices(IServiceCollection services)
    {
        if (TrashService.CreateDefault() is { } trash) services.AddSingleton(trash);
        services.AddSingleton<IFileSystemService, FileSystemService>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<IFileOperationQueue, FileOperationQueue>();
        services.AddSingleton<WindowRegistryService>();
        services.AddSingleton<ExplorerLocations>(provider =>
        {
            var defaults = ExplorerLocations.CreateDefault();
            return provider.GetRequiredService<SettingsService>().Load(defaults).WithFallbacks(defaults);
        });
        services.AddSingleton<IClipboardService, ClipboardService>();
        services.AddSingleton<IFileClipboardProvider, AvaloniaFileClipboardProvider>();
        services.AddSingleton<ISearchService, SearchService>();
        services.AddSingleton<IShellOpenService, ShellOpenService>();
        services.AddSingleton<IExternalAppService, ExternalAppService>();
        services.AddSingleton<IGitStatusService, GitStatusService>();
        services.AddSingleton<IFinderTagService, FinderTagService>();
        services.AddSingleton<ItemAnnotationService>();
        services.AddSingleton<IUndoRedoService, UndoRedoService>();
        services.AddSingleton<IDualPaneService, DualPaneService>();
        services.AddSingleton<IArchiveProcessRunner, ArchiveProcessRunner>();
        services.AddSingleton<IArchiveService, ArchiveService>();
        services.AddSingleton<IVolumeMonitor>(_ =>
        {
            var monitor = new VolumeMonitor();
            monitor.Start();
            return monitor;
        });
        services.AddSingleton<IDriveEjector, DriveEjector>();
        services.AddTransient<SidebarViewModel>();
        services.AddTransient<FileBrowserViewModel>();
        services.AddTransient<Func<FileBrowserViewModel>>(provider =>
            () => provider.GetRequiredService<FileBrowserViewModel>());
        services.AddTransient<MainWindowViewModel>();
        services.AddTransient<Func<MainWindowViewModel>>(provider => () => provider.GetRequiredService<MainWindowViewModel>());
    }
}
