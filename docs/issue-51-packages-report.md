# Issue 51: Applications and other packages open like files — Implementation Report

macOS applications are folders on disk. The app now treats them, and other packages such as `.photoslibrary` and `.rtfd`, like files.

- Double-click, **Enter** and `⌘O` launch an application, or open a package in its own program.
- **Show Package Contents** in the context menu browses inside.
- `MacPackages` asks macOS whether a folder is a package. It asks only for folders with an extension, so `Project v1.2` stays a folder.

## Where packages behave differently from folders

| Place | Behaviour |
|---|---|
| Sorting | with the files |
| Icon | file icon |
| Type column, Properties | `Application` or `Package` |
| Dropping an item on a package | goes into the folder shown, never into the package |
| **Open in New Tab** | not offered |
| **Open With…** | offered |
| **Open in Terminal** | opens the folder shown |
| Size, **Disk Usage**, copy, move, Trash, undo | unchanged: they work on the whole bundle |

## Verification

- `PackageTests` covers opening, folders with a dot in the name, links, the menu, dropping in all three views, and copy, move and undo.
- Trash was not tested with a package. Its code is unchanged and already moves folders whole.
- A throwaway application bundle was launched through `ShellOpenService`. All 105 applications in `/Applications` and `/System/Applications` were recognised.
- Listing `/Applications` took 6 to 46 ms, and 5,000 folders with a dot in their name 248 ms.
- The running app was not checked.

## Difference from the suggestion

The issue suggested `NSWorkspace isFilePackageAtPath:`. `kCFURLIsPackageKey` gives the same information without Objective-C calls, from the background thread that lists folders.
