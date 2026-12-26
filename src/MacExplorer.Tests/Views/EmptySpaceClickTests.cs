using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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

public class EmptySpaceClickTests
{
    private static readonly string[] FolderActions = { "Open in Terminal", "Disk Usage…", "Paste", "New folder…", "New file…" };
    private static readonly RawInputModifiers Primary = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private static Control Host(FolderPaneView pane) => pane.ViewModeIndex switch
    {
        1 => pane.FindControl<ListBox>("List")!,
        2 => pane.FindControl<ListBox>("Icons")!,
        _ => pane.FindControl<DataGrid>("Details")!
    };

    private static int SelectedInView(Control host) =>
        host is DataGrid grid ? grid.SelectedItems.Count : ((ListBox)host).SelectedItems!.Count;

    private static Point CentreOf(Control control, Visual window) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    private static Point EmptyPoint(Control host, Visual window) =>
        host.TranslatePoint(new Point(host.Bounds.Width / 2, host.Bounds.Height - 40), window)!.Value;

    private static void Click(Window window, Point point, MouseButton button, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.MouseDown(point, button, modifiers);
        window.MouseUp(point, button, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static string[] VisibleActions(ContextMenu menu) => menu.Items.OfType<MenuItem>()
        .Where(item => item.IsVisible).Select(item => AutomationProperties.GetName(item)!).ToArray();

    private static async Task WithPaneAsync(int viewMode, int fileCount, Action<Window, FolderPaneView, FileBrowserViewModel, Control> check)
    {
        var fixture = new ExplorerFixture();
        var browser = fixture.Browser();
        fixture.Listings[fixture.Root] = Enumerable.Range(0, fileCount)
            .Select(index => (FileSystemObject)fixture.File($"file{index:000}.txt")).ToArray();
        await browser.NavigateToAsync(fixture.Root);
        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = viewMode };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        try
        {
            window.Show();
            window.UpdateLayout();
            browser.SetSelectedItems(browser.Files.Take(2));
            Dispatcher.UIThread.RunJobs();
            var host = Host(pane);
            Assert.Equal(2, SelectedInView(host));
            check(window, pane, browser, host);
        }
        finally { window.Close(); browser.Dispose(); }
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public Task LeftClickOnEmptySpaceClearsTheSelection(int viewMode) => WithPaneAsync(viewMode, 3, (window, _, browser, host) =>
    {
        Click(window, EmptyPoint(host, window), MouseButton.Left);

        Assert.Empty(browser.SelectedItems);
        Assert.Equal(0, SelectedInView(host));
        Assert.False(host.ContextMenu!.IsOpen);
    });

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public Task RightClickOnEmptySpaceClearsTheSelectionAndOffersFolderActionsOnly(int viewMode) => WithPaneAsync(viewMode, 3, (window, _, browser, host) =>
    {
        Click(window, EmptyPoint(host, window), MouseButton.Right);

        Assert.Empty(browser.SelectedItems);
        Assert.Equal(0, SelectedInView(host));
        var menu = host.ContextMenu!;
        Assert.True(menu.IsOpen);
        Assert.Equal(FolderActions, VisibleActions(menu));
        var shown = menu.Items.OfType<Control>().Where(item => item.IsVisible).ToArray();
        Assert.IsNotType<Separator>(shown[0]);
        Assert.IsNotType<Separator>(shown[^1]);
        Assert.DoesNotContain(shown.Zip(shown.Skip(1)), pair => pair.First is Separator && pair.Second is Separator);
        menu.Close();
        Dispatcher.UIThread.RunJobs();

        var row = host.GetVisualDescendants().OfType<Control>()
            .First(control => control is DataGridRow or ListBoxItem && ReferenceEquals(control.DataContext, browser.Files[0]));
        Click(window, CentreOf(row, window), MouseButton.Right);
        Assert.Same(browser.Files[0], browser.SelectedFile);
        Assert.True(menu.IsOpen);
        Assert.Contains("Move to Trash", VisibleActions(menu));
    });

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public Task CommandAndShiftClickOnEmptySpaceKeepTheSelection(int viewMode) => WithPaneAsync(viewMode, 3, (window, _, browser, host) =>
    {
        foreach (var modifiers in new[] { Primary, RawInputModifiers.Shift })
        {
            Click(window, EmptyPoint(host, window), MouseButton.Left, modifiers);
            Assert.Equal(2, browser.SelectedItemCount);
            Assert.Equal(2, SelectedInView(host));
        }
    });

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public Task ClickingAScrollBarKeepsTheSelection(int viewMode) => WithPaneAsync(viewMode, 200, (window, _, browser, host) =>
    {
        var bar = host.GetVisualDescendants().OfType<ScrollBar>()
            .Single(candidate => candidate.Orientation == Avalonia.Layout.Orientation.Vertical && candidate.IsEffectivelyVisible);
        var point = CentreOf(bar, window);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        var hit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(point));
        Assert.Contains(bar, hit.GetVisualAncestors().Prepend(hit));

        Click(window, point, MouseButton.Left);
        Assert.Equal(2, browser.SelectedItemCount);
        Click(window, point, MouseButton.Right);
        Assert.Equal(2, browser.SelectedItemCount);
    });

    [AvaloniaTheory]
    [InlineData(MouseButton.Left)]
    [InlineData(MouseButton.Right)]
    public Task ClickingAColumnHeaderKeepsTheSelection(MouseButton button) => WithPaneAsync(0, 3, (window, _, browser, host) =>
    {
        var headers = host.GetVisualDescendants().OfType<DataGridColumnHeader>()
            .Where(header => header.IsEffectivelyVisible && header.Bounds.Width > 0).ToArray();
        Assert.True(headers.Length >= 4);
        foreach (var header in headers)
        {
            Click(window, CentreOf(header, window), button);
            Assert.Equal(2, browser.SelectedItemCount);
            host.ContextMenu!.Close();
            Dispatcher.UIThread.RunJobs();
        }
        var presenter = host.GetVisualDescendants().OfType<DataGridColumnHeadersPresenter>().Single();
        Click(window, presenter.TranslatePoint(new Point(presenter.Bounds.Width - 3, presenter.Bounds.Height / 2), window)!.Value, button);
        Assert.Equal(2, browser.SelectedItemCount);
    });

    [AvaloniaTheory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public async Task EmptySpaceAndKeyboardMenusFollowTheClickedPane(bool useRightPane, int viewMode)
    {
        var fixture = new ExplorerFixture();
        fixture.Listings[fixture.Root] = new FileSystemObject[] { fixture.File("one.txt"), fixture.File("two.txt") };
        var left = fixture.Browser();
        var right = fixture.Browser();
        await left.NavigateToAsync(fixture.Root);
        await right.NavigateToAsync(fixture.Root);
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right)
        { IsDualPaneVisible = true, ViewModeIndex = viewMode };
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var pane = window.FindControl<FolderPaneView>(useRightPane ? "RightPane" : "LeftPane")!;
            var (browser, other) = useRightPane ? (right, left) : (left, right);
            pane.ViewModeIndex = viewMode;
            left.SetSelectedItems(left.Files);
            right.SetSelectedItems(right.Files);
            Dispatcher.UIThread.RunJobs();
            var host = Host(pane);
            Assert.True(host.Focus());

            window.KeyPressQwerty(PhysicalKey.F10, RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.F10, RawInputModifiers.Shift);
            Dispatcher.UIThread.RunJobs();
            Assert.True(host.ContextMenu!.IsOpen);
            Assert.Equal(2, browser.SelectedItemCount);
            Assert.Contains("Move to Trash", VisibleActions(host.ContextMenu));
            host.ContextMenu.Close();
            Dispatcher.UIThread.RunJobs();

            Click(window, EmptyPoint(host, window), MouseButton.Right);
            Assert.True(host.ContextMenu.IsOpen);
            Assert.Empty(browser.SelectedItems);
            Assert.Equal(2, other.SelectedItemCount);
            Assert.Equal(FolderActions, VisibleActions(host.ContextMenu));
        }
        finally { window.Close(); }
    }
}
