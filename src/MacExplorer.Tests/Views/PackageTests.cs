using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using MacExplorer.Views;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Views;

public class PackageTests
{
    private static string App(TemporaryDirectory temp, string name = "Tool.app")
    {
        var app = temp.Folder(name);
        Directory.CreateDirectory(Path.Combine(app, "Contents"));
        File.WriteAllText(Path.Combine(app, "Contents", "Info.plist"), "<plist version=\"1.0\"><dict/></plist>");
        return app;
    }

    private static string Label(MenuItem item) => item.Header as string
        ?? ((Control)item.Header!).GetLogicalDescendants().OfType<TextBlock>().First().Text!;

    private static FileBrowserViewModel Browser(TemporaryDirectory temp)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Packages exist only on macOS.");
        var fileSystem = new FileSystemService();
        return new FileBrowserViewModel(fileSystem, new ClipboardService(fileSystem), new SearchService(fileSystem), new UndoRedoService(fileSystem));
    }

    [AvaloniaTheory]
    [InlineData("Tool.app", true, "Application")]
    [InlineData("Pictures.photoslibrary", true, "Package")]
    [InlineData("Letter.rtfd", true, "Package")]
    [InlineData("Project v1.2", false, "Folder")]
    [InlineData("my.folder", false, "Folder")]
    [InlineData("plain", false, "Folder")]
    [InlineData(".app", false, "Folder")]
    public async Task PackagesAreToldApartFromFolders(string name, bool isPackage, string type)
    {
        using var temp = new TemporaryDirectory();
        using var browser = Browser(temp);
        App(temp, name);
        browser.ShowDotFiles = true;
        await browser.NavigateToAsync(temp.Path);

        var item = Assert.Single(browser.Files);
        Assert.Equal((isPackage, type, true, !isPackage), (item.IsPackage, item.Type, item.IsFolder, item.OpensAsFolder));
    }

    [AvaloniaFact]
    public async Task ALinkToAnApplicationIsAnApplication()
    {
        using var temp = new TemporaryDirectory();
        using var browser = Browser(temp);
        var app = App(temp, "sub/Tool.app");
        Directory.CreateSymbolicLink(Path.Combine(temp.Path, "Link.app"), app);
        Directory.CreateSymbolicLink(Path.Combine(temp.Path, "Broken.app"), Path.Combine(temp.Path, "missing"));
        await browser.NavigateToAsync(temp.Path);
        Assert.True(browser.Files.Single(item => item.Name == "Link.app").IsPackage);
        Assert.False(browser.Files.Single(item => item.Name == "Broken.app").IsPackage);
    }

    [AvaloniaFact]
    public async Task OpeningLaunchesAPackageAndBrowsesAFolder()
    {
        using var temp = new TemporaryDirectory();
        using var left = Browser(temp);
        using var right = Browser(temp);
        var app = App(temp);
        var folder = temp.Folder("Project v1.2");
        temp.File("a.txt", "x");
        temp.File("z.txt", "x");
        var shell = new Mock<IShellOpenService>();
        shell.Setup(x => x.OpenAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        var viewModel = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right, shell.Object);
        await left.NavigateToAsync(temp.Path);
        Assert.Equal(new[] { "Project v1.2", "a.txt", "Tool.app", "z.txt" },
            left.Files.Order(new FoldersFirstComparer(ExplorerColumnCatalog.Name, false)).Select(item => item.Name));

        left.SetSelectedItems([left.Files.Single(item => item.IsPackage)]);
        Assert.False(viewModel.OpenInNewTabCommand.CanExecute(null));
        await viewModel.OpenCommand.ExecuteAsync(null);
        shell.Verify(x => x.OpenAsync(app), Times.Once);
        Assert.Equal(temp.Path, left.CurrentPath);

        await viewModel.OpenItemAsync(left, left.Files.Single(item => item.OpensAsFolder));
        Assert.Equal(folder, left.CurrentPath);
        shell.VerifyNoOtherCalls();
    }

    [AvaloniaFact]
    public async Task TheMenuOffersToShowPackageContents()
    {
        using var temp = new TemporaryDirectory();
        using var browser = Browser(temp);
        var app = App(temp);
        temp.Folder("folder");
        await browser.NavigateToAsync(temp.Path);
        var pane = new FolderPaneView { DataContext = browser };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        window.Show();
        try
        {
            var details = pane.FindControl<DataGrid>("Details")!;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            string[] Shown(string name)
            {
                var row = pane.GetVisualDescendants().OfType<DataGridRow>().Single(row => row.DataContext is FileSystemObject item && item.Name == name);
                var point = row.TranslatePoint(new Point(40, row.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, MouseButton.Right);
                window.MouseUp(point, MouseButton.Right);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(name, browser.SelectedFile?.Name);
                var shown = details.ContextMenu!.Items.OfType<MenuItem>().Where(item => item.IsVisible).Select(Label).ToArray();
                details.ContextMenu.Close();
                Dispatcher.UIThread.RunJobs();
                return shown;
            }
            var folder = Shown("folder");
            Assert.DoesNotContain("Show Package Contents", folder);
            Assert.Contains("Open in New Tab", folder);
            var shown = Shown("Tool.app");
            Assert.Contains("Show Package Contents", shown);
            Assert.Contains("Open With…", shown);
            Assert.DoesNotContain("Open in New Tab", shown);

            details.ContextMenu!.Items.OfType<MenuItem>().Single(item => Label(item) == "Show Package Contents")
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            for (var i = 0; i < 300 && browser.CurrentPath != app; i++)
            {
                Dispatcher.UIThread.RunJobs();
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
            Assert.Equal(app, browser.CurrentPath);
            Assert.Equal("Contents", Assert.Single(browser.Files).Name);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(0, "Tool.app", "")]
    [InlineData(1, "Tool.app", "")]
    [InlineData(2, "Tool.app", "")]
    [InlineData(0, "folder", "folder")]
    public async Task DroppingOnAPackageDoesNotPutTheFileInside(int view, string target, string expected)
    {
        using var temp = new TemporaryDirectory();
        using var browser = Browser(temp);
        var place = temp.Folder("place");
        App(temp, "place/Tool.app");
        temp.Folder("place/folder");
        var file = temp.File("dropped.txt", "x");
        await browser.NavigateToAsync(place);
        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = view };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        window.Show();
        try
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var row = pane.GetVisualDescendants().OfType<Control>().Single(control => control is DataGridRow or ListBoxItem
                && control.IsEffectivelyVisible && control.DataContext is FileSystemObject item && item.Name == target);
            var point = row.TranslatePoint(new Point(40, row.Bounds.Height / 2), window)!.Value;
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.Create(FolderPaneView.DragPathsFormat, file));
            foreach (var step in new[] { RawDragEventType.DragEnter, RawDragEventType.DragOver, RawDragEventType.Drop })
                window.DragDrop(point, step, transfer, DragDropEffects.Move | DragDropEffects.Copy, RawInputModifiers.None);
            var moved = Path.Combine(place, expected, "dropped.txt");
            for (var i = 0; i < 300 && (browser.IsBusy || !File.Exists(moved)); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
            Assert.True(File.Exists(moved));
            Assert.Equal("Contents", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(Path.Combine(place, "Tool.app")))));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task CopyMoveAndUndoWorkOnTheWholeBundle()
    {
        using var temp = new TemporaryDirectory();
        using var browser = Browser(temp);
        var app = App(temp);
        var other = temp.Folder("other");
        string Plist(string folder) => Path.Combine(folder, "Tool.app", "Contents", "Info.plist");
        await browser.NavigateToAsync(temp.Path);

        await browser.TransferPathsAsync([app], other, copy: true);
        Assert.True(File.Exists(Plist(other)) && File.Exists(Plist(temp.Path)));
        await browser.UndoCommand.ExecuteAsync(null);
        Assert.False(File.Exists(Plist(other)));

        await browser.TransferPathsAsync([app], other, copy: false);
        Assert.True(File.Exists(Plist(other)));
        Assert.False(Directory.Exists(app));
        await browser.UndoCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Plist(temp.Path)));
        Assert.True(Assert.Single(browser.Files, item => item.Name == "Tool.app").IsPackage);
    }
}
