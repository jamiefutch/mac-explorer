using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;
using Path = Avalonia.Controls.Shapes.Path;

namespace MacExplorer.Tests.Views;

public class ToolbarLayoutTests
{
    [AvaloniaTheory]
    [InlineData(960)]
    [InlineData(1280)]
    public async Task ToolbarScrollBarStaysBelowButtonsBeforeAndAfterClick(double width)
    {
        var window = await CreateWindow(width);
        try
        {
            var refresh = ButtonNamed(window, "Refresh");
            var scroller = refresh.FindAncestorOfType<ScrollViewer>()!;
            var scrollBar = scroller.GetVisualDescendants().OfType<ScrollBar>()
                .Single(bar => bar.Orientation == Orientation.Horizontal);
            var items = ((Panel)scroller.Content!).Children;

            void CheckNoOverlap()
            {
                Assert.True(scrollBar.IsVisible);
                Assert.True(scrollBar.Bounds.Height > 0);
                Assert.True(items.Max(item => BoundsIn(item, window).Bottom) <= BoundsIn(scrollBar, window).Top);
                Assert.True(BoundsIn(scrollBar, window).Bottom <= BoundsIn(scroller, window).Bottom);
            }

            CheckNoOverlap();
            var center = BoundsIn(refresh, window).Center;
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            CheckNoOverlap();
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task SearchIconAndButtonsAreCenteredInsideSearchBox()
    {
        var window = await CreateWindow(960);
        try
        {
            var search = window.FindControl<TextBox>("SearchTextBox")!;
            search.Text = "report";
            Dispatcher.UIThread.RunJobs();
            var box = SearchBox(search);
            var boxBounds = BoundsIn(box, window);
            var save = ButtonNamed(window, "Save search");
            var cancel = ButtonNamed(window, "Cancel search");
            var icon = box.GetVisualDescendants().OfType<Path>().Single(path => path.Classes.Contains("searchIcon"));
            var cancelIcon = cancel.GetVisualDescendants().OfType<Path>().Single();

            foreach (var control in new Visual[] { icon, search, save, cancel, cancelIcon })
            {
                Assert.True(control.IsEffectivelyVisible);
                Assert.Equal(boxBounds.Center.Y, BoundsIn(control, window).Center.Y, 1);
                Assert.True(boxBounds.Contains(BoundsIn(control, window)));
            }

            Assert.Equal(BoundsIn(save, window).Height, BoundsIn(cancel, window).Height);
            Assert.True(BoundsIn(save, window).Right < BoundsIn(cancel, window).Left);
            var leftInset = BoundsIn(icon, window).Left - boxBounds.Left;
            var rightInset = boxBounds.Right - BoundsIn(cancelIcon, window).Right;
            Assert.Equal(leftInset, rightInset, 1.0);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("dark-modern", "Accent")]
    [InlineData("rex-abyssal-trench", "Focus")]
    [InlineData("ghostty-gruvbox-dark", "Focus")]
    public async Task FocusedSearchUsesOneThemedBorderAndNoInnerFill(string themeId, string borderRole)
    {
        var window = await CreateWindow(960);
        var directory = Directory.CreateTempSubdirectory("MacExplorer-toolbar-");
        var themes = new ThemeService(Application.Current!, new ExplorerLocations(), new SettingsService(directory.FullName), directory.FullName);
        try
        {
            themes.Select(themeId);
            var search = window.FindControl<TextBox>("SearchTextBox")!;
            var box = SearchBox(search);
            var colors = themes.Themes.Single(theme => theme.Id == themeId).Colors;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(Color.Parse(colors["Border"]), ColorOf(box.BorderBrush));

            Assert.True(search.Focus());
            Dispatcher.UIThread.RunJobs();

            var inner = search.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "PART_BorderElement");
            Assert.Equal(Color.Parse(colors[borderRole]), ColorOf(box.BorderBrush));
            Assert.Equal(default, inner.BorderThickness);
            Assert.Equal(0, ColorOf(inner.Background).A);
        }
        finally
        {
            themes.Select("system");
            window.Close();
            directory.Delete(recursive: true);
        }
    }

    private static async Task<MainWindow> CreateWindow(double width)
    {
        var fixture = new ExplorerFixture();
        var browser = fixture.Browser();
        await browser.NavigateToAsync(fixture.Root);
        var viewModel = new MainWindowViewModel(browser, new SidebarViewModel(), Mock.Of<IDualPaneService>(), browser, fixture.Browser());
        var window = new MainWindow(viewModel) { Width = width };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static Button ButtonNamed(Window window, string name) =>
        window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == name);

    private static Border SearchBox(TextBox search) =>
        search.GetVisualAncestors().OfType<Border>().First(border => border.Classes.Contains("searchBox"));

    private static Rect BoundsIn(Visual visual, Visual root) =>
        new Rect(visual.Bounds.Size).TransformToAABB(visual.TransformToVisual(root)!.Value);

    private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
}
