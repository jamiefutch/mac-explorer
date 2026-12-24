using System;
using System.Threading.Tasks;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using MacExplorer.Input;
using Xunit;

namespace MacExplorer.Tests.Services;

public class ExplorerShortcutsTests
{
    [Theory]
    [InlineData(Key.C, KeyModifiers.Control, ExplorerAction.Copy)]
    [InlineData(Key.X, KeyModifiers.Control, ExplorerAction.Cut)]
    [InlineData(Key.V, KeyModifiers.Control, ExplorerAction.Paste)]
    [InlineData(Key.Z, KeyModifiers.Control, ExplorerAction.Undo)]
    [InlineData(Key.Y, KeyModifiers.Control, ExplorerAction.Redo)]
    [InlineData(Key.T, KeyModifiers.Control, ExplorerAction.NewTab)]
    [InlineData(Key.W, KeyModifiers.Control, ExplorerAction.CloseTab)]
    [InlineData(Key.Tab, KeyModifiers.Control, ExplorerAction.NextTab)]
    [InlineData(Key.Tab, KeyModifiers.Control | KeyModifiers.Shift, ExplorerAction.PreviousTab)]
    [InlineData(Key.Enter, KeyModifiers.Alt, ExplorerAction.Properties)]
    [InlineData(Key.F10, KeyModifiers.Shift, ExplorerAction.ContextMenu)]
    [InlineData(Key.E, KeyModifiers.Control, ExplorerAction.FocusSearch)]
    [InlineData(Key.S, KeyModifiers.Control, ExplorerAction.FocusSearch)]
    [InlineData(Key.N, KeyModifiers.Control, ExplorerAction.NewWindow)]
    [InlineData(Key.Left, KeyModifiers.Alt, ExplorerAction.Back)]
    [InlineData(Key.Right, KeyModifiers.Alt, ExplorerAction.Forward)]
    [InlineData(Key.Up, KeyModifiers.Alt, ExplorerAction.Up)]
    [InlineData(Key.N, KeyModifiers.Control | KeyModifiers.Shift, ExplorerAction.NewFolder)]
    [InlineData(Key.M, KeyModifiers.Control | KeyModifiers.Shift, ExplorerAction.ToggleStatusMessages)]
    [InlineData(Key.D0, KeyModifiers.Control, ExplorerAction.FocusQuickAccess)]
    [InlineData(Key.NumPad0, KeyModifiers.Control, ExplorerAction.FocusQuickAccess)]
    [InlineData(Key.E, KeyModifiers.Control | KeyModifiers.Shift, ExplorerAction.ToggleQuickAccess)]
    [InlineData(Key.F2, KeyModifiers.None, ExplorerAction.Rename)]
    [InlineData(Key.Back, KeyModifiers.None, ExplorerAction.Up)]
    [InlineData(Key.Escape, KeyModifiers.None, ExplorerAction.ClearMessages)]
    public void ExactModifierCatalogResolvesExpectedAction(Key key, KeyModifiers modifiers, ExplorerAction expected)
    {
        Assert.True(ExplorerShortcuts.TryResolve(new KeyEventArgs { Key = key, KeyModifiers = modifiers }, out var action));
        Assert.Equal(expected, action);
        Assert.False(string.IsNullOrWhiteSpace(ExplorerShortcuts.GetHint(action)));
    }

    [Theory]
    [InlineData(Key.C, KeyModifiers.Control | KeyModifiers.Alt)]
    [InlineData(Key.Enter, KeyModifiers.Control)]
    public void ExtraOrWrongModifiersDoNotInvokeFileActions(Key key, KeyModifiers modifiers) =>
        Assert.False(ExplorerShortcuts.TryResolve(new KeyEventArgs { Key = key, KeyModifiers = modifiers }, out _));

    [Fact]
    public void PermanentDeleteShortcutResolvesOnCurrentPlatform()
    {
        var shortcut = OperatingSystem.IsMacOS()
            ? new KeyEventArgs { Key = Key.Back, KeyModifiers = KeyModifiers.Meta | KeyModifiers.Shift }
            : new KeyEventArgs { Key = Key.Delete, KeyModifiers = KeyModifiers.Shift };
        Assert.True(ExplorerShortcuts.TryResolve(
            shortcut, out var action));
        Assert.Equal(ExplorerAction.PermanentDelete, action);
    }

    [Fact]
    public void ShiftBackspaceIsNotPermanentDeleteOnWindows()
    {
        if (ExplorerShortcuts.IsMacOS) return;
        Assert.False(ExplorerShortcuts.TryResolve(
            new KeyEventArgs { Key = Key.Back, KeyModifiers = KeyModifiers.Shift }, out _));
    }

    [Fact]
    public void NewTabGestureMatchesCurrentPlatform()
    {
        var gesture = ExplorerShortcuts.GetGesture(ExplorerAction.NewTab);
        Assert.Equal(ExplorerShortcuts.IsMacOS ? KeyModifiers.Meta : KeyModifiers.Control, gesture?.KeyModifiers);
    }

    [Fact]
    public async Task DispatcherHonorsCanExecuteAndAwaitsAsyncCommand()
    {
        var completion = new TaskCompletionSource<bool>();
        var enabled = false;
        var calls = 0;
        var command = new AsyncRelayCommand(async () => { calls++; await completion.Task; }, () => enabled);
        await ExplorerShortcuts.ExecuteAsync(command);
        Assert.Equal(0, calls);
        enabled = true;
        var dispatch = ExplorerShortcuts.ExecuteAsync(command);
        Assert.Equal(1, calls);
        Assert.False(dispatch.IsCompleted);
        completion.SetResult(true);
        await dispatch;
        Assert.False(command.IsRunning);
    }

    [Fact]
    public async Task DispatcherPropagatesCommandFailureToWindowGuard()
    {
        var command = new AsyncRelayCommand(() => Task.FromException(new InvalidOperationException("failure")));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ExplorerShortcuts.ExecuteAsync(command));
        Assert.Equal("failure", error.Message);
    }

    [Fact]
    public void ToggleQuickAccessGestureMatchesCurrentPlatform()
    {
        var gesture = ExplorerShortcuts.GetGesture(ExplorerAction.ToggleQuickAccess);
        Assert.Equal(Key.E, gesture?.Key);
        Assert.Equal((ExplorerShortcuts.IsMacOS ? KeyModifiers.Meta : KeyModifiers.Control) | KeyModifiers.Shift, gesture?.KeyModifiers);
        Assert.Equal(ExplorerShortcuts.IsMacOS ? "⌘⇧E" : "Ctrl+Shift+E", ExplorerShortcuts.GetHint(ExplorerAction.ToggleQuickAccess));
    }

    [Fact]
    public void FocusQuickAccessIsGlobalAndGestureMatchesCurrentPlatform()
    {
        var gesture = ExplorerShortcuts.GetGesture(ExplorerAction.FocusQuickAccess);
        Assert.Equal(Key.D0, gesture?.Key);
        Assert.Equal(ExplorerShortcuts.IsMacOS ? KeyModifiers.Meta : KeyModifiers.Control, gesture?.KeyModifiers);
        Assert.Equal(ExplorerShortcuts.IsMacOS ? "⌘0" : "Ctrl+0", ExplorerShortcuts.GetHint(ExplorerAction.FocusQuickAccess));
        Assert.True(ExplorerShortcuts.IsGlobal(ExplorerAction.FocusQuickAccess));
    }

    [Fact]
    public void PlatformNavigationAndToggleHiddenShortcutsResolve()
    {
        if (ExplorerShortcuts.IsMacOS)
        {
            Assert.True(ExplorerShortcuts.TryResolve(new KeyEventArgs { Key = Key.Up, KeyModifiers = KeyModifiers.Meta }, out var up));
            Assert.Equal(ExplorerAction.Up, up);
            Assert.True(ExplorerShortcuts.TryResolve(new KeyEventArgs { Key = Key.Down, KeyModifiers = KeyModifiers.Meta }, out var openDown));
            Assert.Equal(ExplorerAction.Open, openDown);
            Assert.True(ExplorerShortcuts.TryResolve(new KeyEventArgs { Key = Key.O, KeyModifiers = KeyModifiers.Meta }, out var openO));
            Assert.Equal(ExplorerAction.Open, openO);
            Assert.True(ExplorerShortcuts.TryResolve(new KeyEventArgs { Key = Key.OemPeriod, KeyModifiers = KeyModifiers.Meta | KeyModifiers.Shift }, out var toggle));
            Assert.Equal(ExplorerAction.ToggleHiddenFiles, toggle);
            Assert.True(ExplorerShortcuts.TryResolve(new KeyEventArgs { Key = Key.M, KeyModifiers = KeyModifiers.Meta | KeyModifiers.Shift }, out var toggleMsg));
            Assert.Equal(ExplorerAction.ToggleStatusMessages, toggleMsg);
            Assert.True(ExplorerShortcuts.TryResolve(new KeyEventArgs { Key = Key.M, KeyModifiers = KeyModifiers.Meta }, out var minimize));
            Assert.Equal(ExplorerAction.MinimizeWindow, minimize);
            Assert.True(ExplorerShortcuts.TryResolve(new KeyEventArgs { Key = Key.F, KeyModifiers = KeyModifiers.Control | KeyModifiers.Meta }, out var fullScreen));
            Assert.Equal(ExplorerAction.ToggleFullScreen, fullScreen);
            Assert.True(ExplorerShortcuts.TryResolve(new KeyEventArgs { Key = Key.OemTilde, KeyModifiers = KeyModifiers.Meta }, out var cycle));
            Assert.Equal(ExplorerAction.CycleWindows, cycle);
            Assert.True(ExplorerShortcuts.TryResolve(new KeyEventArgs { Key = Key.Oem3, KeyModifiers = KeyModifiers.Meta }, out var cycleAlias));
            Assert.Equal(ExplorerAction.CycleWindows, cycleAlias);
            Assert.True(ExplorerShortcuts.TryResolve(new KeyEventArgs { Key = Key.F, KeyModifiers = KeyModifiers.Control }, out var fill));
            Assert.Equal(ExplorerAction.FillWindow, fill);
        }
        else
        {
            Assert.True(ExplorerShortcuts.TryResolve(new KeyEventArgs { Key = Key.H, KeyModifiers = KeyModifiers.Control }, out var toggle));
            Assert.Equal(ExplorerAction.ToggleHiddenFiles, toggle);
            Assert.True(ExplorerShortcuts.TryResolve(new KeyEventArgs { Key = Key.F11, KeyModifiers = KeyModifiers.None }, out var fullScreen));
            Assert.Equal(ExplorerAction.ToggleFullScreen, fullScreen);
        }
    }

    [Theory]
    [InlineData(ExplorerAction.FillWindow, "🌐⌃F")]
    [InlineData(ExplorerAction.CenterWindow, "🌐⌃C")]
    [InlineData(ExplorerAction.ReturnWindowSize, "🌐⌃R")]
    [InlineData(ExplorerAction.TileLeft, "🌐⌃←")]
    [InlineData(ExplorerAction.TileRight, "🌐⌃→")]
    [InlineData(ExplorerAction.TileTop, "🌐⌃↑")]
    [InlineData(ExplorerAction.TileBottom, "🌐⌃↓")]
    [InlineData(ExplorerAction.ArrangeLeftRight, "🌐⌃⇧←")]
    [InlineData(ExplorerAction.ArrangeRightLeft, "🌐⌃⇧→")]
    [InlineData(ExplorerAction.ArrangeTopBottom, "🌐⌃⇧↑")]
    [InlineData(ExplorerAction.ArrangeBottomTop, "🌐⌃⇧↓")]
    public void WindowMenuActionsAreGlobalAndHaveFinderHintsOnMac(ExplorerAction action, string macHint)
    {
        Assert.True(ExplorerShortcuts.IsGlobal(action));
        var expected = ExplorerShortcuts.IsMacOS ? macHint : string.Empty;
        Assert.Equal(expected, ExplorerShortcuts.GetHint(action));
    }

    [Fact]
    public void MacWindowMenuShortcutHelperDefinesExactFinderKeyEquivalents()
    {
        var ctrlFn = MacExplorer.Services.MacWindowMenuShortcutHelper.ModifierControl
            | MacExplorer.Services.MacWindowMenuShortcutHelper.ModifierFunction;
        var ctrlFnShift = ctrlFn | MacExplorer.Services.MacWindowMenuShortcutHelper.ModifierShift;

        Assert.Equal(1UL << 23, MacExplorer.Services.MacWindowMenuShortcutHelper.ModifierFunction);
        Assert.Equal(("f", ctrlFn), MacExplorer.Services.MacWindowMenuShortcutHelper.WindowItemShortcuts["Fill"]);
        Assert.Equal(("c", ctrlFn), MacExplorer.Services.MacWindowMenuShortcutHelper.WindowItemShortcuts["Center"]);

        var moveResize = MacExplorer.Services.MacWindowMenuShortcutHelper.MoveAndResizeShortcuts;
        Assert.Equal(("\uF702", ctrlFn), moveResize["Left"]);
        Assert.Equal(("\uF703", ctrlFn), moveResize["Right"]);
        Assert.Equal(("\uF700", ctrlFn), moveResize["Top"]);
        Assert.Equal(("\uF701", ctrlFn), moveResize["Bottom"]);
        Assert.Equal(("\uF702", ctrlFnShift), moveResize["Left & Right"]);
        Assert.Equal(("\uF703", ctrlFnShift), moveResize["Right & Left"]);
        Assert.Equal(("\uF700", ctrlFnShift), moveResize["Top & Bottom"]);
        Assert.Equal(("\uF701", ctrlFnShift), moveResize["Bottom & Top"]);
        Assert.Equal(("r", ctrlFn), moveResize["Return to Previous Size"]);

        _ = MacExplorer.Services.MacWindowMenuShortcutHelper.TryApplyFinderWindowShortcuts();
    }
}
