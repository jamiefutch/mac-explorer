# Mac Explorer

<p align="center">
  <img src="docs/icon.png" alt="Mac Explorer icon" width="256" />
</p>

A .NET 10 / Avalonia 12 desktop file-browser, with a Windows Explorer-inspired workflow and macOS keyboard conventions. It is not a complete Finder or Windows Explorer replacement.

## AI usage notice

AI tools were used to assist with some parts of the creation of Mac Explorer. The application was developed and reviewed by its human contributors, who remain responsible for its design, implementation, and release.

## Keyboard shortcuts

File operations target the focused folder pane rather than text editors. Address/search focus and navigation/refresh are window-global actions. On macOS the primary modifier is `⌘` (Cmd); Control aliases are also recognized.

| Action | Shortcut (macOS) | Shortcut (Windows) |
| --- | --- | --- |
| Address entry | `⌘L` or `Alt+D` | `Ctrl+L` or `Alt+D` |
| Search focus | `⌘S` or `⌘E` | `Ctrl+S` or `Ctrl+E` |
| Back | `⌘[` or `Alt+Left` | `Alt+Left` |
| Forward | `⌘]` or `Alt+Right` | `Alt+Right` |
| Up one folder | `⌘Up` or `Alt+Up` | `Alt+Up` or `Backspace` |
| Refresh | `⌘R` or `F5` | `F5` |
| Copy / Cut / Paste | `⌘C` / `⌘X` / `⌘V` | `Ctrl+C` / `Ctrl+X` / `Ctrl+V` |
| Select all | `⌘A` | `Ctrl+A` |
| Jump to item (type-ahead) | Type the start of its name | Type the start of its name |
| Navigate items | `Up` / `Down` (or `Left` / `Right` in Icons) | `Up` / `Down` (or `Left` / `Right` in Icons) |
| Range selection | `Shift + Up/Down` (`Shift + Left/Right`) | `Shift + Up/Down` (`Shift + Left/Right`) |
| Quick Look (macOS) or toggle item selection | `Space` opens and closes Quick Look; `⌘`-click toggles an item | `Space` toggles the item |
| First / last item | `Home` / `End` | `Home` / `End` |
| Filter the current folder | `⌘F` | `Ctrl+F` |
| Go to a recent or Quick Access folder | `⌘P` | `Ctrl+P` |
| Show or hide the preview pane | `⌘⇧P` | `Ctrl+Shift+P` |
| Copy / move to the other pane | `⌘⇧C` / `⌘⇧X` | `Ctrl+Shift+C` / `Ctrl+Shift+X` |
| Duplicate | `⌘D` | `Ctrl+D` |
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
| Focus Quick access | `⌘0` | `Ctrl+0` |
| Toggle Quick access focus | `⌘⇧E` | `Ctrl+Shift+E` |
| Properties | `Alt+Enter` | `Alt+Enter` |
| Context menu | `Shift+F10` | `Shift+F10` |
| Cancel address/search editing | `Escape` in editor | `Escape` in editor |
| Clear status and operation messages | `Escape` (when not editing) | `Escape` (when not editing) |

Focus Quick access lands on the highlighted item (normally the current folder), or else the first item; use `Up`/`Down` to choose and `Enter` to open it in the active pane.

On macOS, Control aliases are also recognized for the primary-modifier shortcuts. Keyboard actions use the focused folder pane and do not intercept text-editing shortcuts. Shortcut declarations and headless assertions are not a substitute for target-platform interaction testing.



## Download

Packages are attached to [the latest release](https://github.com/jamiefutch/mac-explorer/releases/latest). If it has no package for your processor (Apple Silicon is `arm64`, Intel is `x64`), [build one yourself](#packaging-and-installation-macos).

The packages are not notarized yet, so macOS can refuse to open them the first time. If it does, open **System Settings → Privacy & Security** and choose **Open Anyway**.

## Features

This list describes the source code on this branch. The [release notes](https://github.com/jamiefutch/mac-explorer/releases) say what each published version contains.

- **Navigation & Chrome**: A navigation/address/search row, Quick access sidebar, compact command bar, breadcrumbs with clickable segments, and a status bar with the number of items, the size of the selection and the free disk space.
- **Address Bar**: Clicking a pane's address field selects its full path for quick replacement in every tab.
- **iCloud Drive Integration**: On macOS, an iCloud Drive Quick access item when the local `CloudDocs` folder exists; it browses through the active pane like any other folder and relies on macOS for sync/download behavior.
- **External Drives**: The Quick access sidebar shows external drives, disk images, and network shares that are mounted at launch, each with its name and free space, and updates within about two seconds when one is attached or ejected. Right-click a drive (or select it and press `Shift+F10`) and choose **Eject** to eject it; if it cannot be ejected, for example because an app is using it, a message explains why. Panes showing a removed drive open the nearest available parent folder.
- **View Presentations**: Details, List, and Icons presentations with folder-first sorting for every column and direction; items with equal values are ordered by name. Numbers in names sort by value, so `Chapter 2` comes before `Chapter 10`. Details uses a `DataGrid` with named columns and resizable/sortable headers. Icons view renders image thumbnail previews for supported graphic formats and file-icon fallbacks for other files.
- **Dual-Pane Browsing**: An optional second folder pane with independent path, history, selection, and active-pane command routing, separable by a splitter.
- **Multi-Tab Workspace**: Multiple tabs, each retaining independent left/right browser pane states, plus new, close, and switch-tab commands.
- **Folder Navigation & History**: Folder navigation with history committed after successful loading, refresh selection retention by path, and busy-state command availability. Directory enumeration accepts cancellation tokens.
- **Keyboard Navigation & Type-to-Select**:
  - **Type-ahead / Jump-to-letter**: Typing the start of a name selects and scrolls to it. Letters typed within a second of each other form a prefix, and any character works, including accented and non-Latin letters. Repeating one letter steps through the names that start with it.
  - **Full Keyboard Navigation**: Arrow keys (`Up`/`Down` across all presentations, `Left`/`Right` in Icons view), `Home`/`End` to jump to the first/last item, and `Space` for Quick Look (on other systems, to toggle the item)em selection.
  - **Windows Explorer-Style Multi-Selection**: `Shift + Arrow Up/Down` (and `Shift + Left/Right` in Icons view) smoothly expands and contracts range selection anchored to the initial item. `Ctrl/Cmd + Click` and `Cmd/Ctrl + A` provide standard multi-selection.
- **Hidden Files & Status Message Toggles**:
  - **Show/Hide Hidden (Dot) Files**: Toggle hidden files and folders (`.`-prefixed and hidden-attribute entries) via toolbar button or keyboard shortcut (`⌘⇧.` on macOS / `Ctrl+H` on Windows).
  - **Show/Hide Status Messages**: Toggle the bottom status bar and completed operation notification cards via toolbar button or keyboard shortcut (`⌘⇧M` on macOS / `Ctrl+Shift+M` on Windows). The size of the selection and the free disk space stay visible.
- **Search**: Folder-scoped recursive search with cancellation and stale-result rejection. Unreadable descendant folders produce warnings; root failures are reported. Combine words with wildcards and filters:
  - `*.pdf` or `report-?.txt` match the whole name; plain words match part of it.
  - `type:image` (also `video`, `audio`, `document`, `archive`, `folder`, `file`, or an extension such as `type:md`)
  - `size:>10mb` or `size:<500kb`
  - `modified:today`, `week`, `month` or `year`, or a date: `modified:2026-01-31`, `modified:>2026-01-31`, `modified:<2026-01-31`
  - `content:"some text"` looks inside text files up to 64 MB.
  - Matches appear while the search is still running. Escape or the ✕ button stops it and keeps what was found; a second time clears the search.
  - Details shows a **Location** column with the results: the folder of each item, relative to the searched folder. List and Icons show the full path in the tooltip. **Show in Enclosing Folder** in the context menu opens the folder and selects the item.
  - **Save** keeps a search in Quick Access. Right-click it there to remove it.
- **Folder Filter**: `⌘F` narrows the current folder as you type, without searching subfolders. On macOS, `tag:red` filters by Finder tag.
- **Quick Look**: On macOS, `Space` opens the system preview for the selected items. With one item selected, the arrow keys move through the folder and the preview follows; with several, they step through the selection. `Space` or `Escape` closes it.
- **Preview Pane**: Shows text files (the first 256 KB), common image formats, and basic details of the selected item. On macOS it also shows a still image of PDF, HEIC, TIFF, video, audio and other types that the system can draw. Files that are only in the cloud are not downloaded for a preview.
- **Git Status**: Inside a repository, the pane shows the branch and marks items as modified (M), added (A), untracked (U), ignored (I) or conflicted (C). Requires Git; turn it off under **View → Git Status**.
- **Folder Sizes & Disk Usage**: **View → Folder Sizes** measures folders in the background for the Size column. **Disk Usage…** ranks the items inside a folder. Symbolic links are not followed.
- **Finder Tags (macOS)**: Tags appear beside item names and can be changed from the context menu.
- **Clipboard Operations**: Copy, cut, and paste with Avalonia system file-clipboard integration where supported. When an item already exists you can replace it, skip it or keep both; a replaced item goes to the Trash. Copy entries remain available, visual cut feedback is rendered (dimming), and only successfully moved cut entries are consumed and removed from the OS clipboard. Paste reports per-item progress, status, and actual destination paths.
- **Background Operations**: Copying, moving and deleting run in the background, so you can keep browsing, searching and starting other operations. One copy or move runs per drive; others wait for their turn, as does anything that touches the same items. A rename, a new item or an undo is refused with a message when another operation still uses the item. Closing a tab, or a window while another one is open, does not stop an operation. Closing the last window or quitting asks first.
- **Operation Activity Panel**: The operations of all windows, each with its own progress and Cancel button, including partial-result details. Copies and moves to another drive show bytes, files and a percentage, also within one large file, and can be cancelled at any point. Files that were already copied stay, an incomplete file is removed, and Undo removes exactly what was copied. A cancelled move leaves the source complete and removes the copy.
- **Undo / Redo**: Operation history and undo/redo for supported file operations. An operation on several items is undone in one step, the one that finished last comes first, and undoing a copy or a new item moves it to the Trash instead of deleting it. Moving to Trash records undo only when the operating system returns a recoverable Trash path.
- **File & Directory Opening**: File opening through the operating system's default application; directory opening navigates inside the active browser pane. Applications and other macOS packages open like files; **Show Package Contents** in the context menu browses inside. Double-click or `Enter` / `⌘Down` / `⌘O` opens items.
- **Remembered Layout**: The window opens with the size, position, sidebar width, pane split and columns it had last. View mode, sort order and visible columns are remembered for each folder (the last 500). **View → Use as Default** applies the current view to all folders without their own, and **Reset This Folder** forgets the view of the current one.
- **Open from Elsewhere**: Drop folders on the Dock icon, use **Open With** in Finder, or run `open -a MacExplorer <folder>`. Each folder opens in its own tab; a file is selected in its folder. Finder stays the default for folders. When running from source, pass paths as arguments: `dotnet run --project src/MacExplorer -- <path>`.
- **Trash**: The last built-in sidebar item lists your Trash together with that of connected drives and iCloud Drive, with the original location where it is known. **Put Back** works for items that Mac Explorer moved to the Trash, also after a restart; use Finder for the others. **Delete Immediately…** and **Empty Trash…** always ask first. macOS protects the Trash, so turn on Mac Explorer under System Settings → Privacy & Security → Full Disk Access to see it here.
- **Protected Folders**: A folder that cannot be opened says why in the pane. For folders that macOS protects, such as `~/Library/Mail`, a button opens the Full Disk Access settings.
- **File Management Dialogs**: Rename in the list with `F2` or a slow second click on the name (Enter saves, Escape cancels, Tab continues with the next item; several selected items open a batch rename with a live preview), new folder (`⌘⇧N`), and Properties (`Alt+Enter`). Properties shows the exact size, permissions, owner, group and link target. Folder sizes are counted in the background, and several selected items show their number and total size. Delete moves items to the Recycle Bin/Trash; permanent deletion is a separate action with explicit confirmation and a Cancel default.
- **States & Persistence**: Clear loading, empty-folder, and no-search-results states. View mode, sort order, dual-pane and preview visibility, show dot files, and show status messages are persisted across sessions in local settings. The tabs of the last closed window reopen at launch; turn this off under **View → Restore Tabs at Launch**.
- **Native Menu & Shortcuts**: A native File/Edit/View menu declaration and guarded shortcut dispatch.
- **Settings**: **Settings…** (`⌘,`) in the application menu has four groups. Changes apply at once in all open windows, and each group has **Restore Defaults**.
  - **General**: start folders of the two panes, restoring tabs at launch, and the theme
  - **Files**: hidden files, live refresh (search results stay as they are until the search is cleared or repeated), Git status, and folder sizes
  - **Sidebar**: the folders behind Home, Desktop, Documents, Downloads, Pictures, Music, Movies, and iCloud Drive. A folder that does not exist is reported next to its field and is not used.
  - **View**: two panes, preview pane, status messages, the default view, and the columns in Details. Showing two panes or the preview from the toolbar or a menu changes only that window.

The test project includes filesystem and headless UI coverage. Native macOS interactions and accessibility require interactive verification.

## Safety and limitations

- Trash undo depends on the platform returning the actual Trash destination; where it does not, the move succeeds but is not undoable. Permanent deletion still requires confirmation and is irreversible.
- System file-clipboard interoperability and native Trash behavior require interactive macOS verification. External file lists are treated as copies because Avalonia does not expose a portable cut marker. Windows Recycle Bin moves do not currently expose a restore path to app-level Undo. Partial directory copies may leave partial destinations and are reported as failures.
- Symbolic links are copied as links: the copy points to the same target, and the target's contents are not copied. A folder cannot be copied or moved into itself, and a drive's root folder cannot be changed.
- On macOS, the sidebar lists browsable volumes mounted directly in `/Volumes`; on Linux, mounts under `/media` and `/run/media`; on Windows, ready drives other than the system drive.
- Ejecting is never forced and is refused while Mac Explorer is still changing files on the drive. On macOS it ejects every volume on that disk; internal drives are refused, and network shares are unmounted instead. Free space for macOS network shares is the last value macOS recorded, so it can be out of date. On Linux, the drive is unmounted with `umount`, which may need permission. Drives cannot be ejected on Windows.
- Search is scoped to the active folder, not Spotlight/global indexed search.
- Drag-and-drop (internal moves/copies plus external file drops) and live filesystem watching are implemented; non-iCloud cloud-provider integration, and performance/accessibility guarantees are not completed features. Signed and notarized packaging is scripted but needs Developer ID certificates (see Packaging).

## Build and test

Install the .NET 10 SDK (the SDK version and roll-forward policy are specified in [global.json](global.json)). From the repository root:

```bash
./scripts/build.sh
```

The [build helper](scripts/build.sh) builds the application and then runs `dotnet test` **with test-project compilation enabled**. It does not reuse potentially stale test binaries. Release is the default; use `CONFIGURATION=Debug ./scripts/build.sh` for Debug.

`build.sh` and `test.sh` skip `MacIntegrationTests`, which open Finder and Terminal and use the real Trash. Add `--integration` to include them. A `--filter` passed to `test.sh` replaces this default. CI always runs every test.

To run the application in development:

```bash
./scripts/run.sh
```

To run the regression project directly:

```bash
dotnet test src/MacExplorer.Tests/MacExplorer.Tests.csproj --configuration Release
```

## Packaging and installation (macOS)

The scripts build a macOS application bundle, a native installer package (`.pkg`) and a disk image (`.dmg`). They need macOS with the .NET SDK, `codesign` and `ditto`. The package also needs `pkgbuild`, and the disk image needs `create-dmg` (for example `brew install create-dmg`).

### 1. Package the application

```bash
# Package for Apple Silicon (osx-arm64, default)
./scripts/package.sh osx-arm64

# Or package for Intel Macs (osx-x64)
./scripts/package.sh osx-x64
```

The [package script](scripts/package.sh):
- Publishes a self-contained Release build and assembles `MacExplorer.app`, with the version from the project file
- Signs the bundle with `MACOS_SIGN_IDENTITY` when it is set, otherwise with an ad-hoc signature for local use
- Creates `artifacts/MacExplorer-<version>-<arch>.pkg`, which quits a running installed copy and replaces it
- Creates `artifacts/MacExplorer-<version>-<arch>.dmg` for drag-and-drop installation

Use `--pkg-only` or `--dmg-only` for a single format. A missing tool or a failed step stops the script with an error and leaves earlier artifacts as they were. Do not run it twice at the same time for the same processor.

### 2. Install or update

```bash
# Build and install to /Applications
./scripts/install.sh osx-arm64

# Install to ~/Applications for non-admin users
./scripts/install.sh osx-arm64 --user

# Install with the macOS installer package (.pkg)
./scripts/install.sh osx-arm64 --pkg

# Install the bundle from the last package.sh run without building again
./scripts/install.sh osx-arm64 --reuse
```

The [install script](scripts/install.sh):
- Checks and copies the new version first, then quits only the installed copy that it replaces
- Puts the previous version back if the replacement fails
- Removes a second copy from the other Applications folder, so that one installation remains; settings and themes are kept
- Clears the quarantine attribute and registers the app with LaunchServices

`./scripts/verify-package.sh osx-arm64` checks the created files and starts the app for a few seconds with an empty home folder. CI packages and verifies both processors on `master`, on tags and when started by hand, and keeps the files for five days.

`bash scripts/tests/workflow.sh` tests both scripts in temporary folders with simulated system commands. It does not touch installed applications.

### Signing and notarization

Packages for other people need an Apple Developer Program membership, a **Developer ID Application** certificate for the app and the disk image, and a **Developer ID Installer** certificate for the `.pkg`. Install both certificates in the login keychain, then store the notary credentials once. The command asks for an app-specific password:

```bash
xcrun notarytool store-credentials "macexplorer-notary" --apple-id "<apple-id>" --team-id "<team-id>"
```

Then build each release package:

```bash
export MACOS_SIGN_IDENTITY="Developer ID Application: <Name> (<TEAMID>)"
export MACOS_INSTALLER_IDENTITY="Developer ID Installer: <Name> (<TEAMID>)"
export MACOS_NOTARY_PROFILE="macexplorer-notary"
./scripts/package.sh osx-arm64 --release
```

The app, the `.pkg` and the `.dmg` are signed, notarized and stapled. With `--release`, a missing setting or a failed step stops the script and publishes nothing. Without it, and without these variables, the script uses an ad-hoc signature for local use. Never commit certificates or passwords.

Application logs are written to `~/Library/Application Support/MacExplorer/logs/`.

## Regression coverage

The [test project](src/MacExplorer.Tests/MacExplorer.Tests.csproj) includes filesystem/model/history/search tests and browser, coordinator, shortcut, clipboard, and headless UI regressions. The headless dependency is `Avalonia.Headless.XUnit` 12.2.2, matching the application's Avalonia version.

The standalone [test application](src/MacExplorer.Tests/TestApplication.cs) loads Fluent and DataGrid resources without instantiating production App or starting home-folder navigation. UI/coordinator tests use injected filesystem, clipboard, search, shell, and dialog services; filesystem integration tests own unique temporary directories. Process-wide test parallelization is disabled because Avalonia Application state is global.

Assertions cover availability for zero/single/multiple selection and busy states, transactional failed Back navigation, selection refresh, delayed search cancellation/navigation, actual collision destinations, partial cut retention, persistent copy, self/descendant safety, selection across presentations, rendered Details headers, pane widths at 960/1280/1600, focused-pane versus text-editing shortcuts, shell dispatch, dialog default/cancel/validation behavior, keyboard navigation and type-to-select, range selection with Shift+Arrow keys, and hidden-files/status-messages toggling.

Run the command above for the current results. No coverage percentage is claimed.

## 7-Zip archives

Mac Explorer opens supported archives (`.7z`, `.zip`, `.rar`, `.tar`, `.tar.gz`, and `.tgz`) in an in-app archive browser. The browser supports extraction, archive creation, search, and browsing archive folders. Files can be added to and deleted from `.7z` and `.zip` archives only. A `.tar.gz` or `.tgz` is first unpacked to a temporary `.tar`, which needs free space on the startup disk for its uncompressed size.

ZIP archives work without 7-Zip. All other formats need it, and so do ZIP archives with a password or an unusual compression method. When 7-Zip is installed, it is used for ZIP archives too.

When an archive has a password, Mac Explorer asks for it and checks it before extracting anything. The password is kept only while the archive window is open and is never saved. Archives with a password cannot be created.

Creating, changing and extracting show a percentage and can be cancelled. A cancelled new archive is removed, and a cancelled change leaves the archive as it was.

An archive with an entry that points outside the destination folder is refused before anything is extracted.

Mac Explorer searches `PATH` and common macOS Homebrew locations (`/opt/homebrew/bin` and `/usr/local/bin`). If 7-Zip is missing and the archive needs it, the archive browser offers installation with Homebrew. If Homebrew is unavailable, the dialog provides the manual install commands. The application does not use elevation or global package installation.

## Architecture

- **Models**: Represent filesystem entries (`FileSystemObject`, `FileItem`, `DirectoryItem`) and notify property changes.
- **ViewModels**: Own navigation, selection, availability, tab management, operation coordination, and dialog orchestration (`MainWindowViewModel`, `FileBrowserViewModel`, `ExplorerTabViewModel`, `SidebarViewModel`, `FileOperationActivityViewModel`).
- **Views**: Own presentation, focus, selection synchronization, and window-scoped dialogs (`MainWindow`, `FolderPaneView`, `SidebarView`).
- **Services**: Abstract filesystem operations (`IFileSystemService`), search (`ISearchService`), clipboard (`IClipboardService`, `IFileClipboardProvider`), shell opening (`IShellOpenService`), dual-pane state (`IDualPaneService`), undo/redo (`IUndoRedoService`), background operations (`IFileOperationQueue`), mounted volumes (`IVolumeMonitor`) and ejecting them (`IDriveEjector`), and settings (`SettingsService`, `ExplorerLocations`).
- **Input**: Centralized platform-aware keyboard shortcut resolution and hint generation (`ExplorerShortcuts`, `ExplorerUiHints`).

The production application is in [the application project](src/MacExplorer/MacExplorer.csproj); regression code is in [the test project](src/MacExplorer.Tests/MacExplorer.Tests.csproj); build and distribution scripts are in [scripts/](scripts/).

## License

This project is licensed under the MIT License; see [LICENSE](LICENSE). Dependencies, tools, and theme acknowledgements are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).


## Color themes

Choose **View → Color Theme…** (or the toolbar **Theme** button) to select System, a VS Code-inspired theme (Dark Modern, Light Modern, Dark+, or Light+), one of 41 Rex-inspired themes, or a built-in or locally discovered Ghostty-format theme. Hovering or keyboard-focusing a theme previews it temporarily; closing the menu or pressing Escape restores the saved theme, and clicking/Enter saves the selection. System follows the operating system appearance. Your selection is saved between sessions and shared by open windows.

Ghostty-format themes can also be discovered from `~/.config/ghostty/themes` and, on macOS, the Ghostty application bundle. The Rex-inspired themes are: Abyssal Trench, Alpine Milk, Basalt Shore, Buttercream Diner, Cathode Amber, Charcoal Atelier, Cinder Peak, Coastal Linen, Cobalt Foundry, Ember Hollow, Glacier Mint, Heliotrope Haze, Ink Meridian, Ivory Gallery, Juniper Smoke, Lavender Postcard, Merino Dark, Merino Light, Midnight Tundra, Misty Forest, Moss Cathedral, Neon Arcade, Newsprint Fog, Nocturne Rose, Orchard Breeze, Oxblood Library, Peach Veranda, Petrol Lagoon, Phosphor Archive, Polar Aurora, Porcelain Morning, Roasted Umber, Saffron Nightfall, Silver Point Dark, Silver Point Light, Sonoran Dusk, Static Noir, Sunlit Parchment, Terracotta Noon, Velvet Dusk, Whitby Bay. They use the bundled sRGB UI palettes from Rex Beta 0.1.0 (build 2061) with its **Use Theme** appearance as the reference. The colors cover window surfaces, tabs, pane borders, controls, menus, dialogs, and interaction states. Mac Explorer adjusts bundled foreground and focus colors where needed for contrast on its own surfaces.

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
