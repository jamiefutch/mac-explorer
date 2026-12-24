using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using MacExplorer.Views;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Views;

public class SortAndPreviewViewTests
{
    [AvaloniaFact]
    public async Task ClickingAHeaderSortsAndTheSortSurvivesARefresh()
    {
        var f = new ExplorerFixture();
        var browser = f.Browser();
        var (small, big) = (f.File("a.txt"), f.File("b.txt"));
        (small.Size, big.Size) = (1, 100);
        f.Listings[f.Root] = new FileSystemObject[] { small, big };
        await browser.NavigateToAsync(f.Root);
        var pane = new FolderPaneView { DataContext = browser };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            string[] Shown() => pane.FindControl<DataGrid>("Details")!.ItemsSource!.Cast<FileSystemObject>().Select(item => item.Name).ToArray();
            void ClickSize()
            {
                var header = pane.GetVisualDescendants().OfType<DataGridColumnHeader>().First(item => Equals(item.Content, "Size"));
                var point = header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Equal(new[] { "a.txt", "b.txt" }, Shown());
            ClickSize();
            ClickSize();
            Assert.Equal((ExplorerColumnCatalog.Size, true), (browser.SortColumn, browser.SortDescending));
            await browser.RefreshCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(new[] { "b.txt", "a.txt" }, Shown());
        }
        finally { window.Close(); browser.Dispose(); }
    }

    [AvaloniaFact]
    public async Task PreviewShortcutShowsThePaneForTheSelectedFile()
    {
        using var temp = new TemporaryDirectory();
        File.WriteAllText(Path.Combine(temp.Path, "a.txt"), "hello preview");
        var fileSystem = new FileSystemService();
        FileBrowserViewModel Create() => new(fileSystem, new ClipboardService(fileSystem), new SearchService(fileSystem), new UndoRedoService(fileSystem));
        var left = Create();
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, Create());
        await left.NavigateToAsync(temp.Path);
        left.SetSelectedItems(left.Files.ToArray());
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var pane = window.FindControl<Border>("PreviewPane")!;
            Assert.False(pane.IsVisible);
            Assert.Null(vm.Preview.Text);
            window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.Shift | (OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control));
            for (var i = 0; i < 200 && vm.Preview.Text is null; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
            Assert.True(pane.IsVisible);
            Assert.Contains(pane.GetVisualDescendants().OfType<TextBox>(), box => box.IsVisible && box.Text == "hello preview");
        }
        finally { window.Close(); }
    }
}
