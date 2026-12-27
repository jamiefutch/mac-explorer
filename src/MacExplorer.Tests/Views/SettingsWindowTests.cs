using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using MacExplorer.Views;
using Xunit;

namespace MacExplorer.Tests.Views;

public sealed class SettingsWindowTests
{
    [AvaloniaFact]
    public void EveryGroupWorksWithTheKeyboardAndHasNamedControls()
    {
        using var temp = new TemporaryDirectory();
        var themes = new ThemeService(Application.Current!, new ExplorerLocations(), new SettingsService(temp.Path), temp.Path, enableLocalGhosttyDiscovery: false);
        var locations = new ExplorerLocations();
        var window = new SettingsWindow(new SettingsViewModel(locations, themes: themes));
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            var groups = window.FindControl<TabControl>("Groups")!;
            Assert.True(groups.IsKeyboardFocusWithin);
            for (var index = 0; index < groups.ItemCount; index++)
            {
                Assert.Equal(index, groups.SelectedIndex);
                Dispatcher.UIThread.RunJobs();
                var controls = window.GetVisualDescendants().OfType<Control>()
                    .Where(control => control.TemplatedParent is null && (control is CheckBox or TextBox or ComboBox || control is Button { Parent: StackPanel or Grid })).ToArray();
                Assert.NotEmpty(controls);
                Assert.All(controls, control => Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(control) ?? (control as ContentControl)?.Content as string)));
                window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
                Dispatcher.UIThread.RunJobs();
            }
            groups.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            window.FindControl<CheckBox>("HiddenFiles")!.Focus();
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            Assert.True(locations.ShowDotFiles);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.False(window.IsVisible);
        }
        finally { window.Close(); }
    }
}
