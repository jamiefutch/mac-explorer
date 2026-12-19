using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MacExplorer.Services;
using Xunit;

namespace MacExplorer.Tests.Services;

public class WindowRegistryServiceTests
{
    [AvaloniaFact]
    public void TracksRegisterActivateTitleAndClose()
    {
        var registry = new WindowRegistryService();
        var changes = 0;
        registry.Changed += (_, _) => changes++;

        var w1 = new MainWindow { Title = "First" };
        var w2 = new MainWindow { Title = "Second" };
        try
        {
            registry.Register(w1);
            registry.Register(w2);
            Assert.Equal(2, registry.Windows.Count);
            Assert.Same(w1, registry.ActiveWindow);

            w1.Title = "Renamed";
            var afterTitle = changes;
            Assert.True(afterTitle >= 3);

            registry.Activate(w2);
            Assert.Same(w2, registry.ActiveWindow);

            WindowRegistryService.Minimize(w1);
            Assert.Equal(WindowState.Minimized, w1.WindowState);

            registry.Activate(w1);
            Assert.Equal(WindowState.Normal, w1.WindowState);
            Assert.Same(w1, registry.ActiveWindow);

            WindowRegistryService.ToggleZoom(w1);
            Assert.Equal(WindowState.Maximized, w1.WindowState);
            WindowRegistryService.ToggleZoom(w1);
            Assert.Equal(WindowState.Normal, w1.WindowState);

            WindowRegistryService.ToggleFullScreen(w1);
            Assert.Equal(WindowState.FullScreen, w1.WindowState);
            WindowRegistryService.ToggleFullScreen(w1);
            Assert.Equal(WindowState.Normal, w1.WindowState);
        }
        finally
        {
            w1.Close();
            w2.Close();
        }

        Assert.Empty(registry.Windows);
        Assert.Null(registry.ActiveWindow);
    }
}
