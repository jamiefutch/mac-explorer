using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;

namespace MacExplorer.Input;

public enum ExplorerAction
{
    FocusAddress, FocusSearch, Back, Forward, Up, Refresh, Copy, Cut, Paste,
    SelectAll, Rename, NewFolder, Open, Delete, PermanentDelete, Undo, Redo,
    NewTab, CloseTab, NextTab, PreviousTab, NewWindow, Properties, ContextMenu,
    ToggleHiddenFiles, ToggleStatusMessages, ClearMessages, FocusQuickAccess, ToggleQuickAccess,
    CopyToOtherPane, MoveToOtherPane, FilterFolder, QuickJump, TogglePreview, QuickLook,
    NewFile, Duplicate, OpenInNewTab, OpenWith, Reveal, OpenTerminal, DiskUsage,
    MinimizeWindow, ToggleFullScreen, CycleWindows,
    FillWindow, CenterWindow, ReturnWindowSize,
    TileLeft, TileRight, TileTop, TileBottom,
    ArrangeLeftRight, ArrangeRightLeft, ArrangeTopBottom, ArrangeBottomTop, OpenSettings
}

/// <summary>One exact-modifier shortcut catalog for execution and visible hints.</summary>
public static class ExplorerShortcuts
{
    public static bool IsMacOS => OperatingSystem.IsMacOS();
    private static string Primary => IsMacOS ? "⌘" : "Ctrl+";
    private static KeyModifiers PrimaryModifiers => IsMacOS ? KeyModifiers.Meta : KeyModifiers.Control;

    public static IReadOnlyDictionary<string, string> Hints { get; } = new Dictionary<string, string>
    {
        ["FocusAddress"] = $"{Primary}L / Alt+D", ["FocusSearch"] = $"{Primary}S / {Primary}E",
        ["Back"] = IsMacOS ? "⌘[ / Alt+Left" : "Alt+Left",
        ["Forward"] = IsMacOS ? "⌘] / Alt+Right" : "Alt+Right",
        ["Up"] = IsMacOS ? "⌘Up / Alt+Up" : "Alt+Up / Backspace",
        ["Refresh"] = IsMacOS ? "⌘R / F5" : "F5", ["Copy"] = $"{Primary}C",
        ["Cut"] = $"{Primary}X", ["Paste"] = $"{Primary}V", ["SelectAll"] = $"{Primary}A",
        ["Rename"] = "F2", ["NewFolder"] = IsMacOS ? "⌘⇧N" : "Ctrl+Shift+N",
        ["Open"] = IsMacOS ? "Enter / ⌘Down / ⌘O" : "Enter",
        ["Delete"] = IsMacOS ? "⌘Backspace" : "Delete",
        ["PermanentDelete"] = IsMacOS ? "⌘⇧Backspace" : "Shift+Delete",
        ["Undo"] = $"{Primary}Z", ["Redo"] = IsMacOS ? "⌘⇧Z" : "Ctrl+Y",
        ["NewTab"] = $"{Primary}T", ["CloseTab"] = $"{Primary}W",
        ["NextTab"] = "Ctrl+Tab", ["PreviousTab"] = "Ctrl+Shift+Tab",
        ["NewWindow"] = $"{Primary}N", ["Properties"] = "Alt+Enter", ["ContextMenu"] = "Shift+F10",
        ["ToggleHiddenFiles"] = IsMacOS ? "⌘⇧." : "Ctrl+H",
        ["ToggleStatusMessages"] = IsMacOS ? "⌘⇧M" : "Ctrl+Shift+M",
        ["FocusQuickAccess"] = $"{Primary}0",
        ["ToggleQuickAccess"] = IsMacOS ? "⌘⇧E" : "Ctrl+Shift+E",
        ["CopyToOtherPane"] = IsMacOS ? "⌘⇧C" : "Ctrl+Shift+C",
        ["MoveToOtherPane"] = IsMacOS ? "⌘⇧X" : "Ctrl+Shift+X",
        ["FilterFolder"] = $"{Primary}F",
        ["Duplicate"] = $"{Primary}D",
        ["QuickJump"] = $"{Primary}P",
        ["TogglePreview"] = IsMacOS ? "⌘⇧P" : "Ctrl+Shift+P",
        ["QuickLook"] = IsMacOS ? "Space" : string.Empty,
        ["ClearMessages"] = "Esc",
        ["OpenSettings"] = $"{Primary},",
        ["MinimizeWindow"] = IsMacOS ? "⌘M" : string.Empty,
        ["ToggleFullScreen"] = IsMacOS ? "⌃⌘F" : "F11",
        ["CycleWindows"] = IsMacOS ? "⌘`" : string.Empty,
        ["FillWindow"] = IsMacOS ? "🌐⌃F" : string.Empty,
        ["CenterWindow"] = IsMacOS ? "🌐⌃C" : string.Empty,
        ["ReturnWindowSize"] = IsMacOS ? "🌐⌃R" : string.Empty,
        ["TileLeft"] = IsMacOS ? "🌐⌃←" : string.Empty,
        ["TileRight"] = IsMacOS ? "🌐⌃→" : string.Empty,
        ["TileTop"] = IsMacOS ? "🌐⌃↑" : string.Empty,
        ["TileBottom"] = IsMacOS ? "🌐⌃↓" : string.Empty,
        ["ArrangeLeftRight"] = IsMacOS ? "🌐⌃⇧←" : string.Empty,
        ["ArrangeRightLeft"] = IsMacOS ? "🌐⌃⇧→" : string.Empty,
        ["ArrangeTopBottom"] = IsMacOS ? "🌐⌃⇧↑" : string.Empty,
        ["ArrangeBottomTop"] = IsMacOS ? "🌐⌃⇧↓" : string.Empty
    };

    public static string GetHint(string action) => Hints.TryGetValue(action, out var hint) ? hint : string.Empty;
    public static string GetHint(ExplorerAction action) => GetHint(action.ToString());

    public static KeyGesture? GetGesture(ExplorerAction action)
    {
        var primary = PrimaryModifiers;
        return action switch
        {
            ExplorerAction.FocusAddress => new KeyGesture(Key.L, primary),
            ExplorerAction.FocusSearch => new KeyGesture(Key.S, primary),
            ExplorerAction.Back => new KeyGesture(Key.Left, KeyModifiers.Alt),
            ExplorerAction.Forward => new KeyGesture(Key.Right, KeyModifiers.Alt),
            ExplorerAction.Up => new KeyGesture(Key.Up, KeyModifiers.Alt),
            ExplorerAction.Refresh => IsMacOS ? new KeyGesture(Key.R, primary) : new KeyGesture(Key.F5),
            ExplorerAction.Copy => new KeyGesture(Key.C, primary),
            ExplorerAction.Cut => new KeyGesture(Key.X, primary),
            ExplorerAction.Paste => new KeyGesture(Key.V, primary),
            ExplorerAction.SelectAll => new KeyGesture(Key.A, primary),
            ExplorerAction.Rename => new KeyGesture(Key.F2),
            ExplorerAction.NewFolder => new KeyGesture(Key.N, primary | KeyModifiers.Shift),
            ExplorerAction.Open => new KeyGesture(Key.Enter),
            ExplorerAction.Delete => IsMacOS
                ? new KeyGesture(Key.Back, KeyModifiers.Meta)
                : new KeyGesture(Key.Delete),
            ExplorerAction.PermanentDelete => IsMacOS
                ? new KeyGesture(Key.Back, KeyModifiers.Meta | KeyModifiers.Shift)
                : new KeyGesture(Key.Delete, KeyModifiers.Shift),
            ExplorerAction.Undo => new KeyGesture(Key.Z, primary),
            ExplorerAction.Redo => IsMacOS
                ? new KeyGesture(Key.Z, KeyModifiers.Meta | KeyModifiers.Shift)
                : new KeyGesture(Key.Y, KeyModifiers.Control),
            ExplorerAction.NewTab => new KeyGesture(Key.T, primary),
            ExplorerAction.CloseTab => new KeyGesture(Key.W, primary),
            ExplorerAction.NextTab => new KeyGesture(Key.Tab, KeyModifiers.Control),
            ExplorerAction.PreviousTab => new KeyGesture(Key.Tab, KeyModifiers.Control | KeyModifiers.Shift),
            ExplorerAction.NewWindow => new KeyGesture(Key.N, primary),
            ExplorerAction.Properties => new KeyGesture(Key.Enter, KeyModifiers.Alt),
            ExplorerAction.ContextMenu => new KeyGesture(Key.F10, KeyModifiers.Shift),
            ExplorerAction.ToggleHiddenFiles => IsMacOS
                ? new KeyGesture(Key.OemPeriod, KeyModifiers.Meta | KeyModifiers.Shift)
                : new KeyGesture(Key.H, KeyModifiers.Control),
            ExplorerAction.ToggleStatusMessages => new KeyGesture(Key.M, PrimaryModifiers | KeyModifiers.Shift),
            ExplorerAction.FocusQuickAccess => new KeyGesture(Key.D0, primary),
            ExplorerAction.ToggleQuickAccess => new KeyGesture(Key.E, PrimaryModifiers | KeyModifiers.Shift),
            ExplorerAction.CopyToOtherPane => new KeyGesture(Key.C, primary | KeyModifiers.Shift),
            ExplorerAction.MoveToOtherPane => new KeyGesture(Key.X, primary | KeyModifiers.Shift),
            ExplorerAction.FilterFolder => new KeyGesture(Key.F, primary),
            ExplorerAction.Duplicate => new KeyGesture(Key.D, primary),
            ExplorerAction.QuickJump => new KeyGesture(Key.P, primary),
            ExplorerAction.TogglePreview => new KeyGesture(Key.P, primary | KeyModifiers.Shift),
            ExplorerAction.ClearMessages => new KeyGesture(Key.Escape),
            ExplorerAction.OpenSettings => new KeyGesture(Key.OemComma, primary),
            ExplorerAction.MinimizeWindow => IsMacOS ? new KeyGesture(Key.M, KeyModifiers.Meta) : null,
            ExplorerAction.ToggleFullScreen => IsMacOS
                ? new KeyGesture(Key.F, KeyModifiers.Control | KeyModifiers.Meta)
                : new KeyGesture(Key.F11),
            ExplorerAction.CycleWindows => IsMacOS ? new KeyGesture(Key.OemTilde, KeyModifiers.Meta) : null,
            _ => null
        };
    }

    public static bool TryResolve(KeyEventArgs e, out ExplorerAction action)
    {
        action = default;
        var modifiers = e.KeyModifiers;
        var primary = modifiers == KeyModifiers.Control || IsMacOS && modifiers == KeyModifiers.Meta;
        var primaryShift = modifiers == (KeyModifiers.Control | KeyModifiers.Shift)
            || IsMacOS && modifiers == (KeyModifiers.Meta | KeyModifiers.Shift);
        if (IsMacOS && modifiers == (KeyModifiers.Control | KeyModifiers.Meta) && e.Key == Key.F)
        {
            action = ExplorerAction.ToggleFullScreen;
            return true;
        }
        if (IsMacOS && modifiers == KeyModifiers.Meta && e.Key is Key.OemTilde or Key.Oem3)
        {
            action = ExplorerAction.CycleWindows;
            return true;
        }
        if (IsMacOS && modifiers == KeyModifiers.Control && e.Key == Key.F)
        {
            action = ExplorerAction.FillWindow;
            return true;
        }
        if (primary)
        {
            ExplorerAction? mapped = e.Key switch
            {
                Key.L => ExplorerAction.FocusAddress,
                Key.S or Key.E => ExplorerAction.FocusSearch,
                Key.D0 or Key.NumPad0 => ExplorerAction.FocusQuickAccess,
                Key.C => ExplorerAction.Copy, Key.X => ExplorerAction.Cut, Key.V => ExplorerAction.Paste,
                Key.A => ExplorerAction.SelectAll, Key.Z => ExplorerAction.Undo,
                Key.T => ExplorerAction.NewTab, Key.W => ExplorerAction.CloseTab,
                Key.N => ExplorerAction.NewWindow,
                Key.F => ExplorerAction.FilterFolder,
                Key.D => ExplorerAction.Duplicate,
                Key.P => ExplorerAction.QuickJump,
                Key.OemComma => ExplorerAction.OpenSettings,
                Key.M when IsMacOS && modifiers == KeyModifiers.Meta => ExplorerAction.MinimizeWindow,
                Key.O => ExplorerAction.Open,
                Key.Down when IsMacOS => ExplorerAction.Open,
                Key.Up when IsMacOS => ExplorerAction.Up,
                Key.OemOpenBrackets or Key.Oem4 when IsMacOS => ExplorerAction.Back,
                Key.OemCloseBrackets or Key.Oem6 when IsMacOS => ExplorerAction.Forward,
                Key.H when !IsMacOS => ExplorerAction.ToggleHiddenFiles,
                Key.R when IsMacOS => ExplorerAction.Refresh,
                Key.Back when IsMacOS => ExplorerAction.Delete,
                _ => null
            };
            if (mapped is { } value) { action = value; return true; }
        }

        if (primaryShift)
        {
            ExplorerAction? mapped = e.Key switch
            {
                Key.N => ExplorerAction.NewFolder,
                Key.Z when IsMacOS => ExplorerAction.Redo,
                Key.Z when !IsMacOS => ExplorerAction.Redo,
                Key.Back when IsMacOS => ExplorerAction.PermanentDelete,
                Key.OemPeriod or Key.Decimal when IsMacOS => ExplorerAction.ToggleHiddenFiles,
                Key.M => ExplorerAction.ToggleStatusMessages,
                Key.E => ExplorerAction.ToggleQuickAccess,
                Key.C => ExplorerAction.CopyToOtherPane,
                Key.P => ExplorerAction.TogglePreview,
                Key.X => ExplorerAction.MoveToOtherPane,
                _ => null
            };
            if (mapped is { } value) { action = value; return true; }
        }

        if (modifiers == KeyModifiers.Control && e.Key == Key.Tab)
        {
            action = ExplorerAction.NextTab;
            return true;
        }
        if (modifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.Tab)
        {
            action = ExplorerAction.PreviousTab;
            return true;
        }
        if (modifiers == KeyModifiers.Control && e.Key == Key.Y)
        {
            action = ExplorerAction.Redo;
            return true;
        }
        if (IsMacOS && modifiers == (KeyModifiers.Meta | KeyModifiers.Shift) && e.Key == Key.Back)
        {
            action = ExplorerAction.PermanentDelete;
            return true;
        }
        if (!IsMacOS && modifiers == KeyModifiers.Shift && e.Key == Key.Delete)
        {
            action = ExplorerAction.PermanentDelete;
            return true;
        }
        if (modifiers == KeyModifiers.Shift && e.Key == Key.F10)
        {
            action = ExplorerAction.ContextMenu;
            return true;
        }
        if (modifiers == KeyModifiers.Alt)
        {
            ExplorerAction? mapped = e.Key switch
            {
                Key.D => ExplorerAction.FocusAddress, Key.Left => ExplorerAction.Back,
                Key.Right => ExplorerAction.Forward, Key.Up => ExplorerAction.Up,
                Key.Enter => ExplorerAction.Properties,
                _ => null
            };
            if (mapped is { } value) { action = value; return true; }
        }
        if (modifiers != KeyModifiers.None) return false;
        ExplorerAction? plain = e.Key switch
        {
            Key.F5 => ExplorerAction.Refresh, Key.F2 => ExplorerAction.Rename,
            Key.F11 when !IsMacOS => ExplorerAction.ToggleFullScreen,
            Key.Enter => ExplorerAction.Open, Key.Delete when !IsMacOS => ExplorerAction.Delete,
            Key.Back => ExplorerAction.Up, Key.Escape => ExplorerAction.ClearMessages, _ => null
        };
        if (plain is not { } result) return false;
        action = result;
        return true;
    }

    public static bool IsGlobal(ExplorerAction action) => action is ExplorerAction.FocusAddress or ExplorerAction.FocusSearch
        or ExplorerAction.Refresh or ExplorerAction.NewTab or ExplorerAction.CloseTab or ExplorerAction.NextTab
        or ExplorerAction.PreviousTab or ExplorerAction.NewWindow or ExplorerAction.ToggleHiddenFiles
        or ExplorerAction.ToggleStatusMessages or ExplorerAction.FocusQuickAccess or ExplorerAction.ToggleQuickAccess
        or ExplorerAction.FilterFolder or ExplorerAction.QuickJump or ExplorerAction.TogglePreview
        or ExplorerAction.MinimizeWindow or ExplorerAction.ToggleFullScreen or ExplorerAction.CycleWindows
        or ExplorerAction.FillWindow or ExplorerAction.CenterWindow or ExplorerAction.ReturnWindowSize
        or ExplorerAction.TileLeft or ExplorerAction.TileRight or ExplorerAction.TileTop or ExplorerAction.TileBottom
        or ExplorerAction.ArrangeLeftRight or ExplorerAction.ArrangeRightLeft
        or ExplorerAction.ArrangeTopBottom or ExplorerAction.ArrangeBottomTop;

    public static async Task ExecuteAsync(ICommand command, object? parameter = null)
    {
        if (!command.CanExecute(parameter)) return;
        if (command is IAsyncRelayCommand asyncCommand) await asyncCommand.ExecuteAsync(parameter);
        else command.Execute(parameter);
    }
}
