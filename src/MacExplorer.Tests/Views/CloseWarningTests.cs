using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacExplorer.Input;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.Views;

public class CloseWarningTests
{
    [AvaloniaFact]
    public async Task CommandWAsksWhenTheLeftPaneIsCopyingAndTheRightPaneIsActive()
    {
        using var setup = await Setup.CreateAsync();
        var token = await setup.StartPasteAsync(setup.ViewModel.LeftBrowser);
        setup.ViewModel.ActivateBrowser(setup.ViewModel.RightBrowser);
        Assert.True(ExplorerShortcuts.GetGesture(ExplorerAction.CloseTab) is { Key: Key.W });

        setup.Window.KeyPressQwerty(PhysicalKey.W,
            OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);
        await WaitAsync(() => setup.Questions.Length == 1);

        Assert.Equal(0, setup.ClosedCount);
        Assert.False(token.IsCancellationRequested);
        var question = setup.Questions.Single();
        Assert.Contains("Files are still being copied.", Texts(question));
        Assert.Contains("If you close this window now, the copy will stop and may be incomplete.", Texts(question));
        Assert.Equal("Keep Open", Buttons(question).Single(button => button.IsDefault).Content);

        setup.Window.Close();
        setup.Window.Close();
        await SettleAsync();
        Assert.Single(setup.Questions);

        Click(question, "Keep Open");
        await WaitAsync(() => setup.Questions.Length == 0);
        await SettleAsync();
        Assert.Equal(0, setup.ClosedCount);
        Assert.False(token.IsCancellationRequested);
        Assert.Empty(setup.Locations.SessionTabs);

        await setup.FinishPasteAsync();
    }

    [AvaloniaFact]
    public async Task StopAndCloseCancelsWaitsForTheCurrentItemAndClosesOnce()
    {
        using var setup = await Setup.CreateAsync();
        var token = await setup.StartPasteAsync(setup.ViewModel.LeftBrowser);
        setup.Window.Close();
        await WaitAsync(() => setup.Questions.Length == 1);

        Click(setup.Questions.Single(), "Stop and Close");
        await WaitAsync(() => token.IsCancellationRequested);
        await SettleAsync();
        Assert.Equal(0, setup.ClosedCount);

        setup.Window.Close();
        await SettleAsync();
        Assert.Empty(setup.Questions);
        Assert.Equal(0, setup.ClosedCount);
        Assert.Empty(setup.Locations.SessionTabs);

        await setup.FinishPasteAsync();
        await WaitAsync(() => setup.ClosedCount > 0);
        await SettleAsync();
        Assert.Equal(1, setup.ClosedCount);
        Assert.Single(setup.Locations.SessionTabs);
    }

    [AvaloniaTheory]
    [InlineData("Keep Open", 0)]
    [InlineData("Stop and Close", 1)]
    public async Task TheAnswerStillAppliesWhenTheCopyFinishesWhileTheQuestionIsOpen(string answer, int closed)
    {
        using var setup = await Setup.CreateAsync();
        await setup.StartPasteAsync(setup.ViewModel.LeftBrowser);
        setup.Window.Close();
        await WaitAsync(() => setup.Questions.Length == 1);

        await setup.FinishPasteAsync();
        await WaitAsync(() => !setup.ViewModel.HasRunningOperation);
        await SettleAsync();
        Assert.Equal(0, setup.ClosedCount);

        Click(setup.Questions.Single(), answer);
        await WaitAsync(() => setup.Questions.Length == 0 && setup.ClosedCount == closed);
        await SettleAsync();
        Assert.Equal(closed, setup.ClosedCount);
    }

    [AvaloniaFact]
    public async Task ABusyBackgroundTabIsAskedAboutWhenTheWindowCloses()
    {
        using var setup = await Setup.CreateAsync();
        var background = setup.ViewModel.ActiveTab;
        await setup.ViewModel.NewTabCommand.ExecuteAsync(null);
        Assert.NotSame(background, setup.ViewModel.ActiveTab);
        await setup.StartPasteAsync(background.RightBrowser);

        setup.Window.Close();
        await WaitAsync(() => setup.Questions.Length == 1);

        Assert.Equal(0, setup.ClosedCount);
        Click(setup.Questions.Single(), "Keep Open");
        await setup.FinishPasteAsync();
    }

    [AvaloniaFact]
    public async Task ClosingATabAsksAndLeavesOtherTabsAlone()
    {
        using var setup = await Setup.CreateAsync();
        var busy = setup.ViewModel.ActiveTab;
        await setup.ViewModel.NewTabCommand.ExecuteAsync(null);
        var idle = setup.ViewModel.ActiveTab;
        var token = await setup.StartPasteAsync(busy.LeftBrowser);
        Assert.True(setup.ViewModel.CloseTabCommand.CanExecute(busy));

        setup.ViewModel.CloseTabCommand.Execute(busy);
        await WaitAsync(() => setup.Questions.Length == 1);
        Assert.Contains("If you close this tab now, the copy will stop and may be incomplete.", Texts(setup.Questions.Single()));
        Click(setup.Questions.Single(), "Keep Open");
        await WaitAsync(() => setup.ViewModel.CloseTabCommand.CanExecute(busy) && setup.Questions.Length == 0);
        Assert.Contains(busy, setup.ViewModel.Tabs);
        Assert.False(token.IsCancellationRequested);

        setup.ViewModel.CloseTabCommand.Execute(busy);
        await WaitAsync(() => setup.Questions.Length == 1);
        Click(setup.Questions.Single(), "Stop and Close");
        await WaitAsync(() => token.IsCancellationRequested);
        await SettleAsync();
        Assert.Contains(busy, setup.ViewModel.Tabs);

        await setup.FinishPasteAsync();
        await WaitAsync(() => setup.ViewModel.Tabs.Count == 1);
        Assert.Same(idle, setup.ViewModel.Tabs.Single());
        Assert.Equal(0, setup.ClosedCount);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SearchingOrLoadingDoesNotAsk(bool searching)
    {
        using var setup = await Setup.CreateAsync();
        var pending = new TaskCompletionSource<IEnumerable<object>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var browser = setup.ViewModel.LeftBrowser;
        if (searching)
        {
            setup.Fixture.Search.Setup(x => x.SearchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>()))
                .Returns(pending.Task);
            browser.SearchQuery = "report";
        }
        else
        {
            setup.Fixture.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(setup.Fixture.Folder("slow"), It.IsAny<CancellationToken>()))
                .Returns(pending.Task);
            _ = browser.NavigateToAsync(setup.Fixture.Folder("slow"));
        }
        await WaitAsync(() => browser.IsBusy);
        Assert.True(setup.ViewModel.HasBusyTab);
        Assert.False(setup.ViewModel.HasRunningOperation);

        setup.Window.Close();

        Assert.Equal(1, setup.ClosedCount);
        pending.SetResult(Array.Empty<object>());
        await SettleAsync();
    }

    [AvaloniaFact]
    public async Task AnIdleWindowClosesImmediately()
    {
        using var setup = await Setup.CreateAsync();
        setup.Window.Close();
        Assert.Equal(1, setup.ClosedCount);
        Assert.Single(setup.Locations.SessionTabs);
    }

    [AvaloniaFact]
    public async Task ARunningDeleteAsksWithoutCallingItACopy()
    {
        using var setup = await Setup.CreateAsync();
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        setup.Fixture.FileSystem.Setup(x => x.MoveToTrashAsync(It.IsAny<string>())).Returns(pending.Task);
        var delete = setup.ViewModel.LeftBrowser.DeleteItemsAsync([setup.Fixture.Folder("a"), setup.Fixture.Folder("b")]);

        setup.Window.Close();
        await WaitAsync(() => setup.Questions.Length == 1);
        Assert.Contains("A file operation is still running.", Texts(setup.Questions.Single()));
        Click(setup.Questions.Single(), "Stop and Close");
        await SettleAsync();
        Assert.Equal(0, setup.ClosedCount);

        pending.SetResult(null);
        await delete;
        await WaitAsync(() => setup.ClosedCount == 1);
        setup.Fixture.FileSystem.Verify(x => x.MoveToTrashAsync(It.IsAny<string>()), Times.Once);
    }

    [AvaloniaFact]
    public async Task ARunningExtractionAsksAndIsStopped()
    {
        using var setup = await Setup.CreateAsync();
        var token = new TaskCompletionSource<CancellationToken>();
        setup.Archive.Setup(x => x.ExtractAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>?>(), It.IsAny<string>(),
                It.IsAny<ArchiveConflictResolver?>(), It.IsAny<IProgress<ArchiveProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns((string _, IReadOnlyList<string>? _, string _, ArchiveConflictResolver? _, IProgress<ArchiveProgress>? _, CancellationToken cancellation) =>
            {
                token.SetResult(cancellation);
                return ExtractedAsync(Task.Delay(Timeout.Infinite, cancellation));
            });
        var browser = setup.ViewModel.LeftBrowser;
        browser.SetSelectedItems([setup.Fixture.File("files.zip")]);
        var extract = setup.ViewModel.ExtractArchiveAsync(browser);
        await SettleAsync();
        Click(setup.Window.OwnedWindows.Single(), "Extract");
        await WaitAsync(() => token.Task.IsCompleted);
        var cancellation = await token.Task;

        setup.Window.Close();
        await WaitAsync(() => setup.Questions.Length == 1);
        Assert.False(cancellation.IsCancellationRequested);
        Click(setup.Questions.Single(), "Stop and Close");
        await WaitAsync(() => setup.ClosedCount == 1);
        Assert.True(cancellation.IsCancellationRequested);
        await extract;
    }

    [AvaloniaFact]
    public async Task QuittingChecksEveryWindowAndAsksOnce()
    {
        using var idle = await Setup.CreateAsync();
        using var busy = await Setup.CreateAsync();
        using var alsoBusy = await Setup.CreateAsync();
        var quits = 0;
        var quit = new QuitConfirmation(() => new[] { idle.Window, busy.Window, alsoBusy.Window }, () => quits++);
        var untouched = new ShutdownRequestedEventArgs();
        quit.OnShutdownRequested(null, untouched);
        Assert.False(untouched.Cancel);

        var first = await busy.StartPasteAsync(busy.ViewModel.LeftBrowser);
        var second = await alsoBusy.StartPasteAsync(alsoBusy.ViewModel.RightBrowser);
        int Questions() => busy.Questions.Length + alsoBusy.Questions.Length + idle.Questions.Length;
        Window Question() => busy.Questions.Concat(alsoBusy.Questions).Single();
        void Request()
        {
            var request = new ShutdownRequestedEventArgs();
            quit.OnShutdownRequested(null, request);
            Assert.True(request.Cancel);
        }

        Request();
        Request();
        await WaitAsync(() => Questions() == 1);
        Request();
        await SettleAsync();
        Assert.Equal(1, Questions());
        Assert.Contains("If you quit Mac Explorer now, the copy will stop and may be incomplete.", Texts(Question()));
        Click(Question(), "Keep Open");
        await WaitAsync(() => Questions() == 0);
        await SettleAsync();
        Assert.Equal(0, quits);
        Assert.False(first.IsCancellationRequested || second.IsCancellationRequested);

        Request();
        await WaitAsync(() => Questions() == 1);
        Click(Question(), "Stop and Quit");
        await WaitAsync(() => first.IsCancellationRequested && second.IsCancellationRequested);
        await busy.FinishPasteAsync();
        await SettleAsync();
        Assert.Equal(0, quits);
        await alsoBusy.FinishPasteAsync();
        await WaitAsync(() => quits > 0);
        Assert.Equal(1, quits);
        var final = new ShutdownRequestedEventArgs();
        quit.OnShutdownRequested(null, final);
        Assert.False(final.Cancel);
    }

    [AvaloniaTheory]
    [InlineData("Extract all…", true)]
    [InlineData("Extract…", true)]
    [InlineData("Delete", false)]
    public async Task WorkInTheArchiveWindowAsksAndIsStoppedBeforeClosing(string action, bool cancellable)
    {
        using var setup = await Setup.CreateAsync();
        var started = new TaskCompletionSource<CancellationToken>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task Work(CancellationToken cancellation)
        {
            started.SetResult(cancellation);
            return cancellable ? release.Task.WaitAsync(cancellation) : release.Task;
        }
        setup.Archive.Setup(x => x.IsAvailable).Returns(true);
        setup.Archive.Setup(x => x.ListAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ArchiveInfo("files.zip", [new ArchiveEntry("inside.txt", 1, false, false, null, null)]));
        setup.Archive.Setup(x => x.ExtractAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>?>(), It.IsAny<string>(),
                It.IsAny<ArchiveConflictResolver?>(), It.IsAny<IProgress<ArchiveProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns((string _, IReadOnlyList<string>? _, string _, ArchiveConflictResolver? _, IProgress<ArchiveProgress>? _, CancellationToken token) => ExtractedAsync(Work(token)));
        setup.Archive.Setup(x => x.DeleteAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(),
                It.IsAny<IProgress<ArchiveProgress>?>(), It.IsAny<CancellationToken>()))
            .Returns((string _, IReadOnlyList<string> _, IProgress<ArchiveProgress>? _, CancellationToken token) => Work(token));
        var open = setup.ViewModel.OpenItemAsync(setup.ViewModel.LeftBrowser, setup.Fixture.File("files.zip"));
        await SettleAsync();
        var archive = setup.Window.OwnedWindows.Single();
        archive.GetVisualDescendants().OfType<ListBox>().Single().SelectedIndex = 0;
        Click(archive, action);
        await SettleAsync();
        Click(setup.Window.OwnedWindows.Single(window => window != archive), action == "Delete" ? "Delete permanently" : "Extract");
        await WaitAsync(() => started.Task.IsCompleted);
        var cancellation = await started.Task;

        var quit = new QuitConfirmation(() => new[] { setup.Window }, () => { });
        var request = new ShutdownRequestedEventArgs();
        quit.OnShutdownRequested(null, request);
        Assert.True(request.Cancel);
        await WaitAsync(() => setup.Questions.Length == 1);
        Click(setup.Questions.Single(), "Keep Open");
        await WaitAsync(() => setup.Questions.Length == 0);

        setup.Window.Close();
        await WaitAsync(() => setup.Questions.Length == 1);
        Assert.Equal(0, setup.ClosedCount);
        Assert.False(cancellation.IsCancellationRequested);
        Assert.Contains("A file operation is still running.", Texts(setup.Questions.Single()));
        Click(setup.Questions.Single(), "Stop and Close");
        await WaitAsync(() => cancellation.IsCancellationRequested);
        if (!cancellable)
        {
            await SettleAsync();
            Assert.Equal(0, setup.ClosedCount);
            release.SetResult();
        }
        await WaitAsync(() => setup.ClosedCount == 1);
        await open;
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QuittingDuringARenameWaitsForItsRefreshAndDialogThenClosesEveryWindow(bool batch)
    {
        using var idle = await Setup.CreateAsync();
        using var renaming = await Setup.CreateAsync();
        var rename = await renaming.StartRenameAsync(batch);
        var quits = 0;
        var quit = QuitAll(() => quits++, idle, renaming);

        Request(quit);
        await WaitAsync(() => renaming.Questions.Length == 1);
        Click(renaming.Questions.Single(), "Stop and Quit");
        var listing = new TaskCompletionSource<IEnumerable<object>>(TaskCreationOptions.RunContinuationsAsynchronously);
        renaming.Fixture.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(renaming.Fixture.Root, It.IsAny<CancellationToken>()))
            .Returns(listing.Task);
        rename.SetResult();
        await SettleAsync();
        await SettleAsync();
        Assert.Equal((0, 0, 0), (quits, idle.ClosedCount, renaming.ClosedCount));

        listing.SetResult(Array.Empty<object>());
        await WaitAsync(() => quits == 1);
        Assert.Equal((1, 1), (idle.ClosedCount, renaming.ClosedCount));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailedRenameKeepsEveryWindowOpenWithItsError(bool batch)
    {
        using var idle = await Setup.CreateAsync();
        using var renaming = await Setup.CreateAsync();
        var rename = await renaming.StartRenameAsync(batch);
        var quits = 0;
        var quit = QuitAll(() => quits++, idle, renaming);

        Request(quit);
        await WaitAsync(() => renaming.Questions.Length == 1);
        Click(renaming.Questions.Single(), "Stop and Quit");
        rename.SetException(new InvalidOperationException("The disk is locked."));
        await WaitAsync(() => !renaming.ViewModel.HasRunningOperation);
        await SettleAsync();
        await SettleAsync();

        Assert.Equal((0, 0, 0), (quits, idle.ClosedCount, renaming.ClosedCount));
        Assert.Contains("The disk is locked.", batch ? Texts(renaming.Window.OwnedWindows.Single())
            : [renaming.Window.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Name == "RenameError" && text.IsEffectivelyVisible).Text!]);

        Request(quit, cancelled: false);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingTheWindowDuringARenameAsks(bool batch)
    {
        using var setup = await Setup.CreateAsync();
        var rename = await setup.StartRenameAsync(batch);
        if (batch)
        {
            var dialog = setup.Window.OwnedWindows.Single();
            dialog.Close();
            Assert.Contains(dialog, setup.Window.OwnedWindows);
        }

        setup.Window.Close();
        await WaitAsync(() => setup.Questions.Length == 1);
        Click(setup.Questions.Single(), "Stop and Close");
        await SettleAsync();
        Assert.Equal(0, setup.ClosedCount);
        rename.SetResult();
        await WaitAsync(() => setup.ClosedCount == 1);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingAStoppedTabStillRefreshesTheOtherTabs(bool delete)
    {
        using var setup = await Setup.CreateAsync();
        var busy = setup.ViewModel.ActiveTab;
        await setup.ViewModel.NewTabCommand.ExecuteAsync(null);
        var idle = setup.ViewModel.ActiveTab;
        Assert.False(setup.ViewModel.LiveRefreshEnabled);
        var trash = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (delete)
        {
            setup.Fixture.FileSystem.Setup(x => x.MoveToTrashAsync(It.IsAny<string>())).Returns(trash.Task);
            _ = busy.LeftBrowser.DeleteItemsAsync([setup.Fixture.Folder("a"), setup.Fixture.Folder("b")]);
        }
        else await setup.StartPasteAsync(busy.LeftBrowser);

        setup.ViewModel.CloseTabCommand.Execute(busy);
        await WaitAsync(() => setup.Questions.Length == 1);
        Click(setup.Questions.Single(), "Stop and Close");
        await SettleAsync();
        setup.Fixture.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(setup.Fixture.Root, It.IsAny<CancellationToken>()))
            .Returns(async (string _, CancellationToken _) =>
            {
                await Task.Delay(30, CancellationToken.None);
                return new object[] { setup.Fixture.File("changed.txt") };
            });
        if (delete) trash.SetResult(null);
        else await setup.FinishPasteAsync(new PasteItemResult
        {
            SourcePath = setup.Fixture.Folder("source"),
            DestinationPath = setup.Fixture.Folder("changed.txt"),
            Operation = ClipboardOperation.Copy,
            Status = PasteItemStatus.Succeeded
        });

        await WaitAsync(() => setup.ViewModel.Tabs.Count == 1);
        await WaitAsync(() => idle.LeftBrowser.Files.Count == 1 && idle.RightBrowser.Files.Count == 1);
    }

    [AvaloniaFact]
    public async Task QuitIsRememberedWhileAnotherQuestionIsOpenAndThenAsksAboutTheRest()
    {
        using var closing = await Setup.CreateAsync();
        using var other = await Setup.CreateAsync();
        await closing.StartPasteAsync(closing.ViewModel.LeftBrowser);
        await other.StartPasteAsync(other.ViewModel.LeftBrowser);
        var quits = 0;
        var quit = QuitAll(() => quits++, closing, other);
        closing.Window.Close();
        await WaitAsync(() => closing.Questions.Length == 1);

        Request(quit);
        await SettleAsync();
        Assert.Single(closing.Questions);
        Assert.Empty(other.Questions);
        Click(closing.Questions.Single(), "Stop and Close");
        await SettleAsync();
        await closing.FinishPasteAsync();

        await WaitAsync(() => closing.ClosedCount == 1 && other.Questions.Length == 1);
        Assert.Equal(0, quits);
        Click(other.Questions.Single(), "Stop and Quit");
        await SettleAsync();
        await other.FinishPasteAsync();
        await WaitAsync(() => quits == 1 && other.ClosedCount == 1);
    }

    [AvaloniaFact]
    public async Task KeepOpenDropsARememberedQuit()
    {
        using var setup = await Setup.CreateAsync();
        await setup.StartPasteAsync(setup.ViewModel.LeftBrowser);
        var quits = 0;
        var quit = QuitAll(() => quits++, setup);
        setup.Window.Close();
        await WaitAsync(() => setup.Questions.Length == 1);
        Request(quit);
        await SettleAsync();
        Click(setup.Questions.Single(), "Keep Open");
        await WaitAsync(() => setup.Questions.Length == 0);
        await setup.FinishPasteAsync();
        await SettleAsync();
        Assert.Equal((0, 0), (quits, setup.ClosedCount));
    }

    [AvaloniaFact]
    public async Task ARunningMoveIsNotCalledACopyAfterTheClipboardChanges()
    {
        using var setup = await Setup.CreateAsync();
        await setup.StartPasteAsync(setup.ViewModel.LeftBrowser, cut: true);
        await setup.Fixture.Clipboard.Object.CopyAsync([setup.Fixture.Folder("unrelated")]);
        setup.Window.Close();
        await WaitAsync(() => setup.Questions.Length == 1);
        Assert.Contains("A file operation is still running.", Texts(setup.Questions.Single()));
        Click(setup.Questions.Single(), "Keep Open");
        await setup.FinishPasteAsync();
    }

    [AvaloniaFact]
    public async Task OtherTabsCanBeClosedWhileOneIsStopping()
    {
        using var setup = await Setup.CreateAsync();
        var stopping = setup.ViewModel.ActiveTab;
        await setup.ViewModel.NewTabCommand.ExecuteAsync(null);
        var idle = setup.ViewModel.ActiveTab;
        await setup.ViewModel.NewTabCommand.ExecuteAsync(null);
        await setup.StartPasteAsync(stopping.LeftBrowser);
        setup.ViewModel.CloseTabCommand.Execute(stopping);
        await WaitAsync(() => setup.Questions.Length == 1);
        Click(setup.Questions.Single(), "Stop and Close");
        await SettleAsync();

        Assert.True(setup.ViewModel.CloseTabCommand.CanExecute(idle));
        setup.ViewModel.CloseTabCommand.Execute(idle);
        Assert.DoesNotContain(idle, setup.ViewModel.Tabs);
        setup.ViewModel.CloseTabCommand.Execute(stopping);
        await SettleAsync();
        Assert.Empty(setup.Questions);
        Assert.Contains(stopping, setup.ViewModel.Tabs);

        await setup.FinishPasteAsync();
        await WaitAsync(() => setup.ViewModel.Tabs.Count == 1);
        Assert.Equal(0, setup.ClosedCount);
    }

    [AvaloniaFact]
    public async Task ANewOperationInAStoppingTabIsAskedAboutAgain()
    {
        using var setup = await Setup.CreateAsync();
        var tab = setup.ViewModel.ActiveTab;
        await setup.ViewModel.NewTabCommand.ExecuteAsync(null);
        var first = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        setup.Fixture.FileSystem.SetupSequence(x => x.MoveToTrashAsync(It.IsAny<string>())).Returns(first.Task).Returns(second.Task);
        var delete = tab.LeftBrowser.DeleteItemsAsync([setup.Fixture.Folder("a")]);
        await setup.StartPasteAsync(tab.RightBrowser);
        setup.ViewModel.CloseTabCommand.Execute(tab);
        await WaitAsync(() => setup.Questions.Length == 1);
        Click(setup.Questions.Single(), "Stop and Close");
        await SettleAsync();
        first.SetResult(null);
        await WaitAsync(() => delete.IsCompleted);
        await SettleAsync();

        var newDelete = tab.LeftBrowser.DeleteItemsAsync([setup.Fixture.Folder("b")]);
        await setup.FinishPasteAsync();
        await WaitAsync(() => setup.Questions.Length == 1);
        Assert.Contains(tab, setup.ViewModel.Tabs);
        Assert.True(tab.LeftBrowser.HasRunningOperation);

        Click(setup.Questions.Single(), "Stop and Close");
        await SettleAsync();
        Assert.Contains(tab, setup.ViewModel.Tabs);
        second.SetResult(null);
        await newDelete;
        await WaitAsync(() => setup.ViewModel.Tabs.Count == 1);
    }

    [AvaloniaTheory]
    [InlineData("paste")]
    [InlineData("rename")]
    [InlineData("extract")]
    public async Task ASearchResumedAfterAnOperationDoesNotAsk(string kind)
    {
        using var setup = await Setup.CreateAsync();
        var browser = setup.ViewModel.LeftBrowser;
        var release = await setup.StartAsync(kind);
        var search = setup.HoldSearch(browser);
        await release();
        await WaitAsync(() => browser.IsSearching && !browser.IsWorking && search().CanBeCanceled);
        await SettleAsync();
        Assert.False(setup.ViewModel.HasRunningOperation);

        setup.Window.Close();
        await SettleAsync();

        Assert.Empty(setup.Questions);
        Assert.Equal(1, setup.ClosedCount);
        Assert.True(search().IsCancellationRequested);
    }

    [AvaloniaTheory]
    [InlineData("tab", "paste")]
    [InlineData("window", "rename")]
    [InlineData("window", "extract")]
    [InlineData("quit", "rename")]
    public async Task StoppingDoesNotWaitForAResumedSearch(string target, string kind)
    {
        using var setup = await Setup.CreateAsync();
        var tab = setup.ViewModel.ActiveTab;
        var quits = 0;
        var quit = QuitAll(() => quits++, setup);
        if (target == "tab")
        {
            await setup.ViewModel.NewTabCommand.ExecuteAsync(null);
            setup.ViewModel.ActivateTab(tab);
        }
        var release = await setup.StartAsync(kind);
        setup.HoldSearch(tab.LeftBrowser);
        if (target == "tab") setup.ViewModel.CloseTabCommand.Execute(tab);
        else if (target == "window") setup.Window.Close();
        else Request(quit);
        await WaitAsync(() => setup.Questions.Length == 1);
        Click(setup.Questions.Single(), target == "quit" ? "Stop and Quit" : "Stop and Close");
        await SettleAsync();
        await release();

        if (target == "tab") await WaitAsync(() => !setup.ViewModel.Tabs.Contains(tab));
        else await WaitAsync(() => setup.ClosedCount == 1);
        Assert.Equal(target == "quit" ? 1 : 0, quits);
    }

    [AvaloniaFact]
    public async Task TheResultOfADeleteStaysVisibleAfterTheResumedSearch()
    {
        using var setup = await Setup.CreateAsync();
        var browser = setup.ViewModel.LeftBrowser;
        var trash = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        setup.Fixture.FileSystem.Setup(x => x.MoveToTrashAsync(It.IsAny<string>())).Returns(trash.Task);
        var delete = browser.DeleteItemsAsync([setup.Fixture.Folder("a")]);
        browser.SearchQuery = "report";
        trash.SetResult(null);
        await delete;
        await WaitAsync(() => !browser.IsBusy);
        await SettleAsync();
        setup.Fixture.Search.Verify(x => x.SearchAsync("report", It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>()));
        Assert.Equal("Moved 1 item(s) to Trash", browser.StatusMessage);
    }

    [AvaloniaTheory]
    [InlineData(false, "Found 0 items")]
    [InlineData(true, "Search failed: disk gone")]
    public async Task AnOrdinarySearchReportsItsResultAfterMessagesWereCleared(bool fails, string expected)
    {
        using var setup = await Setup.CreateAsync();
        var browser = setup.ViewModel.LeftBrowser;
        var results = new TaskCompletionSource<IEnumerable<object>>(TaskCreationOptions.RunContinuationsAsynchronously);
        setup.Fixture.Search.Setup(x => x.SearchAsync("report", It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>())).Returns(results.Task);
        browser.SearchQuery = "report";
        await WaitAsync(() => setup.Fixture.Search.Invocations.Any(call => call.Method.Name == "SearchAsync"));
        browser.StatusMessage = string.Empty;

        if (fails) results.SetException(new InvalidOperationException("disk gone"));
        else results.SetResult([]);
        await WaitAsync(() => !browser.IsSearching);

        Assert.Equal(expected, browser.StatusMessage);
    }

    [AvaloniaTheory]
    [InlineData("rename", false, "Found 0 items")]
    [InlineData("rename", true, "Search failed: disk gone")]
    [InlineData("undo", false, "Found 0 items")]
    [InlineData("undo", true, "Search failed: disk gone")]
    public async Task ASearchResumedAfterAnOperationReportsItsResultAfterTheStatusWasCleared(string operation, bool fails, string expected)
    {
        using var setup = await Setup.CreateAsync();
        var browser = setup.ViewModel.LeftBrowser;
        var release = await setup.StartAsync(operation);
        var started = false;
        var results = new TaskCompletionSource<IEnumerable<object>>(TaskCreationOptions.RunContinuationsAsynchronously);
        setup.Fixture.Search.Setup(x => x.SearchAsync("report", It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>()))
            .Returns(() => { started = true; return results.Task; });
        browser.SearchQuery = "report";
        Assert.False(browser.IsSearching);
        await release();
        await WaitAsync(() => started && !browser.IsWorking);
        await SettleAsync();
        browser.ClearMessagesCommand.Execute(null);
        Assert.Empty(browser.StatusMessage);

        if (fails) results.SetException(new InvalidOperationException("disk gone"));
        else results.SetResult([]);
        await WaitAsync(() => !browser.IsSearching);

        Assert.Equal(expected, browser.StatusMessage);
    }

    [AvaloniaFact]
    public async Task QuittingDescribesTheWorkOfEveryWindow()
    {
        using var copying = await Setup.CreateAsync();
        using var deleting = await Setup.CreateAsync();
        await copying.StartPasteAsync(copying.ViewModel.LeftBrowser);
        var trash = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        deleting.Fixture.FileSystem.Setup(x => x.MoveToTrashAsync(It.IsAny<string>())).Returns(trash.Task);
        var delete = deleting.ViewModel.LeftBrowser.DeleteItemsAsync([deleting.Fixture.Folder("a")]);
        copying.Window.Activate();
        Request(QuitAll(() => { }, copying, deleting));
        await WaitAsync(() => copying.Questions.Length + deleting.Questions.Length == 1);

        var question = copying.Questions.Concat(deleting.Questions).Single();
        Assert.Contains("A file operation is still running.", Texts(question));
        Click(question, "Keep Open");
        trash.SetResult(null);
        await delete;
        await copying.FinishPasteAsync();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailureInTheArchiveWindowWhileStoppingStaysVisible(bool closedBefore)
    {
        using var setup = await Setup.CreateAsync();
        var extraction = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        setup.Archive.Setup(x => x.IsAvailable).Returns(true);
        setup.Archive.Setup(x => x.ListAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ArchiveInfo("files.zip", [new ArchiveEntry("inside.txt", 1, false, false, null, null)]));
        setup.Archive.Setup(x => x.ExtractAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>?>(), It.IsAny<string>(),
            It.IsAny<ArchiveConflictResolver?>(), It.IsAny<IProgress<ArchiveProgress>?>(), It.IsAny<CancellationToken>())).Returns(ExtractedAsync(extraction.Task));
        var open = setup.ViewModel.OpenItemAsync(setup.ViewModel.LeftBrowser, setup.Fixture.File("files.zip"));
        await SettleAsync();
        var archive = setup.Window.OwnedWindows.Single();
        Click(archive, "Extract all…");
        await SettleAsync();
        Click(setup.Window.OwnedWindows.Single(window => window != archive), "Extract");
        await WaitAsync(() => setup.ViewModel.HasRunningOperation);
        if (closedBefore)
        {
            archive.Close();
            await SettleAsync();
            Assert.True(setup.ViewModel.HasRunningOperation);
        }

        setup.Window.Close();
        await WaitAsync(() => setup.Questions.Length == 1);
        Click(setup.Questions.Single(), "Stop and Close");
        await SettleAsync();
        extraction.SetException(new IOException("disk full"));
        if (closedBefore)
        {
            await WaitAsync(() => setup.ClosedCount == 1);
            await open;
            return;
        }
        await WaitAsync(() => !setup.ViewModel.HasRunningOperation);
        await SettleAsync();

        Assert.Equal(0, setup.ClosedCount);
        Assert.Contains("disk full", Texts(archive));
        setup.Window.Close();
        await WaitAsync(() => setup.ClosedCount == 1);
        await open;
    }

    [AvaloniaFact]
    public async Task AClosedPaneStartsNoSearchWhenItsTurnToRefreshComes()
    {
        using var setup = await Setup.CreateAsync();
        await setup.ViewModel.NewTabCommand.ExecuteAsync(null);
        var tab = setup.ViewModel.ActiveTab;
        var browser = tab.LeftBrowser;
        browser.SearchQuery = "report";
        await WaitAsync(() => setup.Fixture.Search.Invocations.Any(call => call.Method.Name == "SearchAsync") && !browser.IsBusy);
        setup.ViewModel.CloseTabCommand.Execute(tab);
        await SettleAsync();
        Assert.DoesNotContain(tab, setup.ViewModel.Tabs);
        setup.Fixture.Search.Invocations.Clear();

        await browser.RefreshIfAffectedAsync([browser.CurrentPath]);
        await browser.RefreshAsync(CancellationToken.None);
        await SettleAsync();

        Assert.DoesNotContain(setup.Fixture.Search.Invocations, call => call.Method.Name == "SearchAsync");
    }

    [AvaloniaTheory]
    [InlineData("same window")]
    [InlineData("other window")]
    [InlineData("while stopping")]
    public async Task AnUnrelatedErrorDoesNotBlockAConfirmedQuit(string place)
    {
        using var other = await Setup.CreateAsync();
        using var busy = await Setup.CreateAsync();
        var failing = place == "same window" ? busy : other;
        async Task FailAsync()
        {
            failing.Fixture.FileSystem.Setup(x => x.MoveToTrashAsync(It.IsAny<string>()))
                .ThrowsAsync(new InvalidOperationException("Unrelated problem"));
            failing.ViewModel.LeftBrowser.SetSelectedItems([failing.Fixture.File("x.txt")]);
            failing.ViewModel.DeleteCommand.Execute(null);
            await WaitAsync(() => failing.Window.OwnedWindows.Any(window => Texts(window).Contains("Unrelated problem")));
        }
        await busy.StartPasteAsync(busy.ViewModel.RightBrowser);
        if (place != "while stopping") await FailAsync();
        var quits = 0;
        Request(QuitAll(() => quits++, other, busy));
        await WaitAsync(() => busy.Questions.Length == 1);
        Click(busy.Questions.Single(), "Stop and Quit");
        await SettleAsync();
        if (place == "while stopping") await FailAsync();
        await busy.FinishPasteAsync();

        await WaitAsync(() => quits == 1);
        Assert.Equal((1, 1), (other.ClosedCount, busy.ClosedCount));
    }

    [AvaloniaFact]
    public async Task ClosingTheLastWindowDuringTheQuitQuestionEndsTheApp()
    {
        using var setup = await Setup.CreateAsync();
        using var lifetime = new ClassicDesktopStyleApplicationLifetime();
        typeof(ClassicDesktopStyleApplicationLifetime)
            .GetMethod("SubscribeGlobalEvents", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(lifetime, null);
        var accepted = 0;
        var quit = new QuitConfirmation(() => setup.ClosedCount == 0 ? [setup.Window] : [], () => lifetime.TryShutdown());
        lifetime.ShutdownRequested += quit.OnShutdownRequested;
        lifetime.ShutdownRequested += (_, e) =>
        {
            if (!e.Cancel) accepted++;
            e.Cancel = true;
        };
        await setup.StartPasteAsync(setup.ViewModel.LeftBrowser);
        Assert.False(lifetime.TryShutdown());
        await WaitAsync(() => setup.Questions.Length == 1);
        await setup.FinishPasteAsync();
        Assert.Equal(0, accepted);

        setup.Window.Close();
        await SettleAsync();

        Assert.Equal(1, setup.ClosedCount);
        Assert.Empty(lifetime.Windows);
        Assert.Equal(1, accepted);
    }

    [AvaloniaTheory]
    [InlineData("undo")]
    [InlineData("extract")]
    [InlineData("archive window")]
    public async Task MergeAllWindowsFollowsOperationsInOtherWindows(string kind)
    {
        var property = typeof(App).GetProperty(nameof(App.Windows))!;
        var previous = App.Windows;
        property.SetValue(null, new WindowRegistryService());
        try
        {
            using var observer = await Setup.CreateAsync();
            using var working = await Setup.CreateAsync();
            var merge = NativeMenu.GetMenu(observer.Window)!.Items.OfType<NativeMenuItem>()
                .SelectMany(item => item.Menu?.Items.OfType<NativeMenuItem>() ?? []).Single(item => item.Header == "Merge All Windows");
            Assert.True(merge.IsEnabled);

            var release = await working.StartAsync(kind);
            await SettleAsync();
            Assert.False(merge.IsEnabled);

            await release();
            await WaitAsync(() => !working.ViewModel.HasRunningOperation && !working.ViewModel.HasBusyTab);
            await SettleAsync();
            Assert.True(merge.IsEnabled);
        }
        finally { property.SetValue(null, previous); }
    }

    private static QuitConfirmation QuitAll(Action onQuit, params Setup[] setups) =>
        new(() => setups.Where(setup => setup.ClosedCount == 0).Select(setup => setup.Window).ToArray(), () =>
        {
            onQuit();
            foreach (var setup in setups.Where(setup => setup.ClosedCount == 0)) setup.Window.Close();
        });

    private static void Request(QuitConfirmation quit, bool cancelled = true)
    {
        var request = new ShutdownRequestedEventArgs();
        quit.OnShutdownRequested(null, request);
        Assert.Equal(cancelled, request.Cancel);
    }

    private static Button[] Buttons(Window window) => window.GetVisualDescendants().OfType<Button>().ToArray();
    private static string?[] Texts(Window window) => window.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToArray();
    private static void Click(Window window, string label) =>
        Buttons(window).Single(button => Equals(button.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task<ArchiveExtraction> ExtractedAsync(Task work)
    {
        await work;
        return new ArchiveExtraction(1, 0);
    }

    private static async Task SettleAsync()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Assert.True(condition());
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class Setup : IDisposable
    {
        private readonly TaskCompletionSource<PasteResult> _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Task _paste = Task.CompletedTask;
        public ExplorerFixture Fixture { get; } = new();
        public Mock<IArchiveService> Archive { get; } = new();
        public ExplorerLocations Locations { get; } = new() { IsDualPaneVisible = true, LiveRefreshEnabled = false };
        public MainWindowViewModel ViewModel { get; }
        public MainWindow Window { get; }
        public int ClosedCount { get; private set; }
        public Window[] Questions => Window.OwnedWindows
            .Where(window => Buttons(window).Any(button => Equals(button.Content, "Keep Open"))).ToArray();

        private Setup()
        {
            var left = Fixture.Browser();
            ViewModel = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, Fixture.Browser(),
                locations: Locations, browserFactory: Fixture.Browser, archiveService: Archive.Object);
            Window = new MainWindow(ViewModel);
            Window.Closed += (_, _) => ClosedCount++;
        }

        public static async Task<Setup> CreateAsync()
        {
            var setup = new Setup();
            await setup.ViewModel.LeftBrowser.NavigateToAsync(setup.Fixture.Root);
            await setup.ViewModel.RightBrowser.NavigateToAsync(setup.Fixture.Root);
            setup.Window.Show();
            await SettleAsync();
            return setup;
        }

        public async Task<CancellationToken> StartPasteAsync(FileBrowserViewModel browser, bool cut = false)
        {
            var started = new TaskCompletionSource<CancellationToken>();
            Fixture.Clipboard.Setup(x => x.PasteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>(),
                    It.IsAny<IProgress<PasteProgressEventArgs>?>(), It.IsAny<PasteConflictResolver?>()))
                .Returns((string _, CancellationToken token, IProgress<PasteProgressEventArgs>? _, PasteConflictResolver? _) =>
                {
                    started.SetResult(token);
                    return _finished.Task;
                });
            var sources = new[] { Fixture.Folder("source") };
            await (cut ? Fixture.Clipboard.Object.CutAsync(sources) : Fixture.Clipboard.Object.CopyAsync(sources));
            await browser.RefreshClipboardAvailabilityAsync();
            _paste = browser.PasteCommand.ExecuteAsync(null);
            await WaitAsync(() => started.Task.IsCompleted);
            Assert.True(browser.HasRunningOperation);
            return await started.Task;
        }

        public async Task<TaskCompletionSource> StartRenameAsync(bool batch)
        {
            var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Fixture.FileSystem.Setup(x => x.RenameAsync(It.IsAny<string>(), It.IsAny<string>())).Returns(pending.Task);
            Fixture.Listings[Fixture.Root] = [Fixture.File("a.txt"), Fixture.File("b.txt")];
            await ViewModel.LeftBrowser.RefreshCommand.ExecuteAsync(null);
            ViewModel.LeftBrowser.SetSelectedItems(ViewModel.LeftBrowser.Files.Take(batch ? 2 : 1).ToArray());
            ViewModel.RenameCommand.Execute(null);
            await SettleAsync();
            if (!batch)
            {
                Window.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "RenameBox" && box.IsFocused).Text = "new.txt";
                Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                await WaitAsync(() => ViewModel.HasRunningOperation);
                return pending;
            }
            var dialog = Window.OwnedWindows.Single();
            var input = dialog.GetVisualDescendants().OfType<TextBox>().First(box => box.PlaceholderText == "Add before name");
            input.Text = "new-";
            await SettleAsync();
            Click(dialog, "Rename");
            await WaitAsync(() => ViewModel.HasRunningOperation);
            return pending;
        }

        public async Task<Func<Task>> StartAsync(string kind)
        {
            var browser = ViewModel.LeftBrowser;
            var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Func<Task> release = () => { pending.SetResult(); return Task.CompletedTask; };
            switch (kind)
            {
                case "paste":
                    await StartPasteAsync(browser);
                    return () => FinishPasteAsync(new PasteItemResult
                    {
                        SourcePath = Fixture.Folder("source"),
                        DestinationPath = Fixture.Folder("pasted"),
                        Operation = ClipboardOperation.Copy,
                        Status = PasteItemStatus.Succeeded
                    });
                case "rename":
                    var rename = await StartRenameAsync(false);
                    return () => { rename.SetResult(); return Task.CompletedTask; };
                case "undo":
                    await browser.RenameItemAsync(Fixture.Folder("old"), "new");
                    Fixture.FileSystem.Setup(x => x.RenameAsync(It.IsAny<string>(), It.IsAny<string>())).Returns(pending.Task);
                    browser.UndoCommand.Execute(null);
                    break;
                default:
                    Archive.Setup(x => x.IsAvailable).Returns(true);
                    Archive.Setup(x => x.ListAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new ArchiveInfo("files.zip", [new ArchiveEntry("inside.txt", 1, false, false, null, null)]));
                    Archive.Setup(x => x.ExtractAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>?>(), It.IsAny<string>(),
                        It.IsAny<ArchiveConflictResolver?>(), It.IsAny<IProgress<ArchiveProgress>?>(), It.IsAny<CancellationToken>())).Returns(ExtractedAsync(pending.Task));
                    browser.SetSelectedItems([Fixture.File("files.zip")]);
                    if (kind == "extract") _ = ViewModel.ExtractArchiveAsync(browser);
                    else
                    {
                        _ = ViewModel.OpenArchiveAsync(browser);
                        await SettleAsync();
                        Click(Window.OwnedWindows.Single(), "Extract all…");
                    }
                    await SettleAsync();
                    Click(Window.OwnedWindows.Single(window => Buttons(window).Any(button => Equals(button.Content, "Extract")
                        && button.IsDefault)), "Extract");
                    break;
            }
            await WaitAsync(() => ViewModel.HasRunningOperation);
            return release;
        }

        public Func<CancellationToken> HoldSearch(FileBrowserViewModel browser)
        {
            var latest = CancellationToken.None;
            Fixture.Search.Setup(x => x.SearchAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>()))
                .Returns((string _, string _, CancellationToken token, IProgress<IReadOnlyList<object>>? found) =>
                {
                    latest = token;
                    return new TaskCompletionSource<IEnumerable<object>>().Task.WaitAsync(token);
                });
            browser.SearchQuery = "report";
            return () => latest;
        }

        public async Task FinishPasteAsync(params PasteItemResult[] items)
        {
            _finished.TrySetResult(new PasteResult(items, true));
            await WaitAsync(() => _paste.IsCompleted);
        }

        public void Dispose()
        {
            _finished.TrySetResult(new PasteResult(Array.Empty<PasteItemResult>(), true));
            for (var i = 0; i < 200 && ViewModel.HasRunningOperation; i++)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(5);
            }
            if (ClosedCount == 0) Window.Close();
        }
    }
}
