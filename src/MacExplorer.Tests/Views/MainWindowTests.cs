using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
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
            var breadcrumbButtons = window.GetVisualDescendants().OfType<Button>()
                .Where(button => button.CommandParameter is BreadcrumbItem).ToArray();
            Assert.NotEmpty(breadcrumbButtons);
            Assert.All(breadcrumbButtons, button => Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(button))));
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
            { IsDualPaneVisible = true, ViewModeIndex = mode };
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
            var address = window.FindControl<TextBox>("AddressTextBox")!;
            Assert.True(vm.IsAddressEditing);
            Assert.True(address.IsFocused);
            Assert.Equal(right.CurrentPath, address.Text);
            Assert.Equal(address.Text!.Length, System.Math.Abs(address.SelectionEnd - address.SelectionStart));
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsAddressEditing);
            Assert.True(selector.IsKeyboardFocusWithin);
            window.KeyPressQwerty(PhysicalKey.F, primary);
            window.KeyReleaseQwerty(PhysicalKey.F, primary);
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
            if (addressEditor) vm.IsAddressEditing = true;
            var editor = window.FindControl<TextBox>(addressEditor ? "AddressTextBox" : "SearchTextBox")!;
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
                It.IsAny<System.IProgress<PasteProgressEventArgs>?>()), Times.Once);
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
    public async Task BackRestoresListingSelectionAndFocusWithRealFileSystem()
    {
        using var temp = new TemporaryDirectory();
        temp.Folder("docs");
        temp.File("docs/inside.txt");
        temp.File("readme.txt");
        var service = new FileSystemService();
        var f = new ExplorerFixture();
        var left = new FileBrowserViewModel(service, f.Clipboard.Object, f.Search.Object,
            new UndoRedoService(service));
        var right = new FileBrowserViewModel(service, f.Clipboard.Object, f.Search.Object,
            new UndoRedoService(service));
        await left.NavigateToAsync(temp.Path);
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, right);
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, vm.ViewModeIndex); // Details, the default presentation.

            // Double-click flow against the real filesystem listing: select, then open.
            var docs = System.IO.Path.Combine(temp.Path, "docs");
            var docsItem = left.Files.Single(x => x.Path == docs);
            left.SetSelectedItems(new[] { docsItem });
            await vm.OpenItemAsync(left, docsItem);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(docs, left.CurrentPath);
            Assert.Empty(left.SelectedItems);

            // Alt+Left through the window: the real keyboard Back path.
            window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
            window.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(temp.Path, left.CurrentPath);
            Assert.Equal(docs, left.SelectedFile?.Path);

            var leftPane = window.FindControl<FolderPaneView>("LeftPane")!;
            var details = leftPane.FindControl<DataGrid>("Details")!;
            var selected = details.SelectedItems.Cast<FileSystemObject>().ToArray();
            Assert.Single(selected);
            Assert.Equal(docs, selected[0].Path);
            // The restored row is the active item: focus returns to the listing.
            Assert.True(details.IsKeyboardFocusWithin);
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
}
