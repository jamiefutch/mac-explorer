using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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

public class QuickLookTests
{
    private sealed class FakePanel : IQuickLook
    {
        private Action<QuickLookKey>? _onKey;
        public bool IsOpen { get; set; }
        public object? Owner { get; private set; }
        public string[] Shown { get; private set; } = [];
        public void Press(QuickLookKey key) => _onKey!(key);
        public void Close() => (IsOpen, Owner) = (false, null);
        public void Show(object owner, IReadOnlyList<string> paths, Action<QuickLookKey> onKey) =>
            (IsOpen, Owner, Shown, _onKey) = (true, owner, paths.Select(path => Path.GetFileName(path)).ToArray(), onKey);
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task SpaceOpensAndClosesItAndArrowsMoveTheSelection(int viewMode)
    {
        var f = new ExplorerFixture();
        var browser = f.Browser();
        f.Listings[f.Root] = new[] { "a.pdf", "b.mov", "c.txt" }.Select(name => (FileSystemObject)f.File(name)).ToArray();
        await browser.NavigateToAsync(f.Root);
        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = viewMode };
        var box = new TextBox();
        var window = new Window { Width = 900, Height = 500, Content = new DockPanel { Children = { box, pane } } };
        var panel = new FakePanel();
        App.QuickLook = panel;
        void Space() => TypeAheadTests.Type(window, PhysicalKey.Space, " ");
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            box.Focus();
            Space();
            Assert.Equal((" ", false), (box.Text, panel.IsOpen));

            pane.FindControl<Control>(viewMode switch { 0 => "Details", 1 => "List", _ => "Icons" })!.Focus();
            browser.SetSelectedItems([browser.Files[0]]);
            Dispatcher.UIThread.RunJobs();
            Space();
            await ShowsAsync(panel, "a.pdf");
            Assert.Equal("a.pdf", browser.SelectedFile?.Name);

            panel.Press(QuickLookKey.Down);
            await ShowsAsync(panel, "b.mov");
            panel.Press(QuickLookKey.Right);
            await ShowsAsync(panel, viewMode == 2 ? "c.txt" : "b.mov");
            browser.SetSelectedItems(browser.Files.ToArray());
            await ShowsAsync(panel, "a.pdf", "b.mov", "c.txt");

            Space();
            Assert.False(panel.IsOpen);
            browser.SetSelectedItems([browser.Files[0]]);
            Dispatcher.UIThread.RunJobs();
            Assert.False(panel.IsOpen);

            Space();
            await ShowsAsync(panel, "a.pdf");
            window.Content = null;
            Assert.False(panel.IsOpen);
        }
        finally { App.QuickLook = null; window.Close(); }
    }

    [AvaloniaFact]
    public async Task TheContextMenuOpensIt()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "The menu item exists only on macOS.");
        var f = new ExplorerFixture();
        var browser = f.Browser();
        f.Listings[f.Root] = [f.File("a.pdf")];
        await browser.NavigateToAsync(f.Root);
        browser.SetSelectedItems(browser.Files.ToArray());
        var window = new MainWindow(new MainWindowViewModel(browser, new SidebarViewModel(), Mock.Of<IDualPaneService>(), browser, f.Browser()));
        var panel = new FakePanel();
        App.QuickLook = panel;
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var pane = window.GetVisualDescendants().OfType<FolderPaneView>().First(item => item.DataContext == browser);
            var menu = pane.FindControl<DataGrid>("Details")!.ContextMenu!;
            menu.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == "Quick Look").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await ShowsAsync(panel, "a.pdf");
        }
        finally { App.QuickLook = null; window.Close(); }
    }

    [AvaloniaFact]
    public async Task FilesThatAreOnlyInTheCloudAreNotOpened()
    {
        var panel = new FakePanel();
        App.QuickLook = panel;
        try
        {
            string[] selected = ["/cloud/a"];
            string? message = null;
            var quickLook = new PaneQuickLook(() => selected, _ => { }, text => message = text) { IsOnlyInCloud = path => path.StartsWith("/cloud") };
            await quickLook.ToggleAsync();
            Assert.False(panel.IsOpen);
            Assert.Contains("Not downloaded", message);
            selected = ["/cloud/a", "/b"];
            await quickLook.ToggleAsync();
            Assert.Equal(["b"], panel.Shown);
        }
        finally { App.QuickLook = null; }
    }

    private static async Task ShowsAsync(FakePanel panel, params string[] names)
    {
        for (var i = 0; i < 200 && !(panel.IsOpen && panel.Shown.SequenceEqual(names)); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Assert.Equal(names, panel.Shown);
        Assert.True(panel.IsOpen);
    }
}
