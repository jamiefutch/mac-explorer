using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using MacExplorer.Dialogs;
using MacExplorer.Models;
using MacExplorer.Services; using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.ViewModels;

public class FileBrowserViewModelTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACancelledFolderCopyIsReportedAndCanBeUndone(bool paste)
    {
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("photos");
        for (var index = 0; index < 5; index++) temp.File($"photos/{index}.txt");
        var destination = temp.Folder("destination");
        FileBrowserViewModel vm = null!;
        var files = 0;
        var fileSystem = new TrashingFileSystem(temp.Folder("trash"), (_, _) =>
        {
            if (++files == 2) vm.CancelOperationCommand.Execute(null);
            return false;
        });
        var clipboard = new ClipboardService(fileSystem);
        vm = new FileBrowserViewModel(fileSystem, clipboard, new SearchService(fileSystem), new UndoRedoService(fileSystem));
        await vm.NavigateToAsync(destination);
        if (paste)
        {
            await clipboard.CopyAsync([source]);
            await vm.RefreshClipboardAvailabilityAsync();
            await vm.PasteCommand.ExecuteAsync(null);
        }
        else await vm.TransferPathsAsync([source], destination, copy: true);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(destination, "photos")).Length);
        Assert.Contains("“photos” was copied in part", vm.StatusMessage);
        Assert.Equal("Cancelled", vm.OperationHistory[0].Status);
        Assert.False(vm.OperationHistory[0].IsIndeterminate);
        await vm.UndoCommand.ExecuteAsync(null);
        Assert.Empty(Directory.GetFileSystemEntries(destination));
    }

    [AvaloniaFact]
    public async Task MovingFolderRefreshesSourceAndAnnouncesBothDirectories()
    {
        using var temp = new TemporaryDirectory();
        var source = temp.Folder("source");
        var destination = temp.Folder("destination");
        var f = new ExplorerFixture();
        var sourceItem = new DirectoryItem(source);
        var destinationItem = new DirectoryItem(destination);
        f.Listings[temp.Path] = new FileSystemObject[] { sourceItem, destinationItem };
        f.FileSystem.Setup(x => x.MoveAsync(source, Path.Combine(destination, "source"), It.IsAny<IProgress<TransferProgress>?>(), It.IsAny<CancellationToken>()))
            .Callback(() => f.Listings[temp.Path] = new FileSystemObject[] { destinationItem })
            .Returns(Task.CompletedTask);
        var vm = f.Browser();
        await vm.NavigateToAsync(temp.Path);
        IReadOnlyCollection<string>? affected = null;
        vm.FileOperationCompleted += (_, e) => affected = e.AffectedDirectories;

        await vm.TransferPathsAsync(new[] { source }, destination, false);

        Assert.DoesNotContain(vm.Files, item => item.Path == source);
        Assert.Contains(vm.Files, item => item.Path == destination);
        Assert.NotNull(affected);
        Assert.Contains(temp.Path, affected);
        Assert.Contains(destination, affected);
        Assert.Contains("Moved 1 item", vm.StatusMessage);
    }

    [AvaloniaFact]
    public async Task ClipboardOperationFailureIsShownInAnErrorDialog()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        var item = f.File("copy.txt");
        vm.SetSelectedItems(new[] { item });
        var dialogs = new Mock<IExplorerDialogService>();
        vm.ConfigureDialogs(dialogs.Object);
        f.Clipboard.Setup(x => x.CopyAsync(It.IsAny<IEnumerable<string>>()))
            .ThrowsAsync(new IOException("permission denied"));

        await vm.CopyCommand.ExecuteAsync(null);

        dialogs.Verify(x => x.ShowMessageAsync("Copy failed", "Copy failed: permission denied"), Times.Once);
        Assert.Contains("permission denied", vm.StatusMessage);
    }

    [AvaloniaFact]
    public async Task AvailabilityTracksZeroSingleMultipleAndReplacedSelection()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        Assert.False(vm.CanGoBack);
        Assert.False(vm.CanGoForward);
        Assert.False(vm.CanGoUp);
        Assert.False(vm.CanPaste);
        Assert.False(vm.CanOperateOnSelection);
        Assert.False(vm.CanRename);
        Assert.False(vm.IsBusy);
        Assert.False(vm.CanCancelSearch);
        await vm.NavigateToAsync(f.Root);
        Assert.True(vm.CanGoUp);
        var first = f.File("one.txt");
        var second = f.File("two.txt");
        vm.SetSelectedItems(new[] { first });
        Assert.True(vm.CanOperateOnSelection);
        Assert.True(vm.CanRename);
        Assert.Same(first, vm.SelectedFile);
        Assert.Equal(1, vm.SelectedItemCount);
        Assert.True(vm.CopyCommand.CanExecute(null));
        Assert.True(vm.RenameCommand.CanExecute("renamed.txt"));
        vm.SelectedItems.Add(second);
        Assert.True(vm.CanOperateOnSelection);
        Assert.False(vm.CanRename);
        Assert.Null(vm.SelectedFile);
        Assert.False(vm.RenameCommand.CanExecute("renamed.txt"));
        var old = vm.SelectedItems;
        vm.SelectedItems = new ObservableCollection<FileSystemObject> { second };
        Assert.Same(second, vm.SelectedFile);
        vm.SelectedItems.Clear();
        Assert.Equal(0, vm.SelectedItemCount);
        Assert.False(vm.CanOperateOnSelection);
        Assert.False(vm.CopyCommand.CanExecute(null));
        // The detached collection must no longer be the selection source.
        old.Clear();
        Assert.Empty(vm.SelectedItems);
        await f.Clipboard.Object.CopyAsync(new[] { first.Path });
        Assert.True(vm.CanPaste);
        Assert.True(vm.PasteCommand.CanExecute(null));
        await f.Clipboard.Object.ClearAsync();
        Assert.False(vm.CanPaste);
    }

    [AvaloniaFact]
    public async Task ClipboardChangedUpdatesCutFlagsAcrossPanesAndRootHasNoUpTarget()
    {
        var f = new ExplorerFixture();
        var first = f.File("cut.txt");
        var second = f.File("other.txt");
        f.Listings[f.Root] = new FileSystemObject[] { first, second };
        var left = f.Browser();
        var right = f.Browser();
        await left.NavigateToAsync(f.Root);
        await right.NavigateToAsync(f.Root);
        left.SetSelectedItems(new[] { first });
        await left.CutCommand.ExecuteAsync(null);
        Assert.True(first.IsCut);
        Assert.False(second.IsCut);
        Assert.True(left.CanPaste);
        Assert.True(right.CanPaste);
        await f.Clipboard.Object.CopyAsync(new[] { first.Path });
        Assert.False(first.IsCut);
        await f.Clipboard.Object.ClearAsync();
        Assert.False(left.CanPaste);
        Assert.False(right.CanPaste);
        await left.NavigateToAsync(Path.GetPathRoot(f.Root)!);
        Assert.False(left.CanGoUp);
        Assert.False(left.UpCommand.CanExecute(null));
        Assert.True(left.CanGoBack);
    }

    [AvaloniaFact]
    public async Task PasteActivityCanBeCancelledAndReportsTheFinalState()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        await vm.NavigateToAsync(f.Root);
        await f.Clipboard.Object.CopyAsync(new[] { f.File("source.txt").Path });
        var pasteStarted = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pasteFinished = new TaskCompletionSource<PasteResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Clipboard.Setup(x => x.PasteAsync(f.Root, It.IsAny<CancellationToken>(),
                It.IsAny<IProgress<PasteProgressEventArgs>?>(), It.IsAny<PasteConflictResolver?>(), It.IsAny<PasteSnapshot?>()))
            .Returns((string _, CancellationToken token, IProgress<PasteProgressEventArgs>? _, PasteConflictResolver? _, PasteSnapshot? _) =>
            {
                pasteStarted.TrySetResult(token);
                return pasteFinished.Task;
            });

        var paste = vm.PasteCommand.ExecuteAsync(null);
        var token = await pasteStarted.Task;
        Assert.True(vm.CanCancelOperation);
        Assert.True(vm.CancelOperationCommand.CanExecute(null));

        vm.CancelOperationCommand.Execute(null);

        Assert.True(token.IsCancellationRequested);
        Assert.False(vm.OperationHistory[0].CanCancel);
        pasteFinished.SetResult(new PasteResult(Array.Empty<PasteItemResult>(), isCancelled: true));
        await paste;

        var activity = Assert.Single(vm.OperationHistory);
        Assert.Equal("Cancelled", activity.Status);
        Assert.False(activity.IsActive);
        Assert.False(vm.CanCancelOperation);
        Assert.Contains("0 succeeded", activity.Details);
    }

    [AvaloniaFact]
    public async Task TrashOperationRecordsVisibleCompletionActivity()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        await vm.NavigateToAsync(f.Root);

        await vm.DeleteItemsAsync(new[] { f.File("remove.txt").Path });

        var activity = Assert.Single(vm.OperationHistory);
        Assert.Equal("Moving “remove.txt” to Trash", activity.Title);
        Assert.Equal("Completed", activity.Status);
        Assert.Equal(100, activity.Progress);
        Assert.Contains("1 item(s) moved to Trash", activity.Details);
        Assert.True(vm.HasOperationHistory);
        Assert.True(activity.CanDismiss);
        Assert.True(vm.HasCompletedOperations);
    }

    [AvaloniaFact]
    public async Task CompletedOperationCanBeDismissedIndividually()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        await vm.NavigateToAsync(f.Root);

        await vm.DeleteItemsAsync(new[] { f.File("remove.txt").Path });

        var activity = Assert.Single(vm.OperationHistory);
        Assert.True(activity.CanDismiss);
        Assert.True(vm.HasCompletedOperations);
        Assert.NotNull(activity.DismissCommand);
        Assert.True(activity.DismissCommand!.CanExecute(null));

        activity.DismissCommand.Execute(null);

        Assert.Empty(vm.OperationHistory);
        Assert.False(vm.HasOperationHistory);
        Assert.False(vm.HasCompletedOperations);
        Assert.Empty(vm.StatusMessage);
    }

    [AvaloniaFact]
    public async Task ClearCompletedOperationsClearsAllCompletedMessages()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        await vm.NavigateToAsync(f.Root);

        await vm.DeleteItemsAsync(new[] { f.File("remove1.txt").Path });
        await vm.DeleteItemsAsync(new[] { f.File("remove2.txt").Path });

        Assert.Equal(2, vm.OperationHistory.Count);
        Assert.True(vm.HasCompletedOperations);
        Assert.True(vm.ClearCompletedOperationsCommand.CanExecute(null));

        vm.ClearCompletedOperationsCommand.Execute(null);

        Assert.Empty(vm.OperationHistory);
        Assert.False(vm.HasOperationHistory);
        Assert.False(vm.HasCompletedOperations);
        Assert.Empty(vm.StatusMessage);
    }

    [AvaloniaFact]
    public void ClearStatusCommandClearsStatusMessage()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();

        Assert.False(vm.HasStatusMessage);
        Assert.False(vm.ClearStatusCommand.CanExecute(null));

        vm.StatusMessage = "Operation finished successfully";

        Assert.True(vm.HasStatusMessage);
        Assert.True(vm.ClearStatusCommand.CanExecute(null));

        vm.ClearStatusCommand.Execute(null);

        Assert.Equal(string.Empty, vm.StatusMessage);
        Assert.False(vm.HasStatusMessage);
        Assert.False(vm.ClearStatusCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task ClearMessagesClearsStatusAndCompletedOperations()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        await vm.NavigateToAsync(f.Root);

        Assert.False(vm.ClearMessagesCommand.CanExecute(null));

        await vm.DeleteItemsAsync(new[] { f.File("remove.txt").Path });

        Assert.True(vm.HasStatusMessage);
        Assert.True(vm.HasCompletedOperations);
        Assert.True(vm.ClearMessagesCommand.CanExecute(null));

        vm.ClearMessagesCommand.Execute(null);

        Assert.Equal(string.Empty, vm.StatusMessage);
        Assert.Empty(vm.OperationHistory);
        Assert.False(vm.HasCompletedOperations);
        Assert.False(vm.ClearMessagesCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task WhenShowStatusMessagesIsFalseCompletedOperationsAndStatusMessagesAreHidden()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        await vm.NavigateToAsync(f.Root);
        vm.ShowStatusMessages = false;

        await vm.DeleteItemsAsync(new[] { f.File("remove.txt").Path });

        Assert.Single(vm.OperationHistory);
        Assert.Empty(vm.VisibleOperations);
        Assert.False(vm.HasVisibleOperations);
        Assert.False(vm.HasOperationHistory);
        Assert.False(vm.HasCompletedOperations);
        Assert.False(vm.HasStatusMessage);

        vm.ShowStatusMessages = true;
        Assert.Single(vm.VisibleOperations);
        Assert.True(vm.HasVisibleOperations);
        Assert.True(vm.HasOperationHistory);
        Assert.True(vm.HasCompletedOperations);
        Assert.True(vm.HasStatusMessage);
    }

    [AvaloniaFact]
    public async Task ActiveOperationCannotBeDismissedWhileRunning()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        await vm.NavigateToAsync(f.Root);
        await f.Clipboard.Object.CopyAsync(new[] { f.File("source.txt").Path });
        var pasteStarted = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pasteFinished = new TaskCompletionSource<PasteResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Clipboard.Setup(x => x.PasteAsync(f.Root, It.IsAny<CancellationToken>(),
                It.IsAny<IProgress<PasteProgressEventArgs>?>(), It.IsAny<PasteConflictResolver?>(), It.IsAny<PasteSnapshot?>()))
            .Returns((string _, CancellationToken token, IProgress<PasteProgressEventArgs>? _, PasteConflictResolver? _, PasteSnapshot? _) =>
            {
                pasteStarted.TrySetResult(token);
                return pasteFinished.Task;
            });

        var paste = vm.PasteCommand.ExecuteAsync(null);
        await pasteStarted.Task;

        var activity = Assert.Single(vm.OperationHistory);
        Assert.True(activity.IsActive);
        Assert.False(activity.CanDismiss);
        Assert.False(vm.HasCompletedOperations);
        Assert.False(vm.ClearCompletedOperationsCommand.CanExecute(null));

        // Attempting to dismiss while active does nothing
        vm.DismissOperation(activity);
        Assert.Single(vm.OperationHistory);

        pasteFinished.SetResult(new PasteResult(Array.Empty<PasteItemResult>(), isCancelled: false));
        await paste;

        Assert.False(activity.IsActive);
        Assert.True(activity.CanDismiss);
        Assert.True(vm.HasCompletedOperations);
        Assert.True(vm.ClearCompletedOperationsCommand.CanExecute(null));

        vm.DismissOperation(activity);
        Assert.Empty(vm.OperationHistory);
    }

    [AvaloniaFact]
    public async Task BusyNavigationDisablesOperationsAndPublishesAvailabilityChanges()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        await vm.NavigateToAsync(f.Root);
        vm.SetSelectedItems(new[] { f.File("selected.txt") });
        await f.Clipboard.Object.CopyAsync(new[] { f.File("copied.txt").Path });
        var completion = new TaskCompletionSource<IEnumerable<object>>();
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(f.Folder("slow"), It.IsAny<CancellationToken>()))
            .Returns(completion.Task);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var navigation = vm.NavigateToAsync(f.Folder("slow"));
        Assert.True(vm.IsBusy);
        Assert.True(vm.IsWorking);
        Assert.False(vm.CanGoUp);
        Assert.False(vm.CanGoBack);
        Assert.False(vm.CanOperateOnSelection);
        Assert.False(vm.CanRename);
        Assert.False(vm.CanPaste);
        Assert.False(vm.NavigateToCommand.CanExecute(f.Root));
        completion.SetResult(Array.Empty<object>());
        await navigation;
        Assert.False(vm.IsBusy);
        Assert.True(vm.CanGoBack);
        Assert.True(vm.CanPaste);
        Assert.Contains(nameof(vm.IsBusy), changed);
        Assert.Contains(nameof(vm.CanOperateOnSelection), changed);
        Assert.Contains(nameof(vm.CanPaste), changed);
    }

    [AvaloniaFact]
    public async Task NavigationPassesCancellationTokenToDirectoryListing()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(f.Folder("cancelled"), cancellation.Token))
            .Returns(Task.FromCanceled<IEnumerable<object>>(cancellation.Token));

        await vm.NavigateToAsync(f.Folder("cancelled"), cancellation.Token);

        f.FileSystem.Verify(x => x.GetFileSystemObjectsAsync(f.Folder("cancelled"), cancellation.Token), Times.Once);
        Assert.Empty(vm.CurrentPath);
        Assert.False(vm.IsWorking);
    }

    [AvaloniaFact]
    public async Task FailedBackKeepsCurrentFilesSelectionAndHistoryUntilSuccessfulRetry()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        var a = f.Folder("A");
        var b = f.Folder("B");
        var item = f.File("B/keep.txt");
        f.Listings[b] = new FileSystemObject[] { item };
        await vm.NavigateToAsync(a);
        await vm.NavigateToAsync(b);
        vm.SetSelectedItems(new[] { item });
        var failedLoad = new TaskCompletionSource<IEnumerable<object>>();
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(a, It.IsAny<CancellationToken>())).Returns(failedLoad.Task);
        var back = vm.GoBackCommand.ExecuteAsync(null);
        Assert.True(vm.IsWorking);
        Assert.Equal(b, vm.CurrentPath);
        Assert.Same(item, Assert.Single(vm.Files));
        Assert.Same(item, vm.SelectedFile);
        failedLoad.SetException(new IOException("blocked"));
        await back;
        Assert.Equal(b, vm.CurrentPath);
        Assert.Same(item, Assert.Single(vm.Files));
        Assert.Same(item, vm.SelectedFile);
        Assert.True(vm.CanGoBack);
        Assert.False(vm.CanGoForward);
        Assert.Contains("blocked", vm.StatusMessage);
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(a, It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<object>());
        await vm.GoBackCommand.ExecuteAsync(null);
        Assert.Equal(a, vm.CurrentPath);
        Assert.False(vm.CanGoBack);
        Assert.True(vm.CanGoForward);
        await vm.GoForwardCommand.ExecuteAsync(null);
        Assert.Equal(b, vm.CurrentPath);
        Assert.True(vm.CanGoBack);
        Assert.False(vm.CanGoForward);
        // Failed direct navigation must not introduce a new history entry either.
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(f.Folder("missing"), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("missing"));
        await vm.NavigateToAsync(f.Folder("missing"));
        await vm.GoBackCommand.ExecuteAsync(null);
        Assert.Equal(a, vm.CurrentPath);
    }

    [AvaloniaFact]
    public async Task RefreshRetainsSelectionByPathButNavigationClearsIt()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        var first = f.File("keep.txt");
        f.Listings[f.Root] = new FileSystemObject[] { first, f.File("gone.txt") };
        await vm.NavigateToAsync(f.Root);
        vm.SetSelectedItems(vm.Files.ToArray());
        var replacement = f.File("keep.txt");
        f.Listings[f.Root] = new FileSystemObject[] { replacement };
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Same(replacement, Assert.Single(vm.SelectedItems));
        await vm.NavigateToAsync(f.Folder("other"));
        Assert.Empty(vm.SelectedItems);
    }

    [AvaloniaFact]
    public async Task CancelSearchCancelsTokenAndDiscardsLateResultsWithoutLosingListing()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        var original = f.File("original.txt");
        f.Listings[f.Root] = new FileSystemObject[] { original };
        await vm.NavigateToAsync(f.Root);
        var completion = new TaskCompletionSource<IEnumerable<object>>();
        CancellationToken observed = default;
        f.Search.Setup(x => x.SearchAsync("old", f.Root, It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>()))
            .Returns((string query, string path, CancellationToken token, IProgress<IReadOnlyList<object>>? found) => { observed = token; return completion.Task; });
        vm.SearchQuery = "old";
        // Explicit Search bypasses debounce, deterministically reaching the delayed fake.
        var search = vm.SearchCommand.ExecuteAsync(null);
        Assert.True(vm.IsSearching);
        Assert.True(vm.IsBusy);
        Assert.True(vm.CanCancelSearch);
        Assert.False(vm.CanGoUp);
        vm.CancelSearchCommand.Execute(null);
        Assert.True(observed.IsCancellationRequested);
        Assert.False(vm.IsBusy);
        Assert.False(vm.CanCancelSearch);
        Assert.Empty(vm.SearchQuery);
        completion.SetResult(new object[] { f.File("stale.txt") });
        await search;
        Assert.Same(original, Assert.Single(vm.Files));
        // Item counts live in the pane header; cancellation restores neutral status.
        Assert.Equal(string.Empty, vm.StatusMessage);
        Assert.False(vm.IsSearching);
        Assert.False(vm.CanCancelSearch);
    }

    [AvaloniaFact]
    public async Task NavigationCancelsDelayedSearchAndRejectsItsLateCompletion()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        await vm.NavigateToAsync(f.Root);
        var completion = new TaskCompletionSource<IEnumerable<object>>();
        CancellationToken observed = default;
        f.Search.Setup(x => x.SearchAsync("old", f.Root, It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>()))
            .Returns((string query, string path, CancellationToken token, IProgress<IReadOnlyList<object>>? found) => { observed = token; return completion.Task; });
        vm.SearchQuery = "old";
        var search = vm.SearchCommand.ExecuteAsync(null);
        var destination = f.Folder("next");
        var next = f.File("next/current.txt");
        f.Listings[destination] = new FileSystemObject[] { next };
        // Direct navigation is allowed to cancel search even though the toolbar is disabled.
        await vm.NavigateToAsync(destination);
        Assert.True(observed.IsCancellationRequested);
        completion.SetResult(new object[] { f.File("stale.txt") });
        await search;
        Assert.Equal(destination, vm.CurrentPath);
        Assert.Same(next, Assert.Single(vm.Files));
        Assert.False(vm.IsBusy);
        Assert.False(vm.CanCancelSearch);
        Assert.True(vm.CanGoBack);
    }

    [AvaloniaFact]
    public async Task NewerSearchWinsEvenWhenOldServiceIgnoresCancellation()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        await vm.NavigateToAsync(f.Root);
        var old = new TaskCompletionSource<IEnumerable<object>>();
        f.Search.Setup(x => x.SearchAsync("old", f.Root, It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>())).Returns(old.Task);
        var current = f.File("new.txt");
        f.Search.Setup(x => x.SearchAsync("new", f.Root, It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>())).ReturnsAsync(new object[] { current });
        vm.SearchQuery = "old";
        var pending = vm.SearchCommand.ExecuteAsync(null);
        vm.SearchQuery = "new";
        // Call Search via its public command method after the old command completes: the
        // query's own debounce is independent of AsyncRelayCommand's execution gate.
        old.SetResult(new object[] { f.File("old.txt") });
        await pending;
        Assert.DoesNotContain(vm.Files, item => item.Name == "old.txt");
        Assert.True(vm.IsSearching, "The stale search must not clear the newer generation's busy state.");
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.Same(current, Assert.Single(vm.Files));
        Assert.Equal("Found 1 items", vm.StatusMessage);
        Assert.False(vm.IsBusy);
        Assert.True(vm.CanCancelSearch);
        vm.CancelSearchCommand.Execute(null);
    }

    [AvaloniaTheory]
    [InlineData("edit")]
    [InlineData("cancel")]
    [InlineData("clear")]
    public async Task QueryChangesDuringDelayedRefreshResumeOnlyCurrentQuery(string change)
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        await vm.NavigateToAsync(f.Root);
        var staleSearch = new TaskCompletionSource<IEnumerable<object>>();
        CancellationToken staleToken = default;
        f.Search.Setup(x => x.SearchAsync("old", f.Root, It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>()))
            .Returns((string query, string path, CancellationToken token, IProgress<IReadOnlyList<object>>? found) => { staleToken = token; return staleSearch.Task; });
        vm.SearchQuery = "old";
        var oldSearch = vm.SearchCommand.ExecuteAsync(null);
        var listing = new TaskCompletionSource<IEnumerable<object>>();
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(f.Root, It.IsAny<CancellationToken>())).Returns(listing.Task);
        var refresh = vm.RefreshIfAffectedAsync(new[] { f.Root });
        Assert.True(vm.IsWorking);
        Assert.True(staleToken.IsCancellationRequested);
        var current = f.File("new-result.txt");
        f.Search.Setup(x => x.SearchAsync("new", f.Root, It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>()))
            .ReturnsAsync(new object[] { current });
        if (change == "edit") vm.SearchQuery = "new";
        else if (change == "cancel") vm.CancelSearchCommand.Execute(null);
        else vm.SearchQuery = string.Empty;
        var refreshed = f.File("refreshed.txt");
        listing.SetResult(new object[] { refreshed });
        await refresh;
        Assert.Same(change == "edit" ? current : refreshed, Assert.Single(vm.Files));
        Assert.Equal(change == "edit" ? "Found 1 items" : string.Empty, vm.StatusMessage);
        Assert.Equal(change == "edit" ? "new" : string.Empty, vm.SearchQuery);
        // A service that ignores cancellation must not replace either listing or status.
        staleSearch.SetResult(new object[] { f.File("stale.txt") });
        await oldSearch;
        Assert.Same(change == "edit" ? current : refreshed, Assert.Single(vm.Files));
        Assert.Equal(change == "edit" ? "Found 1 items" : string.Empty, vm.StatusMessage);
        Assert.False(vm.IsBusy);
        Assert.Equal(change == "edit", vm.CanCancelSearch);
        f.Search.Verify(x => x.SearchAsync("old", f.Root, It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>()), Times.Once);
        f.Search.Verify(x => x.SearchAsync("new", f.Root, It.IsAny<CancellationToken>(), It.IsAny<IProgress<IReadOnlyList<object>>?>()),
            change == "edit" ? Times.Once() : Times.Never());
        vm.CancelSearchCommand.Execute(null);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AncestorDeleteOrRenameRefreshRecoversWithoutStaleFiles(bool rename)
    {
        using var temp = new TemporaryDirectory();
        var ancestor = temp.Folder("ancestor");
        var child = temp.Folder("ancestor/child");
        temp.File("ancestor/child/stale.txt");
        var f = new ExplorerFixture();
        var service = new FileSystemService();
        var vm = new MacExplorer.ViewModels.FileBrowserViewModel(service, f.Clipboard.Object, f.Search.Object,
            new UndoRedoService(service));
        await vm.NavigateToAsync(child);
        vm.SetSelectedItems(vm.Files.ToArray());
        Assert.Single(vm.SelectedItems);
        if (rename) await service.RenameAsync(ancestor, "renamed");
        else await service.DeleteAsync(ancestor, permanently: true);
        // Mutation announcements name the changed item's parent, not this nested pane.
        await vm.RefreshIfAffectedAsync(new[] { temp.Path });
        Assert.Equal(temp.Path, vm.CurrentPath);
        Assert.Empty(vm.SelectedItems);
        Assert.DoesNotContain(vm.Files, x => x.Name == "stale.txt");
        Assert.Equal(rename ? 1 : 0, vm.Files.Count);
        if (rename) Assert.Equal("renamed", Assert.Single(vm.Files).Name);
        Assert.Contains("nearest accessible parent", vm.StatusMessage);
        Assert.False(vm.IsBusy);
        Assert.False(vm.CanOperateOnSelection);
        Assert.True(vm.CanGoBack);
    }

    [AvaloniaFact]
    public async Task InaccessibleCurrentFolderAndParentsClearFilesBeforeRecoveryFinishes()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        var stale = f.File("stale.txt");
        f.Listings[f.Root] = new FileSystemObject[] { stale };
        await vm.NavigateToAsync(f.Root);
        vm.SetSelectedItems(new[] { stale });
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(f.Root, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("removed"));
        var parent = Directory.GetParent(f.Root)!.FullName;
        var probe = new TaskCompletionSource<IEnumerable<object>>();
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(parent, It.IsAny<CancellationToken>())).Returns(probe.Task);
        f.FileSystem.Setup(x => x.GetParentPath(parent)).Returns((string?)null);
        var refresh = vm.RefreshIfAffectedAsync(new[] { parent });
        Assert.True(vm.IsWorking);
        Assert.Empty(vm.Files);
        Assert.Empty(vm.SelectedItems);
        Assert.False(vm.CanOperateOnSelection);
        probe.SetException(new UnauthorizedAccessException("denied"));
        await refresh;
        Assert.Empty(vm.CurrentPath);
        Assert.Empty(vm.Files);
        Assert.False(vm.CanPaste);
        Assert.False(vm.CanGoUp);
        Assert.Contains("No accessible parent", vm.StatusMessage);
        Assert.False(vm.IsBusy);
    }

    [AvaloniaFact]
    public async Task ShowDotFilesFilteringTogglesVisibility()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        var dotFile = f.File(".gitignore");
        var regularFile = f.File("readme.md");
        var hiddenFile = f.File("secret.txt");
        hiddenFile.IsHidden = true;
        f.Listings[f.Root] = new FileSystemObject[] { dotFile, regularFile, hiddenFile };

        await vm.NavigateToAsync(f.Root);

        // By default, ShowDotFiles is false: only regularFile is shown
        Assert.False(vm.ShowDotFiles);
        Assert.Single(vm.Files);
        Assert.Equal("readme.md", vm.Files[0].Name);

        // Toggle on: all files visible
        vm.ToggleShowDotFilesCommand.Execute(null);
        Assert.True(vm.ShowDotFiles);
        Assert.Equal(3, vm.Files.Count);

        // Toggle off: back to only regularFile
        vm.ToggleShowDotFilesCommand.Execute(null);
        Assert.False(vm.ShowDotFiles);
        Assert.Single(vm.Files);
        Assert.Equal("readme.md", vm.Files[0].Name);
    }
}
