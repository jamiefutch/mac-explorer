using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MacExplorer.Models;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using MacExplorer.Views;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Views;

public sealed class AccessProblemTests
{
    private static async Task<(ExplorerFixture Fixture, FileBrowserViewModel Browser)> DeniedAsync(bool privacy)
    {
        var fixture = new ExplorerFixture();
        fixture.Listings[fixture.Root] = [fixture.File("a.txt")];
        fixture.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(fixture.Folder("Mail"), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UnauthorizedAccessException("denied"));
        var browser = fixture.Browser();
        browser.ShowStatusMessages = false;
        browser.DescribeAccess = _ => new AccessProblem("No access", "Because.", privacy);
        await browser.NavigateToAsync(fixture.Root);
        await browser.NavigateToAsync(fixture.Folder("Mail"));
        return (fixture, browser);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePaneExplainsAProtectedFolderInPlaceOfTheList(bool privacy)
    {
        var (fixture, browser) = await DeniedAsync(privacy);
        var pane = new FolderPaneView { DataContext = browser };
        var window = new Window { Width = 700, Height = 400, Content = pane };
        var requested = 0;
        pane.PrivacySettingsRequested += (_, _) => requested++;
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(fixture.Folder("Mail"), browser.CurrentPath);
            Assert.Empty(browser.Files);
            Assert.False(browser.ShowEmptyState);
            Assert.True(pane.FindControl<StackPanel>("AccessMessage")!.IsVisible);
            var title = pane.FindControl<TextBlock>("AccessTitle")!;
            Assert.Equal("No access", title.Text);
            Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(title));
            var settings = pane.FindControl<Button>("PrivacySettings")!;
            Assert.Equal(privacy, settings.IsVisible);
            settings.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, requested);

            await browser.GoBackCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(pane.FindControl<StackPanel>("AccessMessage")!.IsVisible);
            Assert.Single(browser.Files);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task TryAgainStaysInTheFolderUntilItOpens()
    {
        var (fixture, browser) = await DeniedAsync(true);
        await browser.RefreshCommand.ExecuteAsync(null);
        Assert.NotNull(browser.AccessProblem);
        Assert.Equal(fixture.Folder("Mail"), browser.CurrentPath);

        fixture.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(fixture.Folder("Mail"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FileSystemObject[] { fixture.File("Mail/b.txt") });
        await browser.RefreshCommand.ExecuteAsync(null);
        Assert.Null(browser.AccessProblem);
        Assert.Equal("b.txt", Assert.Single(browser.Files).Name);
    }

    [Fact]
    public void OrdinaryPermissionsDoNotMentionFullDiskAccess()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root") return;
        using var temp = new TemporaryDirectory();
        var folder = temp.Folder("private");
        File.SetUnixFileMode(folder, UnixFileMode.None);
        try
        {
            var problem = FolderAccess.Describe(folder);
            Assert.False(problem.CanAllowInSettings);
            Assert.DoesNotContain("Full Disk Access", problem.Message);
        }
        finally { File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
    }
}
