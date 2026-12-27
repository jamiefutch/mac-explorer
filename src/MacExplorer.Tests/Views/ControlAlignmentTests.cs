using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Dialogs;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using MacExplorer.Views;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Views;

public class ControlAlignmentTests
{
    private static void AssertAligned(Window window, int minimumButtons)
    {
        window.UpdateLayout();
        var buttons = window.GetVisualDescendants().OfType<Button>().Where(button => button.GetType() == typeof(Button) && button.IsEffectivelyVisible).ToArray();
        Assert.True(buttons.Length >= minimumButtons, $"Only {buttons.Length} buttons were found.");
        foreach (var button in buttons)
        {
            var content = button.GetVisualDescendants().OfType<ContentPresenter>().First().Child!;
            var center = content.TranslatePoint(new Point(content.Bounds.Width / 2, content.Bounds.Height / 2), button)!.Value;
            Assert.InRange(center.X - button.Bounds.Width / 2, -1, 1);
            Assert.InRange(center.Y - button.Bounds.Height / 2, -1, 1);
            if (window.Classes.Contains("explorerDialog") && !Equals(button.Content, "Up")) Assert.True(button.Bounds.Width >= 88);
        }
        foreach (var input in window.GetVisualDescendants().OfType<TextBox>().Where(input => !input.AcceptsReturn))
            Assert.Equal(VerticalAlignment.Center, input.VerticalContentAlignment);
        foreach (var check in window.GetVisualDescendants().OfType<CheckBox>()) Assert.Equal(VerticalAlignment.Center, check.VerticalContentAlignment);
    }

    public static TheoryData<string, int> Dialogs => new()
    {
        { "properties", 1 }, { "message", 1 }, { "rename", 2 }, { "batch", 2 }, { "delete", 2 }, { "stop", 2 }, { "conflict", 4 },
        { "archive", 7 }, { "extract", 3 }, { "create", 3 }, { "usage", 4 }, { "folder", 1 }
    };

    [AvaloniaTheory]
    [MemberData(nameof(Dialogs))]
    public async Task ButtonTextIsCenteredInEveryDialog(string name, int buttons)
    {
        using var temp = new TemporaryDirectory();
        var file = temp.File("a.txt", "x");
        var archive = new Mock<IArchiveService>();
        archive.Setup(x => x.IsAvailable).Returns(true);
        archive.Setup(x => x.ListAsync(It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<ArchivePassword?>()))
            .ReturnsAsync(new ArchiveInfo(file, [new ArchiveEntry("inside.txt", 1, false, false, null, null)]));
        var owner = new Window();
        owner.Show();
        try
        {
            var service = new ExplorerDialogService(owner);
            Task open = name switch
            {
                "properties" => service.ShowPropertiesAsync([file]),
                "message" => service.ShowMessageAsync("Title", "Message"),
                "rename" => service.EditNameAsync("Rename", "a.txt", "Rename", _ => Task.CompletedTask),
                "batch" => service.BatchRenameAsync([file, file + "2"], _ => Task.CompletedTask),
                "delete" => service.ConfirmPermanentDeleteAsync([file]),
                "stop" => service.ConfirmStopOperationsAsync(StopOperationScope.Window, true, () => { }),
                "conflict" => service.ResolveConflictAsync(new PasteConflict(file, file, 2), TestContext.Current.CancellationToken),
                "archive" => service.ShowArchiveAsync(file, archive.Object),
                "extract" => service.PromptArchiveDestinationAsync(file),
                "create" => service.PromptArchiveCreationAsync("a", false),
                "usage" => service.ShowDiskUsageAsync(temp.Path),
                _ => service.PickFolderAsync([temp.Path], () => { })
            };
            Dispatcher.UIThread.RunJobs();
            var dialog = owner.OwnedWindows.Single();
            AssertAligned(dialog, buttons);
            if (name == "archive")
                Assert.Single(dialog.GetVisualDescendants().OfType<StackPanel>().Single(panel => panel.Classes.Contains("actions")).Children.Select(child => child.Bounds.Width).Distinct());
            dialog.Close();
            await open;
        }
        finally { owner.Close(); }
    }

    [AvaloniaFact]
    public async Task ButtonContentIsCenteredInTheMainWindow()
    {
        var f = new ExplorerFixture();
        var left = f.Browser();
        var viewModel = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, f.Browser(),
            locations: new ExplorerLocations { LiveRefreshEnabled = false }, browserFactory: f.Browser);
        await left.NavigateToAsync(f.Root);
        var window = new MainWindow(viewModel) { Width = 1700 };
        window.Show();
        try
        {
            left.IsFilterVisible = true;
            left.SearchQuery = "a";
            Dispatcher.UIThread.RunJobs();
            AssertAligned(window, 20);
        }
        finally { window.Close(); left.Dispose(); }
    }
}
