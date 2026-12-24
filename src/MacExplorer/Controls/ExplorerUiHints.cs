using MacExplorer.Input;

namespace MacExplorer.Controls;

/// <summary>Toolbar labels use the same catalog as native menus and key handling.</summary>
public static class ExplorerUiHints
{
    private static string Hint(string title, ExplorerAction action) => $"{title} ({ExplorerShortcuts.GetHint(action)})";
    public static string Back => Hint("Back", ExplorerAction.Back);
    public static string Forward => Hint("Forward", ExplorerAction.Forward);
    public static string Up => Hint("Up one folder", ExplorerAction.Up);
    public static string Refresh => Hint("Refresh", ExplorerAction.Refresh);
    public static string Address => Hint("Edit location", ExplorerAction.FocusAddress);
    public static string Search => Hint("Search this folder", ExplorerAction.FocusSearch)
        + "\n*.pdf   type:image   size:>10mb   modified:week   content:\"some text\"";
    public static string QuickAccess => Hint("Quick access", ExplorerAction.FocusQuickAccess);
    public static string NewFolder => Hint("New folder", ExplorerAction.NewFolder);
    public static string Copy => Hint("Copy", ExplorerAction.Copy);
    public static string Cut => Hint("Cut", ExplorerAction.Cut);
    public static string Paste => Hint("Paste", ExplorerAction.Paste);
    public static string Rename => Hint("Rename", ExplorerAction.Rename);
    public static string Delete => Hint("Move selected items to Trash", ExplorerAction.Delete);
    public static string NewTab => Hint("New tab", ExplorerAction.NewTab);
    public static string CloseTab => Hint("Close tab", ExplorerAction.CloseTab);
    public static string Undo => Hint("Undo", ExplorerAction.Undo);
    public static string Redo => Hint("Redo", ExplorerAction.Redo);
    public static string ToggleHiddenFiles => Hint("Toggle hidden files", ExplorerAction.ToggleHiddenFiles);
    public static string ToggleStatusMessages => Hint("Toggle status messages", ExplorerAction.ToggleStatusMessages);
}
