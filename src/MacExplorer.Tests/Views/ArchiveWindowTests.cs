using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Dialogs;
using MacExplorer.Services;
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
}
