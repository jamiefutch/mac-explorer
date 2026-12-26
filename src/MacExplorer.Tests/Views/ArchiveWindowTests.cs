using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Dialogs;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using MacExplorer.Views;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Views;

public class ArchiveWindowTests
{
    [AvaloniaTheory]
    [InlineData("a.7z", true)]
    [InlineData("a.zip", true)]
    [InlineData("a.rar", false)]
    [InlineData("a.tar", false)]
    [InlineData("a.tar.gz", false)]
    [InlineData("a.tgz", false)]
    public async Task EditingButtonsAreEnabledOnlyForFormatsThatCanBeChanged(string name, bool editable)
    {
        var archive = new Mock<IArchiveService>();
        archive.Setup(x => x.IsAvailable).Returns(true);
        archive.Setup(x => x.ListAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ArchiveInfo(name, [new ArchiveEntry("inside.txt", 1, false, false, null, null)]));
        var owner = new Window();
        owner.Show();
        try
        {
            var open = new ExplorerDialogService(owner).ShowArchiveAsync("/tmp/" + name, archive.Object);
            Dispatcher.UIThread.RunJobs();
            var window = owner.OwnedWindows.Single();
            var buttons = window.GetVisualDescendants().OfType<Button>().ToDictionary(button => (string)button.Content!);

            Assert.DoesNotContain("Update…", buttons.Keys);
            Assert.True(buttons["Extract…"].IsEnabled);
            Assert.True(buttons["Extract all…"].IsEnabled);
            foreach (var label in new[] { "Add files…", "Add folder…", "Delete" })
            {
                Assert.Equal(editable, buttons[label].IsEnabled);
                Assert.Equal(!editable, ToolTip.GetTip(buttons[label]) is string);
                Assert.Equal(!editable, ToolTip.GetShowOnDisabled(buttons[label]));
            }
            window.Close();
            await open;
        }
        finally { owner.Close(); }
    }

    private static void Click(Window window, string label) => window.GetVisualDescendants().OfType<Button>()
        .Single(button => Equals(button.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task<Window> WaitForAsync(Window owner, Func<Window, bool> matches)
    {
        for (var i = 0; i < 300 && !owner.OwnedWindows.Any(matches); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Dispatcher.UIThread.RunJobs();
        return owner.OwnedWindows.Single(matches);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 300 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Assert.True(condition());
    }

    private static bool HasButton(Window window, string label) =>
        window.GetVisualDescendants().OfType<Button>().Any(button => Equals(button.Content, label));

    private static Mock<IArchiveService> AskingArchive(List<IReadOnlyList<string>?> selections)
    {
        var archive = new Mock<IArchiveService>();
        archive.Setup(x => x.IsAvailable).Returns(true);
        archive.Setup(x => x.ListAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ArchiveInfo("a.zip", [new ArchiveEntry("inside.txt", 1, false, false, null, null)]));
        archive.Setup(x => x.ExtractAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>?>(), It.IsAny<string>(),
                It.IsAny<ArchiveConflictResolver?>(), It.IsAny<IProgress<ArchiveProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, IReadOnlyList<string>? selected, string _, ArchiveConflictResolver? resolve, IProgress<ArchiveProgress>? _, CancellationToken token) =>
            {
                selections.Add(selected);
                var action = await resolve!(["inside.txt"], token);
                if (action == PasteConflictAction.Cancel) throw new OperationCanceledException();
                return new ArchiveExtraction((int)action + 10, 1);
            });
        return archive;
    }

    [AvaloniaTheory]
    [InlineData("Extract…", "Replace", "Extracted 11 files, skipped 1 that already existed")]
    [InlineData("Extract…", "Skip", "Extracted 12 files, skipped 1 that already existed")]
    [InlineData("Extract all…", "Keep both", "Extracted 10 files, skipped 1 that already existed")]
    [InlineData("Extract all…", "Cancel", "Extraction cancelled")]
    public async Task BothExtractButtonsAskAndShowTheResult(string extract, string choice, string expected)
    {
        var selections = new List<IReadOnlyList<string>?>();
        var owner = new Window();
        owner.Show();
        try
        {
            var open = new ExplorerDialogService(owner).ShowArchiveAsync("/tmp/a.zip", AskingArchive(selections).Object);
            var window = await WaitForAsync(owner, window => HasButton(window, "Extract all…"));
            window.GetVisualDescendants().OfType<ListBox>().Single().SelectedIndex = 0;
            Click(window, extract);
            Click(await WaitForAsync(owner, other => other != window && HasButton(other, "Extract")), "Extract");
            var question = await WaitForAsync(owner, other => HasButton(other, "Keep both"));
            Assert.Contains(question.GetVisualDescendants().OfType<TextBlock>(), text => text.Text?.Contains("not moved to Trash", StringComparison.Ordinal) == true);
            Click(question, choice);
            await WaitUntilAsync(() => window.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == expected));
            Assert.Equal(extract == "Extract…" ? new[] { "inside.txt" } : null, Assert.Single(selections));
            window.Close();
            await open;
        }
        finally { owner.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("Skip", "Extracted 12 files, skipped 1 that already existed")]
    [InlineData("Cancel", "Extraction cancelled")]
    public async Task TheContextMenuExtractionAsksAndShowsTheResult(string choice, string expected)
    {
        var fixture = new ExplorerFixture();
        var left = fixture.Browser();
        var viewModel = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, fixture.Browser(),
            locations: new ExplorerLocations { LiveRefreshEnabled = false }, browserFactory: fixture.Browser, archiveService: AskingArchive([]).Object);
        await left.NavigateToAsync(fixture.Root);
        var window = new MainWindow(viewModel);
        window.Show();
        try
        {
            left.SetSelectedItems([fixture.File("a.zip")]);
            var extract = viewModel.ExtractArchiveAsync(left);
            Click(await WaitForAsync(window, other => HasButton(other, "Extract")), "Extract");
            Click(await WaitForAsync(window, other => HasButton(other, "Keep both")), choice);
            await extract;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(expected, left.StatusMessage);
            Assert.Empty(window.OwnedWindows);
        }
        finally { window.Close(); }
    }
}
