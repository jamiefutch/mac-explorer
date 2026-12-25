using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
using Xunit;

namespace MacExplorer.Tests.Views;

public class FoldersFirstSortTests
{
    private static readonly string[] Ascending = ["Alpha", "beta", "c.aaa", "a.bbb", "b.ccc", "d.ccc"];
    private static readonly string[] Descending = ["Alpha", "beta", "b.ccc", "d.ccc", "a.bbb", "c.aaa"];

    public static TheoryData<string, bool, int> Cases()
    {
        var cases = new TheoryData<string, bool, int>();
        foreach (var (id, _) in ExplorerColumnCatalog.All)
            foreach (var descending in new[] { false, true })
                for (var view = 0; view < 3; view++) cases.Add(id, descending, view);
        return cases;
    }

    private static FileBrowserViewModel Create(ExplorerFixture f)
    {
        FileSystemObject Item(FileSystemObject item, int rank)
        {
            var date = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Local).AddDays(rank);
            (item.Size, item.DateModified, item.DateCreated, item.DateAccessed) = (rank, date, date, date);
            item.Type = "Type " + rank;
            item.Attributes = (FileAttributes)rank;
            return item;
        }
        f.Listings[f.Root] =
        [
            Item(f.File("d.ccc"), 3), Item(new DirectoryItem(f.Folder("beta")), 9), Item(f.File("b.ccc"), 3),
            Item(f.File("a.bbb"), 2), Item(new DirectoryItem(f.Folder("Alpha")), 9), Item(f.File("c.aaa"), 1)
        ];
        return f.Browser();
    }

    private static string[] Expected(string column, bool descending) => column is ExplorerColumnCatalog.Name or ExplorerColumnCatalog.Path
        ? descending ? ["beta", "Alpha", "d.ccc", "c.aaa", "b.ccc", "a.bbb"] : ["Alpha", "beta", "a.bbb", "b.ccc", "c.aaa", "d.ccc"]
        : descending ? Descending : Ascending;

    private static string[] Shown(FolderPaneView pane, int view) => (view switch
    {
        0 => pane.FindControl<DataGrid>("Details")!.ItemsSource!,
        1 => pane.FindControl<ListBox>("List")!.ItemsSource!,
        _ => pane.FindControl<ListBox>("Icons")!.ItemsSource!
    }).Cast<FileSystemObject>().Select(item => item.Name).ToArray();

    private static DataGridColumnHeader Header(FolderPaneView pane, string column)
    {
        var title = ExplorerColumnCatalog.All.Single(item => item.Id == column).Header;
        return pane.GetVisualDescendants().OfType<DataGridColumnHeader>().First(item => Equals(item.Content, title));
    }

    private static (Window Window, FolderPaneView Pane) Show(FileBrowserViewModel browser, string? column = null)
    {
        var pane = new FolderPaneView { DataContext = browser };
        if (column is not null) pane.FindControl<DataGrid>("Details")!.Columns.Single(item => item.SortMemberPath == column).IsVisible = true;
        var window = new Window { Width = 1800, Height = 500, Content = pane };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        return (window, pane);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Cases))]
    public async Task ASavedSortKeepsFoldersFirst(string column, bool descending, int view)
    {
        var f = new ExplorerFixture();
        var browser = Create(f);
        (browser.SortColumn, browser.SortDescending) = (column, descending);
        await browser.NavigateToAsync(f.Root);
        var (window, pane) = Show(browser, column);
        try
        {
            pane.ViewModeIndex = view;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(Expected(column, descending), Shown(pane, view));
            Assert.Equal(!descending, Header(pane, column).Classes.Contains(":sortascending"));
            Assert.Equal(descending, Header(pane, column).Classes.Contains(":sortdescending"));
            browser.SetSelectedItems(browser.Files);
            Assert.Equal(Expected(column, descending), browser.SelectionInDisplayOrder().Select(item => item.Name));
        }
        finally { window.Close(); browser.Dispose(); }
    }

    [AvaloniaTheory]
    [InlineData(ExplorerColumnCatalog.Name)]
    [InlineData(ExplorerColumnCatalog.DateModified)]
    [InlineData(ExplorerColumnCatalog.Type)]
    [InlineData(ExplorerColumnCatalog.Size)]
    [InlineData(ExplorerColumnCatalog.DateCreated)]
    [InlineData(ExplorerColumnCatalog.DateAccessed)]
    [InlineData(ExplorerColumnCatalog.Path)]
    [InlineData(ExplorerColumnCatalog.Extension)]
    [InlineData(ExplorerColumnCatalog.Attributes)]
    public async Task ClickingAHeaderKeepsFoldersFirst(string column)
    {
        var f = new ExplorerFixture();
        var browser = Create(f);
        browser.SortColumn = column == ExplorerColumnCatalog.Size ? ExplorerColumnCatalog.Type : ExplorerColumnCatalog.Size;
        await browser.NavigateToAsync(f.Root);
        browser.SetSelectedItems([browser.Files.Single(item => item.Name == "a.bbb")]);
        var (window, pane) = Show(browser, column);
        try
        {
            foreach (var descending in new[] { false, true, false })
            {
                var header = Header(pane, column);
                var point = header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal((column, descending), (browser.SortColumn, browser.SortDescending));
                Assert.Equal(Expected(column, descending), Shown(pane, 0));
                Assert.Equal(!descending, Header(pane, column).Classes.Contains(":sortascending"));
                Assert.Equal(descending, Header(pane, column).Classes.Contains(":sortdescending"));
                Assert.Single(pane.GetVisualDescendants().OfType<DataGridColumnHeader>(),
                    item => item.Classes.Contains(":sortascending") || item.Classes.Contains(":sortdescending"));
                Assert.Equal("a.bbb", Assert.Single(browser.SelectedItems).Name);
            }
        }
        finally { window.Close(); browser.Dispose(); }
    }
}
