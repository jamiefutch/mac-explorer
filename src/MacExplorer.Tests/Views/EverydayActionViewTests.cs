using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Dialogs;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using MacExplorer.Views;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Views;

public class EverydayActionViewTests
{
    private static Window OnlyDialog(Window owner)
    {
        Dispatcher.UIThread.RunJobs();
        return Assert.Single(owner.OwnedWindows);
    }
    private static Button Button(Window dialog, string label) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label));
    private static void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));

    [AvaloniaFact]
    public async Task ContextMenuItemsFollowTheSelectionEachTimeItOpens()
    {
        var f = new ExplorerFixture();
        var browser = f.Browser();
        f.Listings[f.Root] = new FileSystemObject[] { f.File("notes.txt"), f.File("bundle.zip"), new DirectoryItem(f.Folder("folder")) };
        await browser.NavigateToAsync(f.Root);
        var pane = new FolderPaneView { DataContext = browser };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            string[] Open(string? name)
            {
                browser.SetSelectedItems(browser.Files.Where(file => file.Name == name));
                Dispatcher.UIThread.RunJobs();
                Assert.True(pane.OpenSelectionContextMenu());
                var menu = pane.FindControl<DataGrid>("Details")!.ContextMenu!;
                var names = menu.Items.OfType<MenuItem>().Where(item => item.IsVisible).Select(item => AutomationProperties.GetName(item)!).ToArray();
                menu.Close();
                Dispatcher.UIThread.RunJobs();
                return names;
            }
            Assert.DoesNotContain("Create Archive…", Open(null));
            var zip = Open("bundle.zip");
            Assert.Contains("Extract Archive…", zip);
            Assert.Contains("Create Archive…", zip);
            Assert.DoesNotContain("Open in New Tab", zip);
            var folder = Open("folder");
            Assert.Contains("Open in New Tab", folder);
            Assert.DoesNotContain("Extract Archive…", folder);
            Assert.DoesNotContain("Extract Archive…", Open("notes.txt"));
        }
        finally { window.Close(); browser.Dispose(); }
    }

    [AvaloniaFact]
    public async Task FilterShortcutFocusesTheFilterAndEscapeClearsIt()
    {
        var f = new ExplorerFixture();
        f.Listings[f.Root] = new FileSystemObject[] { f.File("a.txt"), f.File("b.txt") };
        var left = f.Browser();
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, f.Browser());
        await left.NavigateToAsync(f.Root);
        var window = new MainWindow(vm);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.KeyPressQwerty(PhysicalKey.F, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
            var filter = window.FindControl<FolderPaneView>("LeftPane")!.FindControl<TextBox>("FilterTextBox")!;
            Assert.True(filter.IsFocused);
            window.KeyTextInput("b");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("b.txt", Assert.Single(left.Files).Name);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(left.IsFilterVisible);
            Assert.Equal(2, left.Files.Count);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ConflictDialogReturnsTheChoiceAndCancelsWithTheOperation()
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var dialogs = new ExplorerDialogService(owner);
            var conflict = new PasteConflict("/a/x.txt", "/b/x.txt", 2);
            var answer = dialogs.ResolveConflictAsync(conflict, CancellationToken.None);
            var dialog = OnlyDialog(owner);
            dialog.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;
            Click(Button(dialog, "Replace"));
            Assert.Equal(new PasteConflictDecision(PasteConflictAction.Replace, true), await answer);

            using var cancellation = new CancellationTokenSource();
            answer = dialogs.ResolveConflictAsync(conflict, cancellation.Token);
            OnlyDialog(owner);
            cancellation.Cancel();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(PasteConflictAction.Cancel, (await answer)!.Action);
        }
        finally { owner.Close(); }
    }

    [AvaloniaFact]
    public async Task BatchRenameDialogPreviewsAndBlocksInvalidNames()
    {
        using var temp = new TemporaryDirectory();
        var paths = new[] { Path.Combine(temp.Path, "a1.txt"), Path.Combine(temp.Path, "a2.txt") };
        foreach (var path in paths) File.WriteAllText(path, "");
        var owner = new Window();
        owner.Show();
        try
        {
            IReadOnlyList<BatchRenameItem>? applied = null;
            var pending = new ExplorerDialogService(owner).BatchRenameAsync(paths, plan => { applied = plan; return Task.CompletedTask; });
            var dialog = OnlyDialog(owner);
            var rename = Button(dialog, "Rename");
            TextBox Box(string name) => dialog.GetVisualDescendants().OfType<TextBox>().Single(box => AutomationProperties.GetName(box) == name);
            Assert.False(rename.IsEnabled);
            Box("Add before name").Text = "x/";
            Dispatcher.UIThread.RunJobs();
            Assert.False(rename.IsEnabled);
            Box("Add before name").Text = "x-";
            Dispatcher.UIThread.RunJobs();
            Assert.True(rename.IsEnabled);
            Click(rename);
            await pending;
            Assert.Equal(new[] { "x-a1.txt", "x-a2.txt" }, applied!.Select(item => item.NewName));
        }
        finally { owner.Close(); }
    }
}
