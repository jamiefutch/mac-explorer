using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using MacExplorer.Views;
using Xunit;

namespace MacExplorer.Tests.Views;

public class SearchLocationTests
{
    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 800 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Assert.True(condition());
        Dispatcher.UIThread.RunJobs();
    }

    private static (TemporaryDirectory Temp, FileBrowserViewModel Browser) Create()
    {
        var temp = new TemporaryDirectory();
        temp.File("report.pdf");
        foreach (var folder in new[] { "2024", "2025", Path.Combine("2026", "draft") })
            temp.File(Path.Combine(temp.Folder(folder), "report.pdf"));
        var fileSystem = new FileSystemService();
        return (temp, new FileBrowserViewModel(fileSystem, new ClipboardService(fileSystem), new SearchService(fileSystem), new UndoRedoService(fileSystem)));
    }

    private static bool IsVisible(FolderPaneView pane, string column) =>
        pane.FindControl<DataGrid>("Details")!.Columns.Single(item => item.SortMemberPath == column).IsVisible;

    [AvaloniaFact]
    public async Task ResultsShowTheirFolderOnlyWhileResultsAreShown()
    {
        var (temp, browser) = Create();
        using var _ = temp;
        var pane = new FolderPaneView { DataContext = browser };
        pane.ApplyVisibleColumns([ExplorerColumnCatalog.Name, ExplorerColumnCatalog.Size]);
        var window = new Window { Width = 900, Height = 500, Content = pane };
        try
        {
            window.Show();
            await browser.NavigateToAsync(temp.Path);
            Assert.False(IsVisible(pane, ExplorerColumnCatalog.Location));

            browser.SearchQuery = "report";
            await WaitAsync(() => browser is { IsBusy: false, Files.Count: 4 });
            Assert.True(IsVisible(pane, ExplorerColumnCatalog.Location));
            Assert.True(IsVisible(pane, ExplorerColumnCatalog.Size));
            Assert.False(IsVisible(pane, ExplorerColumnCatalog.Type));
            Assert.Equal(["", "2024", "2025", Path.Combine("2026", "draft")],
                browser.Files.Order(new FoldersFirstComparer(ExplorerColumnCatalog.Location, false)).Select(item => item.Location));

            browser.SortColumn = ExplorerColumnCatalog.Location;
            browser.SortDescending = true;
            browser.CancelSearchCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(IsVisible(pane, ExplorerColumnCatalog.Location));
            Assert.True(IsVisible(pane, ExplorerColumnCatalog.Size));
            Assert.Equal((ExplorerColumnCatalog.Name, false), (browser.SortColumn, browser.SortDescending));
            Assert.Equal(4, browser.Files.Count);
        }
        finally { window.Close(); browser.Dispose(); }
    }

    [AvaloniaFact]
    public async Task AResultCanBeShownInItsFolder()
    {
        var (temp, browser) = Create();
        using var _ = temp;
        try
        {
            await browser.NavigateToAsync(temp.Path);
            browser.SearchQuery = "report";
            await WaitAsync(() => browser is { IsBusy: false, Files.Count: 4 });
            FileSystemObject? revealed = null;
            browser.ItemRevealed += (_, item) => revealed = item;
            var folder = Path.Combine(temp.Path, "2025");

            Assert.True(await browser.ShowInEnclosingFolderAsync(Path.Combine(folder, "report.pdf")));

            Assert.Equal(folder, browser.CurrentPath);
            Assert.False(browser.IsShowingSearchResults);
            Assert.Equal("report.pdf", browser.SelectedFile?.Name);
            Assert.Same(browser.SelectedFile, revealed);

            Assert.False(await browser.ShowInEnclosingFolderAsync(Path.Combine(temp.Path, "2024", "missing.pdf")));
            Assert.Contains("missing.pdf", browser.StatusMessage);
        }
        finally { browser.Dispose(); }
    }
}
