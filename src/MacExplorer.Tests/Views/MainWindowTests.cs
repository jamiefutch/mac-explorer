using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Input;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using MacExplorer.Views;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Views;

public class MainWindowTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnterInAddressNavigatesAndKeepsFocus(bool rightPaneSelected)
    {
        var fixture = new ExplorerFixture();
        var left = fixture.Browser();
        var right = fixture.Browser();
        await left.NavigateToAsync(fixture.Root);
        await right.NavigateToAsync(fixture.Root);
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right)
            { IsDualPaneVisible = true };
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var pane = window.FindControl<FolderPaneView>(rightPaneSelected ? "RightPane" : "LeftPane")!;
            var address = pane.FindControl<TextBox>("PaneAddressTextBox")!;
            var browser = rightPaneSelected ? right : left;
            var other = rightPaneSelected ? left : right;
            var target = fixture.Folder("destination");
            Assert.True(address.Focus());
            Dispatcher.UIThread.RunJobs();
            address.Text = target;

            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(target, browser.CurrentPath);
            Assert.Equal(fixture.Root, other.CurrentPath);
            Assert.Equal(target, address.Text);
            Assert.True(address.IsFocused);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task OpenWindowsApplyAndRemoveRexControlStyles()
    {
        var fixture = new ExplorerFixture();
        var browser = fixture.Browser();
        await browser.NavigateToAsync(fixture.Root);
        var rightBrowser = fixture.Browser();
        await rightBrowser.NavigateToAsync(fixture.Root);
        var vm = new MainWindowViewModel(browser, new SidebarViewModel(), Mock.Of<IDualPaneService>(), browser, rightBrowser)
            { IsDualPaneVisible = true };
        var window = new MainWindow(vm);
        var secondEditor = new TextBox { Text = "Second window" };
        var second = new Window { Content = secondEditor };
        var directory = Directory.CreateTempSubdirectory("MacExplorer-theme-");
        var settings = new SettingsService(directory.FullName);
        var themes = new ThemeService(Application.Current!, new ExplorerLocations(), settings, directory.FullName);
        try
        {
            window.Show();
            second.Show();
            Dispatcher.UIThread.RunJobs();
            var pane = window.FindControl<FolderPaneView>("LeftPane")!;
            var address = pane.FindControl<TextBox>("PaneAddressTextBox")!;
            var details = pane.FindControl<DataGrid>("Details")!;
            var inactiveDetails = window.FindControl<FolderPaneView>("RightPane")!.FindControl<DataGrid>("Details")!;
            var activeTab = window.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("explorerTab"));
            var initialSelection = Assert.IsAssignableFrom<ISolidColorBrush>(address.SelectionBrush).Color;

            foreach (var id in new[] { "rex-abyssal-trench", "rex-alpine-milk", "rex-neon-arcade", "rex-silver-point-dark", "rex-silver-point-light" })
            {
                themes.Select(id);
                Dispatcher.UIThread.RunJobs();
                var colors = themes.Themes.Single(theme => theme.Id == id).Colors;
                void Check(string role, IBrush? brush) =>
                    Assert.Equal(Color.Parse(colors[role]), Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color);
                Check("Chrome", window.Background);
                Check("Surface", details.Background);
                Check("Chrome", inactiveDetails.Background);
                Check("Raised", activeTab.Background);
                Check("TextSelection", address.SelectionBrush);
                Check("OnTextSelection", secondEditor.SelectionForegroundBrush);
            }

            themes.Select("dark-modern");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(Color.Parse("#181818"), Assert.IsAssignableFrom<ISolidColorBrush>(activeTab.Background).Color);
            Assert.False(Application.Current!.Resources.ContainsKey("DataGridRowSelectedBackgroundBrush"));
            themes.Select("system");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(initialSelection, Assert.IsAssignableFrom<ISolidColorBrush>(address.SelectionBrush).Color);
        }
        finally
        {
            themes.Select("system");
            second.Close();
            window.Close();
            directory.Delete(recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData(0, "Details")]
    [InlineData(1, "List")]
    [InlineData(2, "Icons")]
    public async Task RexSelectedRowsUseThemedTextAndDimWhenFocusLeaves(int mode, string name)
    {
        var fixture = new ExplorerFixture();
        var file = fixture.File("selected.txt");
        fixture.Listings[fixture.Root] = new[] { file };
        var browser = fixture.Browser();
        await browser.NavigateToAsync(fixture.Root);
        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = mode, IsActive = true };
        var window = new Window { Content = pane, Width = 550, Height = 420 };
        var directory = Directory.CreateTempSubdirectory("MacExplorer-theme-");
        var themes = new ThemeService(Application.Current!, new ExplorerLocations(), new SettingsService(directory.FullName), directory.FullName);
        try
        {
            themes.Select("rex-alpine-milk");
            window.Show();
            var view = pane.FindControl<Control>(name)!;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            browser.SetSelectedItems(new[] { file });
            view.Focus();
            Dispatcher.UIThread.RunJobs();

            var label = view.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == file.Name);
            var colors = themes.Themes.Single(theme => theme.Id == themes.SelectedId).Colors;
            Color Foreground() => Assert.IsAssignableFrom<ISolidColorBrush>(label.Foreground).Color;
            var row = label.GetVisualAncestors().First(a => a is ListBoxItem or DataGridRow);
            var rowBackgrounds = row.GetVisualDescendants().Prepend(row).Select(visual => visual switch
            {
                Avalonia.Controls.Shapes.Shape shape => shape.Fill,
                Border border => border.Background,
                Panel panel => panel.Background,
                ContentPresenter presenter => presenter.Background,
                TemplatedControl control => control.Background,
                _ => null
            }).OfType<ISolidColorBrush>();
            Assert.Equal(Color.Parse(colors["OnSelected"]), Foreground());
            Assert.Contains(rowBackgrounds, brush => brush.Color == Color.Parse(colors["Selected"]));

            pane.FindControl<TextBox>("PaneAddressTextBox")!.Focus();
            Dispatcher.UIThread.RunJobs();
            Assert.NotEqual(Color.Parse(colors["OnSelected"]), Foreground());
            Assert.Contains(rowBackgrounds, brush => brush.Color == Color.Parse(colors["InactiveSelection"]));
            Assert.Same(file, Assert.Single(browser.SelectedItems));
        }
        finally
        {
            themes.Select("system");
            window.Close();
            directory.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task NavigationAndPaneControlsHaveAccessibleNames()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var right = f.Browser();
        await left.NavigateToAsync(f.Root);
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right);
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var leftPane = window.FindControl<FolderPaneView>("LeftPane");
            var rightPane = window.FindControl<FolderPaneView>("RightPane");
            Assert.NotNull(leftPane);
            Assert.NotNull(rightPane);
            Assert.Equal("Left folder pane", AutomationProperties.GetName(leftPane));
            Assert.Equal("Right folder pane", AutomationProperties.GetName(rightPane));
            var addressBars = new[]
            {
                leftPane!.FindControl<TextBox>("PaneAddressTextBox"),
                rightPane!.FindControl<TextBox>("PaneAddressTextBox")
            };
            Assert.All(addressBars, textBox =>
            {
                Assert.NotNull(textBox);
                Assert.Equal("Folder location", AutomationProperties.GetName(textBox));
            });
            Assert.Null(window.FindControl<TextBox>("AddressTextBox"));
            var homeItem = window.GetVisualDescendants().OfType<Grid>()
                .First(grid => AutomationProperties.GetName(grid) == "Home");
            Assert.Equal("Home", AutomationProperties.GetName(homeItem));
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(960)]
    [InlineData(1280)]
    [InlineData(1600)]
    public async Task PaneWidthsUseAllAvailableSpaceAndSplitEvenlyAtTargetWindowWidths(int width)
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var right = f.Browser();
        await left.NavigateToAsync(f.Root);
        await right.NavigateToAsync(f.Folder("right"));
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right);
        var window = new MainWindow(vm) { Width = width, Height = 820 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var leftPane = window.FindControl<FolderPaneView>("LeftPane")!;
            var rightPane = window.FindControl<FolderPaneView>("RightPane")!;
            Assert.False(rightPane.IsVisible);
            var singleWidth = leftPane.Bounds.Width;
            Assert.True(singleWidth > width - 240, "Single pane should not reserve a hidden right-hand column.");
            Assert.True(singleWidth < width);
            vm.IsDualPaneVisible = true;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(rightPane.IsVisible);
            Assert.True(leftPane.Bounds.Width > 300);
            Assert.InRange(System.Math.Abs(leftPane.Bounds.Width - rightPane.Bounds.Width), 0, 1);
            Assert.InRange(System.Math.Abs(singleWidth - leftPane.Bounds.Width - rightPane.Bounds.Width - 5), 0, 2);
            vm.ActivateBrowser(right);
            vm.IsDualPaneVisible = false;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Same(left, vm.ActiveBrowser);
            Assert.False(rightPane.IsVisible);
            Assert.InRange(System.Math.Abs(singleWidth - leftPane.Bounds.Width), 0, 1);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(0, "Details")]
    [InlineData(1, "List")]
    [InlineData(2, "Icons")]
    public async Task SelectAllUsesFocusedPaneButDoesNotHijackTextEditorSelection(int mode, string selectorName)
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var right = f.Browser();
        f.Listings[f.Root] = new FileSystemObject[] { f.File("left-one.txt"), f.File("left-two.txt") };
        var rightPath = f.Folder("right");
        f.Listings[rightPath] = new FileSystemObject[] { f.File("right/one.txt"), f.File("right/two.txt") };
        await left.NavigateToAsync(f.Root);
        await right.NavigateToAsync(rightPath);
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right)
            { IsDualPaneVisible = true };
        left.ViewModeIndex = right.ViewModeIndex = mode;
        var window = new MainWindow(vm);
        var primary = ExplorerShortcuts.IsMacOS ? RawInputModifiers.Meta : RawInputModifiers.Control;
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var rightPane = window.FindControl<FolderPaneView>("RightPane")!;
            var selector = rightPane.FindControl<Control>(selectorName)!;
            Assert.Equal(mode, rightPane.ViewModeIndex);
            Assert.True(selector.IsEffectivelyVisible);
            Assert.True(selector.Focusable);
            Assert.True(selector.Focus());
            Assert.Same(right, vm.ActiveBrowser);
            window.KeyPressQwerty(PhysicalKey.A, primary);
            window.KeyReleaseQwerty(PhysicalKey.A, primary);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(right, vm.ActiveBrowser);
            Assert.Equal(2, right.SelectedItemCount);
            Assert.Equal(2, selector is DataGrid grid ? grid.SelectedItems.Count : ((ListBox)selector).SelectedItems!.Count);
            Assert.Empty(left.SelectedItems);
            var search = window.FindControl<TextBox>("SearchTextBox")!;
            Assert.True(search.Focus());
            // No query avoids starting a debounce; the distinction is focus, not text contents.
            right.SetSelectedItems(new[] { right.Files.First() });
            window.KeyPressQwerty(PhysicalKey.A, primary);
            window.KeyReleaseQwerty(PhysicalKey.A, primary);
            Dispatcher.UIThread.RunJobs();
            Assert.Single(right.SelectedItems);
            f.Clipboard.Verify(x => x.CopyAsync(It.IsAny<System.Collections.Generic.IEnumerable<string>>()), Times.Never);
            window.KeyPressQwerty(PhysicalKey.C, primary);
            window.KeyReleaseQwerty(PhysicalKey.C, primary);
            f.Clipboard.Verify(x => x.CopyAsync(It.IsAny<System.Collections.Generic.IEnumerable<string>>()), Times.Never);
            window.KeyPressQwerty(PhysicalKey.L, primary);
            window.KeyReleaseQwerty(PhysicalKey.L, primary);
            Dispatcher.UIThread.RunJobs();
            var address = rightPane.FindControl<TextBox>("PaneAddressTextBox")!;
            Assert.True(address.IsFocused);
            Assert.Equal(right.CurrentPath, address.Text);
            Assert.Equal(address.Text!.Length, System.Math.Abs(address.SelectionEnd - address.SelectionStart));
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(selector.IsKeyboardFocusWithin);
            window.KeyPressQwerty(PhysicalKey.S, primary);
            window.KeyReleaseQwerty(PhysicalKey.S, primary);
            Assert.True(search.IsFocused);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.True(selector.IsKeyboardFocusWithin);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AltArrowsInTextEditorDoNotNavigate(bool addressEditor)
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var right = f.Browser();
        await left.NavigateToAsync(f.Root);
        var current = f.Folder("current");
        await left.NavigateToAsync(current);
        await left.NavigateToAsync(f.Folder("forward"));
        await left.GoBackCommand.ExecuteAsync(null);
        Assert.True(left.CanGoBack);
        Assert.True(left.CanGoForward);
        Assert.True(left.CanGoUp);
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right);
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var editor = addressEditor
                ? window.FindControl<FolderPaneView>("LeftPane")!.FindControl<TextBox>("PaneAddressTextBox")!
                : window.FindControl<TextBox>("SearchTextBox")!;
            Assert.True(editor.Focus());
            f.FileSystem.Invocations.Clear();
            foreach (var key in new[] { PhysicalKey.ArrowLeft, PhysicalKey.ArrowRight, PhysicalKey.ArrowUp })
            {
                window.KeyPressQwerty(key, RawInputModifiers.Alt);
                window.KeyReleaseQwerty(key, RawInputModifiers.Alt);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(current, left.CurrentPath);
                Assert.True(editor.IsFocused);
            }
            f.FileSystem.Verify(x => x.GetFileSystemObjectsAsync(It.IsAny<string>(), It.IsAny<System.Threading.CancellationToken>()), Times.Never);
            Assert.True(left.CanGoBack);
            Assert.True(left.CanGoForward);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AlreadySelectedSidebarItemActivatesTargetActivePaneExactlyOnce(bool keyboard)
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var right = f.Browser();
        await left.NavigateToAsync(f.Root);
        await right.NavigateToAsync(f.Root);
        var sidebarVm = new SidebarViewModel();
        sidebarVm.Items.Clear();
        var target = new SidebarItem { Name = "Target", Path = f.Root, ItemType = SidebarItemType.Folder };
        sidebarVm.Items.Add(target);
        var vm = new MainWindowViewModel(left, sidebarVm, Mock.Of<IDualPaneService>(), left, right)
            { IsDualPaneVisible = true };
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            vm.ActivateBrowser(right);
            var sidebar = window.GetVisualDescendants().OfType<ListBox>().Single(x => x.Classes.Contains("sidebar"));
            Assert.Same(target, sidebar.SelectedItem);
            Assert.Same(target, vm.SelectedSidebarItem);
            var refreshed = f.File("fresh.txt");
            f.Listings[f.Root] = new FileSystemObject[] { refreshed };
            f.FileSystem.Invocations.Clear();
            Assert.True(sidebar.ContainerFromIndex(0)!.Focus());
            // Focus on sidebar chrome must preserve the last active folder pane.
            Assert.Same(right, vm.ActiveBrowser);
            if (keyboard)
            {
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            }
            else
            {
                var row = sidebar.ContainerFromIndex(0)!;
                var point = row.TranslatePoint(new Avalonia.Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
            }
            Dispatcher.UIThread.RunJobs();
            Assert.Same(right, vm.ActiveBrowser);
            Assert.Same(refreshed, Assert.Single(right.Files));
            Assert.Empty(left.Files);
            Assert.Same(target, sidebar.SelectedItem);
            f.FileSystem.Verify(x => x.GetFileSystemObjectsAsync(f.Root, It.IsAny<System.Threading.CancellationToken>()), Times.Once);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task CopyCutAndPasteShortcutsAndMenusWorkWhenFocusIsOnSidebarOrToolbar()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var right = f.Browser();
        var sourceFile = f.File("report.txt");
        f.Listings[f.Root] = new FileSystemObject[] { sourceFile };
        var destination = f.Folder("destination");
        await left.NavigateToAsync(f.Root);
        await right.NavigateToAsync(destination);
        var sidebarVm = new SidebarViewModel();
        sidebarVm.Items.Clear();
        var destSidebar = new SidebarItem { Name = "Destination", Path = destination, ItemType = SidebarItemType.Folder };
        sidebarVm.Items.Add(destSidebar);
        var vm = new MainWindowViewModel(left, sidebarVm, Mock.Of<IDualPaneService>(), left, right);
        var window = new MainWindow(vm);
        var primary = ExplorerShortcuts.IsMacOS ? RawInputModifiers.Meta : RawInputModifiers.Control;
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            left.SetSelectedItems(new[] { sourceFile });
            var copyButton = window.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == "Copy");
            Assert.True(copyButton.Focus());
            window.KeyPressQwerty(PhysicalKey.X, primary);
            window.KeyReleaseQwerty(PhysicalKey.X, primary);
            Dispatcher.UIThread.RunJobs();
            f.Clipboard.Verify(x => x.CutAsync(It.Is<System.Collections.Generic.IEnumerable<string>>(
                paths => paths.Single() == sourceFile.Path)), Times.Once);

            var sidebar = window.GetVisualDescendants().OfType<ListBox>().Single(x => x.Classes.Contains("sidebar"));
            Assert.True(sidebar.ContainerFromIndex(0)!.Focus());
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(destination, left.CurrentPath);

            window.KeyPressQwerty(PhysicalKey.V, primary);
            window.KeyReleaseQwerty(PhysicalKey.V, primary);
            Dispatcher.UIThread.RunJobs();
            f.Clipboard.Verify(x => x.PasteAsync(destination, It.IsAny<System.Threading.CancellationToken>(),
                It.IsAny<System.IProgress<PasteProgressEventArgs>?>(), It.IsAny<PasteConflictResolver?>(), It.IsAny<PasteSnapshot?>()), Times.Once);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ToggleHiddenFilesToolbarButtonTogglesSetting()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var right = f.Browser();
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right);
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var toggleButton = window.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == "Toggle hidden files");
            Assert.False(vm.ShowDotFiles);

            Assert.True(toggleButton.Command!.CanExecute(null));
            toggleButton.Command.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.ShowDotFiles);

            toggleButton.Command.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.ShowDotFiles);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task EscapeClearsMessagesOnlyWhenNotEditing()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var right = f.Browser();
        await left.NavigateToAsync(f.Root);
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right);
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var leftPane = window.FindControl<FolderPaneView>("LeftPane")!;
            var selector = leftPane.GetVisualDescendants().OfType<Control>()
                .First(c => (c is DataGrid or ListBox) && c.IsEffectivelyVisible);
            Assert.True(selector.Focus());

            await left.DeleteItemsAsync(new[] { f.File("trash.txt").Path });
            Dispatcher.UIThread.RunJobs();
            Assert.True(left.HasStatusMessage);
            Assert.True(left.HasCompletedOperations);

            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(string.Empty, left.StatusMessage);
            Assert.Empty(left.OperationHistory);
            Assert.False(left.HasCompletedOperations);

            // While a text editor has focus, Escape belongs to the editor.
            left.StatusMessage = "Still here";
            var search = window.FindControl<TextBox>("SearchTextBox")!;
            Assert.True(search.Focus());
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Still here", left.StatusMessage);

            // ComboBox focus also counts as editing; Escape must not clear.
            var viewCombo = window.GetVisualDescendants().OfType<ComboBox>().First();
            Assert.True(viewCombo.Focus());
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Still here", left.StatusMessage);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ToggleStatusMessagesToolbarButtonTogglesSettingAndVisibility()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var right = f.Browser();
        await left.NavigateToAsync(f.Root);
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right);
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var toggleButton = window.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == "Toggle status messages");
            var statusDock = window.FindControl<DockPanel>("StatusMessageDockPanel");
            var operationsBorder = window.FindControl<Border>("OperationsBorder");
            Assert.NotNull(statusDock);
            Assert.NotNull(operationsBorder);
            Assert.True(vm.ShowStatusMessages);
            Assert.True(statusDock.IsVisible);

            await left.DeleteItemsAsync(new[] { f.File("test.txt").Path });
            Dispatcher.UIThread.RunJobs();
            Assert.True(operationsBorder.IsVisible);

            Assert.True(toggleButton.Command!.CanExecute(null));
            toggleButton.Command.Execute(null);
            Dispatcher.UIThread.RunJobs();

            Assert.False(vm.ShowStatusMessages);
            Assert.False(statusDock.IsVisible);
            Assert.False(operationsBorder.IsVisible);

            toggleButton.Command.Execute(null);
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.ShowStatusMessages);
            Assert.True(statusDock.IsVisible);
            Assert.True(operationsBorder.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task QuickAccessShortcutTogglesSidebarFocusAndNeverFocusesSearch()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        f.Listings[f.Root] = new FileSystemObject[] { f.File("item.txt") };
        await left.NavigateToAsync(f.Root);
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, f.Browser());
        var window = new MainWindow(vm);
        var primary = ExplorerShortcuts.IsMacOS ? RawInputModifiers.Meta : RawInputModifiers.Control;
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var sidebar = window.FindControl<ListBox>("SidebarList")!;
            var leftPane = window.FindControl<FolderPaneView>("LeftPane")!;
            var leftSelector = leftPane.FindControl<DataGrid>("Details")!;
            var search = window.FindControl<TextBox>("SearchTextBox")!;
            Assert.True(leftSelector.Focus());
            Dispatcher.UIThread.RunJobs();

            window.KeyPressQwerty(PhysicalKey.E, primary | RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.E, primary | RawInputModifiers.Shift);
            Dispatcher.UIThread.RunJobs();

            Assert.True(sidebar.IsKeyboardFocusWithin);
            Assert.False(search.IsFocused);

            window.KeyPressQwerty(PhysicalKey.E, primary | RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.E, primary | RawInputModifiers.Shift);
            Dispatcher.UIThread.RunJobs();

            Assert.True(leftPane.IsKeyboardFocusWithin);
            Assert.False(search.IsFocused);

            Assert.True(search.Focus());
            window.KeyPressQwerty(PhysicalKey.E, primary | RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.E, primary | RawInputModifiers.Shift);
            Dispatcher.UIThread.RunJobs();

            Assert.True(sidebar.IsKeyboardFocusWithin);
            Assert.False(search.IsFocused);

            // The plain primary+E chord must still focus search (no Shift regression).
            Assert.True(leftSelector.Focus());
            window.KeyPressQwerty(PhysicalKey.E, primary);
            window.KeyReleaseQwerty(PhysicalKey.E, primary);
            Dispatcher.UIThread.RunJobs();
            Assert.True(search.IsFocused);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task FocusQuickAccessWithoutMatchingFolderSelectsFirstItemAndEnterOpensChosenItem()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        await left.NavigateToAsync(f.Root);
        var vm = new MainWindowViewModel(left, QuickAccess(f, "first", "second", "third"), Mock.Of<IDualPaneService>(), left, f.Browser());
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var sidebar = window.FindControl<ListBox>("SidebarList")!;
            Assert.True(window.FindControl<FolderPaneView>("LeftPane")!.FindControl<DataGrid>("Details")!.Focus());
            Assert.Equal(-1, sidebar.SelectedIndex);

            PressPrimary(window, PhysicalKey.Digit0);

            AssertSidebarLanding(sidebar, 0);
            Assert.Equal(f.Root, left.CurrentPath);

            Press(window, PhysicalKey.ArrowDown);
            AssertSidebarLanding(sidebar, 1);
            Assert.Equal(f.Root, left.CurrentPath);
            Press(window, PhysicalKey.Enter);
            Assert.Equal(f.Folder("second"), left.CurrentPath);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(3, 1)]
    [InlineData(80, 79)]
    public async Task FocusQuickAccessLandsOnCurrentFolderAndStaysThereWhenRepeated(int count, int current)
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        await left.NavigateToAsync(f.Folder($"item{current}"));
        var names = Enumerable.Range(0, count).Select(index => $"item{index}").ToArray();
        var vm = new MainWindowViewModel(left, QuickAccess(f, names), Mock.Of<IDualPaneService>(), left, f.Browser());
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var sidebar = window.FindControl<ListBox>("SidebarList")!;
            sidebar.ScrollIntoView(0);
            Dispatcher.UIThread.RunJobs();
            // The long list starts with the current folder's row outside the viewport.
            Assert.Equal(count <= 3, IsInSidebarViewport(sidebar, current));

            for (var press = 0; press < 2; press++)
            {
                PressPrimary(window, PhysicalKey.Digit0);
                AssertSidebarLanding(sidebar, current);
                Assert.Equal(f.Folder($"item{current}"), left.CurrentPath);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task FocusQuickAccessScrollsBackToUnrealizedFirstItem()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        await left.NavigateToAsync(f.Root);
        var names = Enumerable.Range(0, 80).Select(index => $"item{index}").ToArray();
        var vm = new MainWindowViewModel(left, QuickAccess(f, names), Mock.Of<IDualPaneService>(), left, f.Browser());
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var sidebar = window.FindControl<ListBox>("SidebarList")!;
            sidebar.ScrollIntoView(79);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(sidebar.ContainerFromIndex(0));

            PressPrimary(window, PhysicalKey.Digit0);

            AssertSidebarLanding(sidebar, 0);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FocusQuickAccessWorksFromTextEditorsWithoutChangingText(bool addressEditor)
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        await left.NavigateToAsync(f.Root);
        var vm = new MainWindowViewModel(left, QuickAccess(f, "first", "second"), Mock.Of<IDualPaneService>(), left, f.Browser());
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var editor = addressEditor
                ? window.FindControl<FolderPaneView>("LeftPane")!.FindControl<TextBox>("PaneAddressTextBox")!
                : window.FindControl<TextBox>("SearchTextBox")!;
            Assert.True(editor.Focus());
            editor.Text = "unfinished";
            Dispatcher.UIThread.RunJobs();

            PressPrimary(window, PhysicalKey.Digit0);

            AssertSidebarLanding(window.FindControl<ListBox>("SidebarList")!, 0);
            Assert.Equal("unfinished", editor.Text);
            Assert.Equal(f.Root, left.CurrentPath);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task FocusQuickAccessThenEnterNavigatesOnlyTheActiveRightPane()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var right = f.Browser();
        await left.NavigateToAsync(f.Root);
        await right.NavigateToAsync(f.Root);
        var vm = new MainWindowViewModel(left, QuickAccess(f, "first", "second"), Mock.Of<IDualPaneService>(), left, right)
            { IsDualPaneVisible = true };
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.FindControl<FolderPaneView>("RightPane")!.FindControl<DataGrid>("Details")!.Focus());
            Dispatcher.UIThread.RunJobs();
            Assert.Same(right, vm.ActiveBrowser);

            PressPrimary(window, PhysicalKey.Digit0);
            AssertSidebarLanding(window.FindControl<ListBox>("SidebarList")!, 0);
            Press(window, PhysicalKey.Enter);

            Assert.Same(right, vm.ActiveBrowser);
            Assert.Equal(f.Folder("first"), right.CurrentPath);
            Assert.Equal(f.Root, left.CurrentPath);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ToggleQuickAccessWithoutMatchingFolderLandsOnSelectedItem()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        await left.NavigateToAsync(f.Root);
        var vm = new MainWindowViewModel(left, QuickAccess(f, "first", "second"), Mock.Of<IDualPaneService>(), left, f.Browser());
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var pane = window.FindControl<FolderPaneView>("LeftPane")!;
            Assert.True(pane.FindControl<DataGrid>("Details")!.Focus());

            PressPrimary(window, PhysicalKey.E, RawInputModifiers.Shift);
            AssertSidebarLanding(window.FindControl<ListBox>("SidebarList")!, 0);
            Assert.Equal(f.Root, left.CurrentPath);

            PressPrimary(window, PhysicalKey.E, RawInputModifiers.Shift);
            Assert.True(pane.IsKeyboardFocusWithin);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ArrowKeysWalkEveryQuickAccessItemAfterEitherShortcut(bool toggle, bool startOnListedFolder)
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        // The real default items (Home, Desktop, Documents, ...), not a hand-built list.
        var sidebarVm = new SidebarViewModel(new ExplorerLocations
        {
            HomePath = f.Folder("home"), DesktopPath = f.Folder("desktop"), DocumentsPath = f.Folder("documents"),
            DownloadsPath = f.Folder("downloads"), PicturesPath = f.Folder("pictures"),
            MusicPath = f.Folder("music"), VideosPath = f.Folder("videos")
        });
        var start = startOnListedFolder ? 2 : 0;
        var origin = startOnListedFolder ? sidebarVm.Items[start].Path : f.Root;
        await left.NavigateToAsync(origin);
        var vm = new MainWindowViewModel(left, sidebarVm, Mock.Of<IDualPaneService>(), left, f.Browser());
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var sidebar = window.FindControl<ListBox>("SidebarList")!;
            Assert.True(window.FindControl<FolderPaneView>("LeftPane")!.FindControl<DataGrid>("Details")!.Focus());

            if (toggle) PressPrimary(window, PhysicalKey.E, RawInputModifiers.Shift);
            else PressPrimary(window, PhysicalKey.Digit0);
            AssertSidebarLanding(sidebar, start);

            for (var index = start + 1; index < sidebar.ItemCount; index++)
            {
                Press(window, PhysicalKey.ArrowDown);
                AssertSidebarLanding(sidebar, index);
            }
            for (var index = sidebar.ItemCount - 2; index >= 0; index--)
            {
                Press(window, PhysicalKey.ArrowUp);
                AssertSidebarLanding(sidebar, index);
            }
            Assert.Equal(origin, left.CurrentPath);

            Press(window, PhysicalKey.ArrowDown);
            Press(window, PhysicalKey.Enter);
            Assert.Equal(sidebarVm.Items[1].Path, left.CurrentPath);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ViewMenuIncludesFocusQuickAccessWithCatalogGesture()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        await left.NavigateToAsync(f.Root);
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, f.Browser());
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var view = NativeMenu.GetMenu(window)!.Items.OfType<NativeMenuItem>().Single(i => i.Header == "View").Menu!;
            var item = view.Items.OfType<NativeMenuItem>().Single(i => i.Header == "Focus Quick Access");
            Assert.Equal(ExplorerShortcuts.GetGesture(ExplorerAction.FocusQuickAccess), item.Gesture);
            Assert.True(item.IsEnabled);
        }
        finally { window.Close(); }
    }

    private static SidebarViewModel QuickAccess(ExplorerFixture fixture, params string[] names)
    {
        var sidebar = new SidebarViewModel();
        sidebar.Items.Clear();
        foreach (var name in names)
            sidebar.Items.Add(new SidebarItem { Name = name, Path = fixture.Folder(name), ItemType = SidebarItemType.Folder });
        return sidebar;
    }

    private static void PressPrimary(Window window, PhysicalKey key, RawInputModifiers extra = RawInputModifiers.None) =>
        Press(window, key, (ExplorerShortcuts.IsMacOS ? RawInputModifiers.Meta : RawInputModifiers.Control) | extra);

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static void AssertSidebarLanding(ListBox sidebar, int index)
    {
        Assert.Equal(index, sidebar.SelectedIndex);
        var container = sidebar.ContainerFromIndex(index);
        Assert.NotNull(container);
        Assert.True(container!.IsFocused);
        Assert.True(IsInSidebarViewport(sidebar, index));
    }

    private static bool IsInSidebarViewport(ListBox sidebar, int index) =>
        sidebar.ContainerFromIndex(index) is { } container
        && container.TranslatePoint(new Point(0, container.Bounds.Height / 2), sidebar) is { } point
        && point.Y >= 0 && point.Y <= sidebar.Bounds.Height;

    [AvaloniaFact]
    public async Task NativeMenuIncludesWindowMenuAfterViewWithStandardItems()
    {
        var fixture = new ExplorerFixture();
        var browser = fixture.Browser();
        await browser.NavigateToAsync(fixture.Root);
        var vm = new MainWindowViewModel(browser, new SidebarViewModel(), Mock.Of<IDualPaneService>(), browser, fixture.Browser());
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var root = NativeMenu.GetMenu(window);
            Assert.NotNull(root);
            var headers = root!.Items.OfType<NativeMenuItem>().Select(i => i.Header).ToList();
            var viewIdx = headers.IndexOf("View");
            var windowIdx = headers.IndexOf("Window");
            Assert.True(viewIdx >= 0 && windowIdx == viewIdx + 1, $"Expected Window menu right after View; got: {string.Join(", ", headers)}");

            var windowMenu = root.Items.OfType<NativeMenuItem>().Single(i => i.Header == "Window").Menu;
            Assert.NotNull(windowMenu);
            var itemHeaders = windowMenu!.Items.OfType<NativeMenuItem>().Select(i => i.Header).ToList();
            Assert.Contains("Minimize", itemHeaders);
            Assert.Contains("Zoom", itemHeaders);
            Assert.Contains("Enter Full Screen", itemHeaders);
            Assert.Contains("Show Previous Tab", itemHeaders);
            Assert.Contains("Show Next Tab", itemHeaders);
            Assert.Contains("Move Tab to New Window", itemHeaders);
            Assert.Contains("Bring All to Front", itemHeaders);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task GhosttyThemeAppliesToMainWindowControls()
    {
        var fixture = new ExplorerFixture();
        var browser = fixture.Browser();
        await browser.NavigateToAsync(fixture.Root);
        var vm = new MainWindowViewModel(browser, new SidebarViewModel(), Mock.Of<IDualPaneService>(), browser, fixture.Browser());
        var window = new MainWindow(vm);
        var directory = Directory.CreateTempSubdirectory("MacExplorer-ghostty-");
        var themes = new ThemeService(Application.Current!, new ExplorerLocations(), new SettingsService(directory.FullName),
            directory.FullName, enableLocalGhosttyDiscovery: false);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            themes.Select("ghostty-catppuccin-mocha");
            Dispatcher.UIThread.RunJobs();

            var colors = themes.Themes.Single(t => t.Id == "ghostty-catppuccin-mocha").Colors;
            Assert.Equal(Color.Parse(colors["Chrome"]), Assert.IsAssignableFrom<ISolidColorBrush>(window.Background).Color);
            var details = window.FindControl<FolderPaneView>("LeftPane")!.FindControl<DataGrid>("Details")!;
            Assert.Equal(Color.Parse(colors["Surface"]), Assert.IsAssignableFrom<ISolidColorBrush>(details.Background).Color);
        }
        finally
        {
            themes.Select("system");
            window.Close();
            directory.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task ThemeListSupportsUpDownNavigationAndEnterCommit()
    {
        var fixture = new ExplorerFixture();
        var browser = fixture.Browser();
        await browser.NavigateToAsync(fixture.Root);
        var directory = Directory.CreateTempSubdirectory("MacExplorer-theme-nav-");
        var themes = new ThemeService(Application.Current!, new ExplorerLocations(), new SettingsService(directory.FullName),
            directory.FullName, enableLocalGhosttyDiscovery: false);
        App.Themes = themes;
        var vm = new MainWindowViewModel(browser, new SidebarViewModel(), Mock.Of<IDualPaneService>(), browser, fixture.Browser());
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.OpenThemeMenu();
            Dispatcher.UIThread.RunJobs();

            var filterBox = window.ThemeFilterBox!;
            var listBox = window.ThemeListBox!;
            Assert.True(listBox.ItemCount >= 3);
            Assert.Equal(0, listBox.SelectedIndex);

            filterBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down });
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, listBox.SelectedIndex);

            filterBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down });
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, listBox.SelectedIndex);

            filterBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Up });
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, listBox.SelectedIndex);

            listBox.Focus();
            Dispatcher.UIThread.RunJobs();
            listBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down });
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, listBox.SelectedIndex);

            listBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Up });
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, listBox.SelectedIndex);

            var expectedId = themes.Catalog[0].Id;
            listBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(expectedId, themes.SelectedId);
        }
        finally
        {
            themes.Select("system");
            App.Themes = null;
            window.Close();
            directory.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task DriveRowsAppearAndDisappearWhileTheWindowIsOpen()
    {
        var f = new ExplorerFixture();
        var usb = Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, "Volumes", "Music");
        var monitor = new FakeVolumeMonitor();
        var browser = f.Browser();
        await browser.NavigateToAsync(f.Root);
        var vm = new MainWindowViewModel(browser, new SidebarViewModel(new ExplorerLocations(), monitor),
            Mock.Of<IDualPaneService>(), browser, f.Browser());
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var sidebar = window.FindControl<ListBox>("SidebarList")!;
            var count = sidebar.ItemCount;

            await Task.Run(() => monitor.Set(usb));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(count + 1, sidebar.ItemCount);
            var drive = vm.SidebarViewModel.Items.Single(item => item.ItemType == SidebarItemType.Drive);
            var row = sidebar.ContainerFromItem(drive)!;
            Assert.Equal("Music", row.GetVisualDescendants().OfType<TextBlock>().Single(text => text.IsVisible).Text);
            var icon = row.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
            Assert.Equal(new MacExplorer.Converters.ExplorerIconConverter().Convert(drive, typeof(Geometry), null,
                System.Globalization.CultureInfo.InvariantCulture), icon.Data);
            await vm.ActivateSidebarItemCommand.ExecuteAsync(drive);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(drive, sidebar.SelectedItem);

            await Task.Run(() => monitor.Set());
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(count, sidebar.ItemCount);
            Assert.Null(sidebar.SelectedItem);
            Assert.Equal(Path.GetDirectoryName(usb), browser.CurrentPath);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DriveRowsShowFreeSpaceAndOfferEjectByPointerAndKeyboard()
    {
        var f = new ExplorerFixture();
        f.Listings[f.Root] = new FileSystemObject[] { f.File("notes.txt") };
        var usb = new VolumeInfo("USB", Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, "Volumes", "USB"), 3L << 30, DriveEjection.Umount);
        var monitor = new FakeVolumeMonitor();
        monitor.SetVolumes(usb, usb with { Name = "Windows", Path = usb.Path + "2", FreeBytes = null, Ejection = DriveEjection.None });
        var ejector = new Mock<IDriveEjector>();
        ejector.Setup(x => x.EjectAsync(usb)).ReturnsAsync(new EjectResult(EjectOutcome.Succeeded));
        var browser = f.Browser();
        await browser.NavigateToAsync(f.Root);
        var vm = new MainWindowViewModel(browser, new SidebarViewModel(new ExplorerLocations(), monitor),
            Mock.Of<IDualPaneService>(), browser, f.Browser(), driveEjector: ejector.Object);
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var sidebar = window.FindControl<ListBox>("SidebarList")!;
            var menu = sidebar.ContextMenu!;
            var eject = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Eject"));
            var drives = vm.SidebarViewModel.Items.Where(item => item.ItemType == SidebarItemType.Drive).ToArray();
            string[] Lines(SidebarItem item) => sidebar.ContainerFromItem(item)!.GetVisualDescendants().OfType<TextBlock>()
                .Where(text => text.IsVisible).Select(text => text.Text!).ToArray();
            Assert.Equal(new[] { "USB", 3.ToString("N1", System.Globalization.CultureInfo.CurrentCulture) + " GB free" }, Lines(drives[0]));
            Assert.Equal(new[] { "Windows" }, Lines(drives[1]));

            foreach (var (item, expected) in new[] { (drives[0], true), (drives[1], false), (vm.SidebarViewModel.Items[0], false) })
            {
                var row = sidebar.ContainerFromItem(item)!;
                var point = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, MouseButton.Right);
                window.MouseUp(point, MouseButton.Right);
                Dispatcher.UIThread.RunJobs();
                Assert.True(menu.IsOpen);
                Assert.Equal(expected, eject.IsVisible);
                menu.Close();
                Dispatcher.UIThread.RunJobs();
            }

            void PressContextKeys()
            {
                window.KeyPressQwerty(PhysicalKey.F10, RawInputModifiers.Shift);
                window.KeyReleaseQwerty(PhysicalKey.F10, RawInputModifiers.Shift);
                Dispatcher.UIThread.RunJobs();
            }
            var paneMenu = window.FindControl<FolderPaneView>("LeftPane")!.FindControl<DataGrid>("Details")!.ContextMenu!;
            sidebar.SelectedItem = drives[0];
            Assert.True(sidebar.ContainerFromItem(drives[0])!.Focus());
            PressContextKeys();
            Assert.True(menu.IsOpen);
            Assert.True(eject.IsVisible);
            Assert.False(paneMenu.IsOpen);
            eject.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            ejector.Verify(x => x.EjectAsync(usb), Times.Once);
            Assert.Equal("\"USB\" was unmounted.", browser.StatusMessage);
            menu.Close();
            Dispatcher.UIThread.RunJobs();

            Assert.True(window.FindControl<FolderPaneView>("LeftPane")!.FindControl<DataGrid>("Details")!.Focus());
            PressContextKeys();
            Assert.True(paneMenu.IsOpen);
            Assert.False(menu.IsOpen);
        }
        finally { window.Close(); }
    }
}
