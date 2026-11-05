using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using MacExplorer.Models;
using Moq;
using Xunit;

namespace MacExplorer.Tests.ViewModels;

public class DeepHistoryTests
{
    [AvaloniaFact]
    public async Task BackPressedDuringFolderLoadQueuesAndExecutesWhenIdle()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        var a = f.Folder("A");
        var b = f.Folder("B");
        var c = f.Folder("C");
        await vm.NavigateToAsync(a);
        await vm.NavigateToAsync(b);
        var slow = new TaskCompletionSource<IEnumerable<object>>();
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(c, It.IsAny<CancellationToken>())).Returns(slow.Task);
        var navigation = vm.NavigateToAsync(c);
        Assert.True(vm.IsWorking);

        // The press lands mid-load: it must queue, not drop.
        await vm.GoBackCommand.ExecuteAsync(null);
        Assert.True(vm.IsWorking);
        Assert.Equal(b, vm.CurrentPath);

        slow.SetResult(Array.Empty<object>());
        await navigation;
        await Task.Delay(50);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        // The queued Back drained after the load: C -> B, and the stack is intact.
        Assert.Equal(b, vm.CurrentPath);
        Assert.True(vm.CanGoBack);
        Assert.True(vm.CanGoForward);
    }

    [AvaloniaFact]
    public async Task QueuedBackPressesChainThroughMultipleLevels()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        var a = f.Folder("A");
        var b = f.Folder("B");
        var c = f.Folder("C");
        var d = f.Folder("D");
        await vm.NavigateToAsync(a);
        await vm.NavigateToAsync(b);
        await vm.NavigateToAsync(c);
        var slow = new TaskCompletionSource<IEnumerable<object>>();
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(d, It.IsAny<CancellationToken>())).Returns(slow.Task);
        var navigation = vm.NavigateToAsync(d);
        Assert.True(vm.IsWorking);

        await vm.GoBackCommand.ExecuteAsync(null);
        await vm.GoBackCommand.ExecuteAsync(null);

        slow.SetResult(Array.Empty<object>());
        await navigation;
        await Task.Delay(50);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        await Task.Delay(50);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        // D -> C -> B: both queued presses drained one level at a time.
        Assert.Equal(b, vm.CurrentPath);
    }

    [AvaloniaFact]
    public async Task FailedNavigationClearsQueuedBackPresses()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        var a = f.Folder("A");
        var b = f.Folder("B");
        var broken = f.Folder("broken");
        await vm.NavigateToAsync(a);
        await vm.NavigateToAsync(b);
        var failing = new TaskCompletionSource<IEnumerable<object>>();
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(broken, It.IsAny<CancellationToken>())).Returns(failing.Task);
        var navigation = vm.NavigateToAsync(broken);
        Assert.True(vm.IsWorking);

        await vm.GoBackCommand.ExecuteAsync(null);

        failing.SetException(new IOException("unreadable"));
        await navigation;
        await Task.Delay(50);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        // The failure stays put; the queued Back is not replayed against it.
        Assert.Equal(b, vm.CurrentPath);
        Assert.True(vm.CanGoBack);
        Assert.Contains("unreadable", vm.StatusMessage);
    }

    [AvaloniaFact]
    public async Task BackPressedMidFlightThroughTheCommandGateChainsBothMoves()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        var a = f.Folder("A");
        var b = f.Folder("B");
        var c = f.Folder("C");
        await vm.NavigateToAsync(a);
        await vm.NavigateToAsync(b);
        await vm.NavigateToAsync(c);
        var slow = new TaskCompletionSource<IEnumerable<object>>();
        f.FileSystem.Setup(x => x.GetFileSystemObjectsAsync(b, It.IsAny<CancellationToken>())).Returns(slow.Task);

        // Go through ExplorerShortcuts.ExecuteAsync, exactly like the toolbar button and
        // keyboard shortcut: it checks CanExecute first, which is where a second press
        // used to be dropped while the first Back was still in flight.
        var first = MacExplorer.Input.ExplorerShortcuts.ExecuteAsync(vm.GoBackCommand);
        Assert.True(vm.IsWorking);
        await MacExplorer.Input.ExplorerShortcuts.ExecuteAsync(vm.GoBackCommand);
        Assert.True(vm.IsWorking);

        slow.SetResult(Array.Empty<object>());
        await first;
        await Task.Delay(50);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.Equal(a, vm.CurrentPath);
        Assert.False(vm.CanGoBack);
        Assert.True(vm.CanGoForward);
    }

    [AvaloniaFact]
    public async Task BackAndForwardStacksAreArbitrarilyDeep()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        var a = f.Folder("A");
        var b = f.Folder("B");
        var c = f.Folder("C");
        var d = f.Folder("D");
        foreach (var path in new[] { a, b, c, d })
            f.Listings[path] = new FileSystemObject[] { f.File(path[(f.Root.Length + 1)..] + "/item.txt") };

        await vm.NavigateToAsync(a);
        await vm.NavigateToAsync(b);
        await vm.NavigateToAsync(c);
        await vm.NavigateToAsync(d);

        await vm.GoBackCommand.ExecuteAsync(null);
        Assert.Equal(c, vm.CurrentPath);
        Assert.True(vm.CanGoBack);
        await vm.GoBackCommand.ExecuteAsync(null);
        Assert.Equal(b, vm.CurrentPath);
        await vm.GoBackCommand.ExecuteAsync(null);
        Assert.Equal(a, vm.CurrentPath);
        Assert.False(vm.CanGoBack);
        Assert.True(vm.CanGoForward);

        await vm.GoForwardCommand.ExecuteAsync(null);
        Assert.Equal(b, vm.CurrentPath);
        await vm.GoForwardCommand.ExecuteAsync(null);
        Assert.Equal(c, vm.CurrentPath);
        await vm.GoForwardCommand.ExecuteAsync(null);
        Assert.Equal(d, vm.CurrentPath);
        Assert.False(vm.CanGoForward);
        Assert.True(vm.CanGoBack);
    }

    [AvaloniaFact]
    public async Task SelectionIsRestoredAtEveryDepthOfTheBackStack()
    {
        var f = new ExplorerFixture();
        var vm = f.Browser();
        var a = f.Folder("A");
        var b = f.Folder("B");
        var c = f.Folder("C");
        var aItem = f.File("A/a-item.txt");
        var bItem = f.File("B/b-item.txt");
        f.Listings[a] = new FileSystemObject[] { aItem };
        f.Listings[b] = new FileSystemObject[] { bItem };
        f.Listings[c] = new FileSystemObject[] { f.File("C/c-item.txt") };

        await vm.NavigateToAsync(a);
        vm.SetSelectedItems(new[] { vm.Files.Single(x => x.Path == aItem.Path) });
        await vm.NavigateToAsync(b);
        vm.SetSelectedItems(new[] { vm.Files.Single(x => x.Path == bItem.Path) });
        await vm.NavigateToAsync(c);

        await vm.GoBackCommand.ExecuteAsync(null);
        Assert.Equal(b, vm.CurrentPath);
        Assert.Equal(bItem.Path, vm.SelectedFile?.Path);

        await vm.GoBackCommand.ExecuteAsync(null);
        Assert.Equal(a, vm.CurrentPath);
        Assert.Equal(aItem.Path, vm.SelectedFile?.Path);

        await vm.GoForwardCommand.ExecuteAsync(null);
        Assert.Equal(b, vm.CurrentPath);
        Assert.Equal(bItem.Path, vm.SelectedFile?.Path);

        await vm.GoForwardCommand.ExecuteAsync(null);
        Assert.Equal(c, vm.CurrentPath);
        Assert.Empty(vm.SelectedItems);
    }
}
