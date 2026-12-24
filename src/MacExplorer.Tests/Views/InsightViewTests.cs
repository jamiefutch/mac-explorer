using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Dialogs;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.Views;
using Xunit;

namespace MacExplorer.Tests.Views;

public class InsightViewTests
{
    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task MarksAppearInEveryPresentation(int viewMode)
    {
        var f = new ExplorerFixture();
        var browser = f.Browser();
        var file = f.File("a.txt");
        f.Listings[f.Root] = new FileSystemObject[] { file };
        await browser.NavigateToAsync(f.Root);
        var pane = new FolderPaneView { DataContext = browser, ViewModeIndex = viewMode };
        var window = new Window { Width = 900, Height = 500, Content = pane };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            file.GitStatus = GitFileStatus.Modified;
            file.Tags = new[] { new FinderTag("Red", 6) };
            browser.GitBranch = "trunk";
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Contains(pane.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "M" && text.IsEffectivelyVisible);
            Assert.Contains(pane.GetVisualDescendants().OfType<Ellipse>(), dot => dot.Fill is not null && dot.IsEffectivelyVisible);
            Assert.True(pane.FindControl<TextBlock>("GitBranchText")!.IsVisible);
        }
        finally { window.Close(); browser.Dispose(); }
    }

    [AvaloniaFact]
    public async Task DiskUsageRanksDrillsInAndReturnsTheOpenFolder()
    {
        using var temp = new TemporaryDirectory();
        var inner = temp.Folder("inner");
        File.WriteAllBytes(System.IO.Path.Combine(inner, "large"), new byte[5000]);
        File.WriteAllBytes(System.IO.Path.Combine(temp.Path, "small"), new byte[10]);
        var owner = new Window();
        owner.Show();
        try
        {
            var pending = new ExplorerDialogService(owner).ShowDiskUsageAsync(temp.Path);
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(owner.OwnedWindows);
            var list = dialog.GetVisualDescendants().OfType<ListBox>().Single();
            async Task<string[]> Names(string first)
            {
                for (var i = 0; i < 300 && (list.ItemsSource as IReadOnlyList<DiskUsageEntry>)?.FirstOrDefault()?.Name != first; i++)
                    await Task.Delay(10, TestContext.Current.CancellationToken);
                return ((IReadOnlyList<DiskUsageEntry>)list.ItemsSource!).Select(entry => entry.Name).ToArray();
            }
            Assert.Equal(new[] { "inner", "small" }, await Names("inner"));
            list.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
            Assert.Equal(new[] { "large" }, await Names("large"));
            dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Open Folder"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(inner, await pending);
        }
        finally { owner.Close(); }
    }
}
