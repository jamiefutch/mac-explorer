using System;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Fluent;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(MacExplorer.Tests.TestApplication))]
// Application.Current is process-global; do not race ordinary VM tests against UI tests.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace MacExplorer.Tests;

/// <summary>Never runs production App.OnFrameworkInitializationCompleted or opens the user's home.</summary>
public sealed class TestApplication : Application
{
    public override void Initialize()
    {
        Resources.MergedDictionaries.Add(new ResourceInclude(new Uri("avares://MacExplorer/"))
        {
            Source = new Uri("avares://MacExplorer/Styles/ExplorerResources.axaml")
        });
        Styles.Add(new FluentTheme());
        Styles.Add(new StyleInclude(new Uri("avares://MacExplorer.Tests/"))
        {
            Source = new Uri("avares://Avalonia.Controls.DataGrid/Themes/Fluent.xaml")
        });
        Styles.Add(new StyleInclude(new Uri("avares://MacExplorer/"))
        {
            Source = new Uri("avares://MacExplorer/Styles/ExplorerControls.axaml")
        });
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApplication>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
