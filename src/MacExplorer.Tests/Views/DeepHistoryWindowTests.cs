using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Views;

public class DeepHistoryWindowTests
{
    private static async Task PressBack(MainWindow window)
    {
        window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
        window.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
        // Let the real filesystem IO and the posted selection-sync jobs settle,
        // as they do between a user's key presses.
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task RepeatedKeyboardBacksWalkTheEntireHistoryStack()
    {
        using var temp = new TemporaryDirectory();
        var a = temp.Folder("A");
        var b = temp.Folder("A/B");
        var c = temp.Folder("A/B/C");
        var d = temp.Folder("A/B/C/D");
        var service = new FileSystemService();
        var f = new ExplorerFixture();
        FileBrowserViewModel NewBrowser() => new(service, f.Clipboard.Object, f.Search.Object,
            new UndoRedoService(service));
        var left = NewBrowser();
        var right = NewBrowser();
        await left.NavigateToAsync(temp.Path);
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right);
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            // Walk down four levels as the user does: select the child, open it.
            foreach (var target in new[] { a, b, c, d })
            {
                var item = left.Files.Single(x => x.Path == target);
                left.SetSelectedItems(new[] { item });
                await vm.OpenItemAsync(left, item);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Equal(d, left.CurrentPath);
            Assert.True(left.CanGoBack);

            await PressBack(window);
            Assert.Equal(c, left.CurrentPath);
            Assert.True(left.CanGoBack);

            await PressBack(window);
            Assert.Equal(b, left.CurrentPath);
            Assert.True(left.CanGoBack);

            await PressBack(window);
            Assert.Equal(a, left.CurrentPath);
            Assert.True(left.CanGoBack);

            await PressBack(window);
            Assert.Equal(temp.Path, left.CurrentPath);
            Assert.False(left.CanGoBack);
        }
        finally { window.Close(); }
    }
}
