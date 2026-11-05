using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using MacExplorer.Views;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Views;

public class PhysicalNavigationTests
{
    private static void DoubleClick(Control container)
    {
        var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        for (var click = 1; click <= 2; click++)
        {
            var properties = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
            container.RaiseEvent(new PointerPressedEventArgs(container, pointer, container, new Point(5, 5), 0, properties, KeyModifiers.None, click));
        }
        container.RaiseEvent(new TappedEventArgs(InputElement.DoubleTappedEvent, null!));
    }

    private static DataGridRow RowFor(DataGrid grid, string path) =>
        grid.GetVisualDescendants().OfType<DataGridRow>()
            .First(row => row.DataContext is FileSystemObject item && item.Path == path);

    private static async Task Settle()
    {
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task PressBack(MainWindow window)
    {
        window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
        window.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
        await Settle();
    }

    [AvaloniaFact]
    public async Task DoubleClickDiveThenRepeatedBacksLandOnEachVisitedDirectory()
    {
        using var temp = new TemporaryDirectory();
        var a = temp.Folder("A");
        var b = temp.Folder("A/B");
        var c = temp.Folder("A/B/C");
        temp.File("A/B/C/leaf.txt");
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
            var pane = window.FindControl<FolderPaneView>("LeftPane")!;
            var grid = pane.FindControl<DataGrid>("Details")!;

            foreach (var target in new[] { a, b, c })
            {
                DoubleClick(RowFor(grid, target));
                await Settle();
            }
            Assert.Equal(c, left.CurrentPath);

            // Each Back must also restore the highlight of the folder just left. The
            // DataGrid reports the ItemsSource swap's selection reset asynchronously;
            // leaving a folder with an active selection must not let that stale clear
            // wipe the restored selection (regression: alternating highlight loss).
            foreach (var (expectPath, expectSelected) in new[] { (b, c), (a, b), (temp.Path, a) })
            {
                await PressBack(window);
                Assert.Equal(expectPath, left.CurrentPath);
                Assert.Equal(expectSelected, left.SelectedFile?.Path);
                Assert.Equal(expectSelected, grid.SelectedItems.Cast<FileSystemObject>().Single().Path);
            }
            Assert.False(left.CanGoBack);
        }
        finally { window.Close(); }
    }
}
