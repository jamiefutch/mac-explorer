# Mac Explorer

A .NET 8 / Avalonia 11 desktop file-browser, with a Windows Explorer-inspired workflow and macOS keyboard conventions. It is not a complete Finder or Windows Explorer replacement.

## Implemented surfaces

The current source includes:

- **Navigation & Chrome**: A navigation/address/search row, Quick access sidebar, compact command bar, breadcrumbs with clickable segments, and status area.
- **Address Bar**: Clicking a pane's address field selects its full path for quick replacement in every tab.
- **iCloud Drive Integration**: On macOS, an iCloud Drive Quick access item when the local `CloudDocs` folder exists; it browses through the active pane like any other folder and relies on macOS for sync/download behavior.
- **View Presentations**: Details, List, and Icons presentations with folder-first sorting. Details uses a `DataGrid` with named columns and resizable/sortable headers. Icons view renders image thumbnail previews for supported graphic formats and file-icon fallbacks for other files.
- **Dual-Pane Browsing**: An optional second folder pane with independent path, history, selection, and active-pane command routing, separable by a splitter.
- **Multi-Tab Workspace**: Multiple tabs, each retaining independent left/right browser pane states, plus new, close, and switch-tab commands.
- **Folder Navigation & History**: Folder navigation with history committed after successful loading, refresh selection retention by path, and busy-state command availability. Directory enumeration accepts cancellation tokens.
- **Keyboard Navigation & Type-to-Select**:
  - **Type-ahead / Jump-to-letter**: Pressing alphanumeric keys (`A-Z`, `0-9`) immediately selects and scrolls to the next matching item starting with that character, cycling with wrap-around.
  - **Full Keyboard Navigation**: Arrow keys (`Up`/`Down` across all presentations, `Left`/`Right` in Icons view), `Home`/`End` to jump to the first/last item, and `Space` to toggle item selection.
  - **Windows Explorer-Style Multi-Selection**: `Shift + Arrow Up/Down` (and `Shift + Left/Right` in Icons view) smoothly expands and contracts range selection anchored to the initial item. `Ctrl/Cmd + Click` and `Cmd/Ctrl + A` provide standard multi-selection.
- **Hidden Files & Status Message Toggles**:
  - **Show/Hide Hidden (Dot) Files**: Toggle hidden files and folders (`.`-prefixed and hidden-attribute entries) via toolbar button or keyboard shortcut (`⌘⇧.` on macOS / `Ctrl+H` on Windows).
  - **Show/Hide Status Messages**: Toggle the bottom status bar and completed operation notification cards via toolbar button or keyboard shortcut (`⌘⇧M` on macOS / `Ctrl+Shift+M` on Windows).
- **Search**: Folder-scoped recursive name search with cancellation and stale-result rejection. Unreadable descendant folders produce warnings; root failures are reported.
- **Clipboard Operations**: Copy, cut, and paste with Avalonia system file-clipboard integration where supported. Collision names are suffixed (keep both), copy entries remain available, visual cut feedback is rendered (dimming), and only successfully moved cut entries are consumed and removed from the OS clipboard. Paste reports per-item progress, status, and actual destination paths.
- **Operation Activity Panel**: Live progress for paste, Trash moves, and permanent deletion, including partial-result details and cancellation at safe item boundaries.
- **Undo / Redo**: Operation history and undo/redo for supported file operations. Moving to Trash records undo only when the operating system returns a recoverable Trash path.
- **File & Directory Opening**: File opening through the operating system's default application; directory opening navigates inside the active browser pane. Double-click or `Enter` / `⌘Down` / `⌘O` opens items.
- **File Management Dialogs**: Rename (`F2`), new folder (`⌘⇧N`), and comprehensive file-properties dialogs (`Alt+Enter`). Delete moves items to the Recycle Bin/Trash; permanent deletion is a separate action with explicit confirmation and a Cancel default.
- **State States & Persistence**: Clear loading, empty-folder, and no-search-results states. View mode, dual-pane visibility, show dot files, and show status messages are persisted across sessions in local settings.
- **Native Menu & Shortcuts**: A native File/Edit/View menu declaration and guarded shortcut dispatch.
- **Configurable Locations**: Quick access and initial pane roots can be overridden in the MacExplorer `config.json` under the platform's Application Data directory. Supported properties are:
  - `HomePath`, `DesktopPath`, `DocumentsPath`, `DownloadsPath`, `PicturesPath`, `MusicPath`, `VideosPath`, `ICloudDrivePath`, `InitialLeftPath`, and `InitialRightPath` (platform known folders are defaults for missing or non-absolute values)
  - `ViewModeIndex` (0 for Details, 1 for List, 2 for Icons)
  - `IsDualPaneVisible` (`true` or `false`)
  - `ShowDotFiles` (`true` or `false`)
  - `ShowStatusMessages` (`true` or `false`)

These describe the implementation. The Release regression suite contains 164 tests, including headless UI coverage. Layout was additionally verified against self-rendered window captures in both single- and dual-pane states (`dotnet run --project src/MacExplorer/MacExplorer.csproj -- --screenshot=<file> [--dual-pane] [--exit-after-capture]`). Native macOS chrome behaviors (menu bar application name, real-key input, native window title bar) and accessibility still require interactive verification because automated Screen Recording/Accessibility capture is permission-gated on this machine.

## Safety and limitations

- Trash undo depends on the platform returning the actual Trash destination; where it does not, the move succeeds but is not undoable. Permanent deletion still requires confirmation and is irreversible.
- System file-clipboard interoperability and native Trash behavior require interactive macOS verification. External file lists are treated as copies because Avalonia does not expose a portable cut marker. Windows Recycle Bin moves do not currently expose a restore path to app-level Undo. Partial directory copies may leave partial destinations and are reported as failures.
- Recursive copy refuses symbolic links; self/descendant destinations and filesystem-root mutations are guarded.
- Search is scoped to the active folder, not Spotlight/global indexed search.
- Drag-and-drop, live filesystem watching, integrated previews, saved searches, non-iCloud cloud-provider integration, Developer ID signing/notarization, and performance/accessibility guarantees are not completed features.

## Build and test

Install the .NET 8 SDK or later. From the repository root:

```bash
./scripts/build.sh
```

The [build helper](scripts/build.sh) builds the application and then runs `dotnet test` **with test-project compilation enabled**. It does not reuse potentially stale test binaries. Release is the default; use `CONFIGURATION=Debug ./scripts/build.sh` for Debug.

To run the application in development:

```bash
./scripts/run.sh
```

To run the regression project directly:

```bash
dotnet test src/MacExplorer.Tests/MacExplorer.Tests.csproj --configuration Release
```

During parallel implementation, do not run builds/restores/tests concurrently with another lane; the lead coordinates compilation.

## Packaging and installation (macOS)

The repository provides build and packaging scripts for macOS application bundles, native installer packages (`.pkg`), and disk images (`.dmg`):

### 1. Package the Application

```bash
# Package for Apple Silicon (osx-arm64, default)
./scripts/package.sh osx-arm64

# Or package for Intel Macs (osx-x64)
./scripts/package.sh osx-x64
```

The [package script](scripts/package.sh):
- Publishes a self-contained Release build (`dotnet publish`)
- Strips debug symbols (`.pdb`) to slim the bundle
- Assembles a standard macOS application bundle (`MacExplorer.app`) with `Info.plist` and high-resolution icons (`MacExplorer.icns`)
- Performs ad-hoc code signing (not Developer ID signing or notarization for distribution)
- Creates a native macOS installer package (`artifacts/MacExplorer-<version>-<arch>.pkg`) with pre/post-install lifecycle scripts to stop the installed application's processes and update in-place
- Assembles a drag-and-drop DMG installer (`artifacts/MacExplorer-<version>-<arch>.dmg`) with an `/Applications` symlink

Packaging requires macOS, the .NET SDK, `codesign`, and `ditto`. PKG generation also requires `pkgbuild`; DMG generation requires `create-dmg` (for example, `brew install create-dmg`) and `hdiutil`. Use `--pkg-only` or `--dmg-only` to generate just one format. Missing tools and failed requested outputs exit nonzero; previous artifacts are preserved when generation fails. Run packaging/install operations serially for the same architecture or installation target.

`build.sh` builds and runs tests; only `package.sh` publishes a self-contained application. All helpers resolve paths relative to their script locations, so they can be invoked from another working directory.

### 2. Install or Update

```bash
# Direct install / rollback-protected update to /Applications
./scripts/install.sh osx-arm64

# Install to ~/Applications for non-admin users
./scripts/install.sh osx-arm64 --user

# Repackage current sources before installing
./scripts/install.sh osx-arm64 --user --rebuild

# Or install via the macOS installer package subsystem (.pkg)
./scripts/install.sh osx-arm64 --pkg
```

The [install script](scripts/install.sh):
- Reuses existing packaged artifacts by default; use `--rebuild` to include current source changes
- Automatically invokes sibling PKG-only packaging when the bundle or required PKG is missing
- Validates the source bundle and stages direct installations before stopping only processes belonging to the target app
- Uses a backup and rollback-protected replacement for direct updates, not a fully atomic directory exchange
- Clears quarantine extended attributes and refreshes LaunchServices registration, reporting any registration warnings explicitly

The default architecture is `osx-arm64`; pass `osx-x64` explicitly for Intel. `--pkg` always installs into `/Applications` and cannot be combined with `--user`; it elevates only the native Installer operation with `sudo`, not publishing. Direct installation requires write permission in the destination; use `--user` for a non-admin installation.

Run isolated script regressions with `bash scripts/tests/workflow.sh` on macOS. They use temporary fixture repositories and mocked platform commands, without touching real installations or application processes. `./scripts/clean.sh` removes the application project's build outputs.

**Packaging verification:** All 28 script regression cases pass. Native arm64 PKG/DMG and Intel PKG generation, executable architectures, and bundle signatures were verified, along with fresh installation and replacement under an isolated HOME. Privileged installation, live-app shutdown, and Intel application launch remain untested. `pkgbuild` emits `write: Permission denied` diagnostics despite successfully generating inspectable packages; these diagnostics are not suppressed.

## Regression coverage

The [test project](src/MacExplorer.Tests/MacExplorer.Tests.csproj) includes filesystem/model/history/search tests and browser, coordinator, shortcut, clipboard, and headless UI regressions. The headless dependency is `Avalonia.Headless.XUnit` 11.3.11, matching the application's Avalonia version.

The standalone [test application](src/MacExplorer.Tests/TestApplication.cs) loads Fluent and DataGrid resources without instantiating production App or starting home-folder navigation. UI/coordinator tests use injected filesystem, clipboard, search, shell, and dialog services; filesystem integration tests own unique temporary directories. Process-wide test parallelization is disabled because Avalonia Application state is global.

Assertions cover availability for zero/single/multiple selection and busy states, transactional failed Back navigation, selection refresh, delayed search cancellation/navigation, actual collision destinations, partial cut retention, persistent copy, self/descendant safety, selection across presentations, rendered Details headers, pane widths at 960/1280/1600, focused-pane versus text-editing shortcuts, shell dispatch, dialog default/cancel/validation behavior, keyboard navigation and type-to-select, range selection with Shift+Arrow keys, and hidden-files/status-messages toggling.

**Verification status:** `dotnet test src/MacExplorer.Tests/MacExplorer.Tests.csproj --configuration Release` passes with 164 tests. No coverage percentage is claimed.

## Architecture

- **Models**: Represent filesystem entries (`FileSystemObject`, `FileItem`, `DirectoryItem`) and notify property changes.
- **ViewModels**: Own navigation, selection, availability, tab management, operation coordination, and dialog orchestration (`MainWindowViewModel`, `FileBrowserViewModel`, `ExplorerTabViewModel`, `SidebarViewModel`, `FileOperationActivityViewModel`).
- **Views**: Own presentation, focus, selection synchronization, and window-scoped dialogs (`MainWindow`, `FolderPaneView`, `SidebarView`).
- **Services**: Abstract filesystem operations (`IFileSystemService`), search (`ISearchService`), clipboard (`IClipboardService`, `IFileClipboardProvider`), shell opening (`IShellOpenService`), dual-pane state (`IDualPaneService`), undo/redo (`IUndoRedoService`), and settings (`SettingsService`, `ExplorerLocations`).
- **Input**: Centralized platform-aware keyboard shortcut resolution and hint generation (`ExplorerShortcuts`, `ExplorerUiHints`).

The production application is in [the application project](src/MacExplorer/MacExplorer.csproj); regression code is in [the test project](src/MacExplorer.Tests/MacExplorer.Tests.csproj); build and distribution scripts are in [scripts/](scripts/).

## Keyboard shortcuts

File operations target the focused folder pane rather than text editors. Address/search focus and navigation/refresh are window-global actions. On macOS the primary modifier is `⌘` (Cmd); Control aliases are also recognized.

| Action | Shortcut (macOS) | Shortcut (Windows) |
| --- | --- | --- |
| Address entry | `⌘L` or `Alt+D` | `Ctrl+L` or `Alt+D` |
| Search focus | `⌘E` or `⌘F` | `Ctrl+E` or `Ctrl+F` |
| Back | `⌘[` or `Alt+Left` | `Alt+Left` |
| Forward | `⌘]` or `Alt+Right` | `Alt+Right` |
| Up one folder | `⌘Up` or `Alt+Up` | `Alt+Up` or `Backspace` |
| Refresh | `⌘R` or `F5` | `F5` |
| Copy / Cut / Paste | `⌘C` / `⌘X` / `⌘V` | `Ctrl+C` / `Ctrl+X` / `Ctrl+V` |
| Select all | `⌘A` | `Ctrl+A` |
| Jump to item (type-ahead) | `A-Z`, `0-9` | `A-Z`, `0-9` |
| Navigate items | `Up` / `Down` (or `Left` / `Right` in Icons) | `Up` / `Down` (or `Left` / `Right` in Icons) |
| Range selection | `Shift + Up/Down` (`Shift + Left/Right`) | `Shift + Up/Down` (`Shift + Left/Right`) |
| Toggle item selection | `Space` | `Space` |
| First / last item | `Home` / `End` | `Home` / `End` |
| New folder | `⌘⇧N` | `Ctrl+Shift+N` |
| Rename | `F2` | `F2` |
| Open | `Enter`, `⌘Down`, or `⌘O` | `Enter` |
| Move to Recycle Bin / Trash | `⌘Backspace` | `Delete` |
| Permanently delete (confirmation) | `⌘⇧Backspace` | `Shift+Delete` |
| Undo / Redo | `⌘Z` / `⌘⇧Z` | `Ctrl+Z` / `Ctrl+Y` |
| New / close tab | `⌘T` / `⌘W` | `Ctrl+T` / `Ctrl+W` |
| Next / previous tab | `Ctrl+Tab` / `Ctrl+Shift+Tab` | `Ctrl+Tab` / `Ctrl+Shift+Tab` |
| New window | `⌘N` | `Ctrl+N` |
| Toggle hidden files | `⌘⇧.` | `Ctrl+H` |
| Toggle status messages | `⌘⇧M` | `Ctrl+Shift+M` |
| Properties | `Alt+Enter` | `Alt+Enter` |
| Context menu | `Shift+F10` | `Shift+F10` |
| Cancel address/search editing | `Escape` in editor | `Escape` in editor |
| Clear status and operation messages | `Escape` (when not editing) | `Escape` (when not editing) |

On macOS, Control aliases are also recognized for the primary-modifier shortcuts. Keyboard actions use the focused folder pane and do not intercept text-editing shortcuts. Shortcut declarations and headless assertions are not a substitute for target-platform interaction testing.

## License

This project is licensed under the MIT License - see the [LICENSE](LICENSE) file for details.


## Color themes

Choose **View → Color Theme** to select System, a VS Code-inspired theme (Dark Modern, Light Modern, Dark+, or Light+), or one of 41 Rex-inspired themes. System follows the operating system appearance. Your selection is saved between sessions and shared by open windows.

The Rex-inspired themes are: Abyssal Trench, Alpine Milk, Basalt Shore, Buttercream Diner, Cathode Amber, Charcoal Atelier, Cinder Peak, Coastal Linen, Cobalt Foundry, Ember Hollow, Glacier Mint, Heliotrope Haze, Ink Meridian, Ivory Gallery, Juniper Smoke, Lavender Postcard, Merino Dark, Merino Light, Midnight Tundra, Misty Forest, Moss Cathedral, Neon Arcade, Newsprint Fog, Nocturne Rose, Orchard Breeze, Oxblood Library, Peach Veranda, Petrol Lagoon, Phosphor Archive, Polar Aurora, Porcelain Morning, Roasted Umber, Saffron Nightfall, Silver Point Dark, Silver Point Light, Sonoran Dusk, Static Noir, Sunlit Parchment, Terracotta Noon, Velvet Dusk, Whitby Bay. They use the bundled sRGB UI palettes from Rex Beta 0.1.0 (build 2061) with its **Use Theme** appearance as the reference. The colors cover window surfaces, tabs, pane borders, controls, menus, dialogs, and interaction states. Mac Explorer adjusts bundled foreground and focus colors where needed for contrast on its own surfaces.

Choose **Edit Themes…** to open the per-user `MacExplorer/themes.json` file in the application data directory (on macOS, `~/Library/Application Support/MacExplorer/themes.json`). On first launch, Mac Explorer creates the file with the four VS Code-inspired themes and loads the 41 Rex themes from the application bundle. To customize a Rex theme, add its definition using its `rex-` ID (for example, `rex-abyssal-trench`). Existing Rex entries keep their edited colors. Colors matching the original terminal-derived defaults pick up the new palette in memory. Removing the entry restores the bundled version. The file contains a JSON array such as this one.

```json
[
  {
    "Id": "my-dark",
    "Name": "My Dark",
    "Base": "Dark",
    "Colors": {
      "Chrome": "#1F1F1F", "Surface": "#181818", "Sidebar": "#181818",
      "Border": "#383838", "Text": "#CCCCCC", "Muted": "#A0A0A0",
      "Accent": "#007ACC", "Folder": "#DCB67A"
    }
  }
]
```

Use unique IDs, a `Light` or `Dark` base, and valid colors for all eight keys. Rex entries also accept optional color overrides for `Raised`, `StrongBorder`, `Control`, `Hover`, `Pressed`, `OverlayControl`, `ScrollThumb`, `AccentSolid`, `OnAccent`, `Selected`, `OnSelected`, `InactiveSelection`, `Focus`, `TextSelection`, `OnTextSelection`, `Danger`, `DangerFill`, and `OnDanger`. Use `#AARRGGBB` for translucent colors. Choose **Reload Themes** after saving. Invalid files leave the last valid themes active; correct the file and reload. If a selected theme is removed, System is selected.
