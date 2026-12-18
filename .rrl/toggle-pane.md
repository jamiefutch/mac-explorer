# RRL ledger — Quick access shortcut (`⌘⇧E`)

Target: `⌘⇧E` / `Ctrl+Shift+E` quick-access focus shortcut in `ExplorerShortcuts.cs`, `MainWindow.xaml`, `MainWindow.xaml.cs`, tests, and README.
Mandate: `⌘⇧E` must move focus to the left Quick access pane (Home, Desktop, Documents, etc.), toggle back to the active folder pane on repeat, work from any focus state including the search/address fields, and never focus the search box.
Reviewer: self (clean re-read from disk).

| ID | severity | disposition | location | finding | evidence |
|----|----------|-------------|----------|---------|----------|
| F1 | major | fixed | `ExplorerShortcuts.IsGlobal` | Shortcut was non-global, so it was blocked while the address/search field had focus. | Added to `IsGlobal` and native View menu; headless test covers search focus. |
| F2 | major | fixed | `MainWindow.ToggleQuickAccessFocus` | Implementation toggled left/right folder panes instead of the Quick access sidebar containing Home/Desktop/Documents. | Renamed action to `ToggleQuickAccess`; focuses `SidebarList` and returns to the active folder pane on repeat; test asserts sidebar focus and not search. |
| F3 | major | fixed | `MainWindow.axaml` `SidebarList` | Sidebar `ListBox` was not focusable, so `Focus()` failed in the real UI and headless test. | Added `Focusable="True"`; test passes. |
| F4 | minor | fixed | `MainWindowTests` | No regression assertion that plain `⌘E` still focuses search after adding `⌘⇧E` (minor: code path already resolves distinctly, gap is test-only). | Added assertion; full suite 182/182 passes. |
