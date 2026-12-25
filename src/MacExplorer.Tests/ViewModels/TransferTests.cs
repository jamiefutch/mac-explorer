using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using MacExplorer.Dialogs;
using MacExplorer.Services;
using MacExplorer.ViewModels;
using Moq;
using Xunit;

namespace MacExplorer.Tests.ViewModels;

public class TransferTests
{
    private static (MainWindowViewModel Vm, TemporaryDirectory Temp, string Left, string Right) Create()
    {
        var temp = new TemporaryDirectory();
        var fileSystem = new TrashingFileSystem(temp.Folder("trash"));
        var clipboard = new ClipboardService(fileSystem);
        var undo = new UndoRedoService(fileSystem);
        FileBrowserViewModel Browser() => new(fileSystem, clipboard, new SearchService(fileSystem), undo);
        var left = Browser();
        var vm = new MainWindowViewModel(left, new SidebarViewModel(), Mock.Of<IDualPaneService>(), left, Browser(),
            dialogs: Mock.Of<IExplorerDialogService>());
        return (vm, temp, temp.Folder("left"), temp.Folder("right"));
    }

    [AvaloniaFact]
    public async Task MovesTheSelectionToTheOtherPaneAndUndoesItInOneStep()
    {
        var (vm, temp, left, right) = Create();
        using var _ = temp;
        foreach (var name in new[] { "a", "b", "c" }) File.WriteAllText(Path.Combine(left, name), name);
        await vm.LeftBrowser.NavigateToAsync(left);
        vm.LeftBrowser.SetSelectedItems(vm.LeftBrowser.Files.ToArray());
        Assert.False(vm.MoveToOtherPaneCommand.CanExecute(null));

        vm.IsDualPaneVisible = true;
        await vm.RightBrowser.NavigateToAsync(right);
        Assert.True(vm.MoveToOtherPaneCommand.CanExecute(null));
        await vm.MoveToOtherPaneCommand.ExecuteAsync(null);
        Assert.Empty(Directory.GetFiles(left));
        Assert.Equal(3, Directory.GetFiles(right).Length);
        // Peers refresh in the background after the operation is announced.
        for (var i = 0; i < 200 && vm.RightBrowser.Files.Count < 3; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.Equal(3, vm.RightBrowser.Files.Count);
        Assert.False(vm.MoveToOtherPaneCommand.CanExecute(null));

        for (var i = 0; i < 200 && vm.LeftBrowser.IsBusy; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        await vm.LeftBrowser.UndoCommand.ExecuteAsync(null);
        Assert.Equal(3, Directory.GetFiles(left).Length);
        Assert.False(vm.LeftBrowser.CanUndo);
    }

    [AvaloniaFact]
    public async Task CopiesFromTheRightPaneToTheLeftAndIsDisabledForTheSameFolder()
    {
        var (vm, temp, left, right) = Create();
        using var _ = temp;
        File.WriteAllText(Path.Combine(right, "r"), "r");
        vm.IsDualPaneVisible = true;
        await vm.LeftBrowser.NavigateToAsync(left);
        await vm.RightBrowser.NavigateToAsync(right);
        vm.ActivateBrowser(vm.RightBrowser);
        vm.RightBrowser.SetSelectedItems(vm.RightBrowser.Files.ToArray());
        await vm.CopyToOtherPaneCommand.ExecuteAsync(null);
        Assert.True(File.Exists(Path.Combine(left, "r")) && File.Exists(Path.Combine(right, "r")));

        await vm.LeftBrowser.NavigateToAsync(right);
        vm.RightBrowser.SetSelectedItems(vm.RightBrowser.Files.ToArray());
        Assert.False(vm.CopyToOtherPaneCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task TrashingSeveralItemsUndoesInOneStep()
    {
        var (vm, temp, left, _) = Create();
        using var _2 = temp;
        foreach (var name in new[] { "a", "b" }) File.WriteAllText(Path.Combine(left, name), name);
        await vm.LeftBrowser.NavigateToAsync(left);
        await vm.LeftBrowser.DeleteItemsAsync(Directory.GetFiles(left));
        Assert.Empty(Directory.GetFiles(left));
        await vm.LeftBrowser.UndoCommand.ExecuteAsync(null);
        Assert.Equal(2, Directory.GetFiles(left).Length);
    }

    [AvaloniaFact]
    public async Task UndoesThePasteOfAReadOnlyFolder()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses macOS folder protection.");
        using var temp = new TemporaryDirectory();
        var fileSystem = new TrashingFileSystem(temp.Folder("trash"));
        var clipboard = new ClipboardService(fileSystem);
        var browser = new FileBrowserViewModel(fileSystem, clipboard, new SearchService(fileSystem), new UndoRedoService(fileSystem));
        var source = temp.Folder("box");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(source, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var target = temp.Folder("target");
        await clipboard.CopyAsync(new[] { source });
        await browser.NavigateToAsync(target);

        await browser.PasteCommand.ExecuteAsync(null);
        Assert.Single(Directory.GetDirectories(target));
        await browser.UndoCommand.ExecuteAsync(null);

        Assert.Empty(Directory.GetDirectories(target));
    }
}
