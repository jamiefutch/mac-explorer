using System;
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
using MacExplorer.ViewModels;
using MacExplorer.Views;
using Xunit;

namespace MacExplorer.Tests.Views;

public class IconViewTests
{
    private static async Task RunAsync(int count, Func<FileBrowserViewModel, Window, ListBox, Task> test)
    {
        var f = new ExplorerFixture();
        f.Listings[f.Root] = Enumerable.Range(0, count).Select(i => (FileSystemObject)f.File($"file {i:D5}.txt")).ToArray();
        var browser = f.Browser();
        await browser.NavigateToAsync(f.Root);
        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = 2 };
        var window = new Window { Width = 900, Height = 600, Content = pane };
        try
        {
            window.Show();
            Settle(window);
            await test(browser, window, pane.FindControl<ListBox>("Icons")!);
        }
        finally { window.Close(); }
    }

    private static void Settle(Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
    }

    private static ListBoxItem[] Containers(ListBox icons) => icons.GetVisualDescendants().OfType<ListBoxItem>().ToArray();

    private static bool IsOnScreen(ListBox icons, FileSystemObject item)
    {
        var container = Containers(icons).SingleOrDefault(row => ReferenceEquals(row.DataContext, item));
        if (container?.TranslatePoint(default, icons) is not { } top) return false;
        return top.Y >= -4 && top.Y + container.Bounds.Height <= icons.Bounds.Height + 4;
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Settle(window);
    }

    [AvaloniaTheory]
    [InlineData(1_500)]
    [InlineData(10_000)]
    public Task OnlyVisibleItemsHaveControls(int count) => RunAsync(count, (browser, window, icons) =>
    {
        Assert.InRange(Containers(icons).Length, 6, 60);
        var last = browser.Files[^1];
        icons.ScrollIntoView(last);
        Settle(window);
        Assert.True(IsOnScreen(icons, last));
        Assert.InRange(Containers(icons).Length, 1, 60);
        Assert.All(Containers(icons), row => Assert.NotNull(row.DataContext));
        return Task.CompletedTask;
    });

    [AvaloniaFact]
    public Task KeyboardSelectionReachesItemsWithoutControls() => RunAsync(2_000, (browser, window, icons) =>
    {
        icons.Focus();
        browser.SetSelectedItems([browser.Files[0]]);
        Settle(window);
        Press(window, PhysicalKey.End);
        Assert.Same(browser.Files[^1], browser.SelectedFile);
        Assert.True(IsOnScreen(icons, browser.Files[^1]));
        Press(window, PhysicalKey.Home);
        Assert.Same(browser.Files[0], browser.SelectedFile);
        Assert.True(IsOnScreen(icons, browser.Files[0]));
        for (var i = 0; i < 80; i++) Press(window, PhysicalKey.ArrowRight);
        Assert.Same(browser.Files[80], browser.SelectedFile);
        Assert.True(IsOnScreen(icons, browser.Files[80]));
        for (var i = 0; i < 80; i++) Press(window, PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        Assert.Equal(81, browser.SelectedItems.Count);
        Assert.True(IsOnScreen(icons, browser.Files[160]));
        browser.SetSelectedItems(browser.Files.ToArray());
        Settle(window);
        Assert.Equal(2_000, icons.SelectedItems!.Count);
        Assert.All(Containers(icons), row => Assert.True(row.IsSelected));
        return Task.CompletedTask;
    });

    [AvaloniaFact]
    public Task TheSelectedItemStaysVisible() => RunAsync(2_000, (browser, window, icons) =>
    {
        var item = browser.Files[900];
        browser.SetSelectedItems([item]);
        Settle(window);
        icons.ScrollIntoView(item);
        Settle(window);
        Assert.True(IsOnScreen(icons, item));
        window.Width = 500;
        Settle(window);
        Assert.True(IsOnScreen(icons, item));
        window.Width = 1200;
        Settle(window);
        Assert.True(IsOnScreen(icons, item));
        var pane = (FolderPaneView)window.Content!;
        pane.ViewModeIndex = 1;
        Settle(window);
        pane.ViewModeIndex = 2;
        Settle(window);
        Assert.True(IsOnScreen(icons, item));
        return Task.CompletedTask;
    });

    [AvaloniaFact]
    public Task AddingAndRemovingItemsKeepsEveryCellCorrect() => RunAsync(300, (browser, window, icons) =>
    {
        var second = browser.Files[1];
        browser.Files.RemoveAt(0);
        Settle(window);
        browser.Files.Add(new FileItem(System.IO.Path.Combine(browser.CurrentPath, "file 00000a.txt")));
        Settle(window);
        var rows = Containers(icons).Select(row => (row.Bounds, ((FileSystemObject)row.DataContext!).Name))
            .OrderBy(row => row.Bounds.Y).ThenBy(row => row.Bounds.X).ToArray();
        Assert.Equal("file 00000a.txt", rows[0].Name);
        Assert.Equal(second.Name, rows[1].Name);
        Assert.Equal(rows.Select(row => row.Name).Order(StringComparer.Ordinal), rows.Select(row => row.Name));
        Assert.Equal(rows.Length, rows.Select(row => row.Bounds.Position).Distinct().Count());
        return Task.CompletedTask;
    });
}
