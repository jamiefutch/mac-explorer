# Issue 49: Dragging to another drive — Implementation Report

## Problem

Dragging files to another drive moved them. The pane compared `Path.GetPathRoot` of the source and destination, which is always `/` on macOS, so every drag looked like it stayed on one drive.

## Change

- `Services/VolumeLocator.cs` asks macOS for the mount point of a path with `statfs(2)` and reuses the record parser in `VolumeReader`. `/Users` and `/Applications` report the same volume, so firmlinks are handled. Other platforms still use the path root.
- `Services/DragVolumeCache.cs` decides whether any dragged item is on a different volume from the destination. It looks up each path once for as long as a drag stays in the pane.
- `FolderPaneView` uses that one decision in both `OnDragOver` and `OnDrop`, so the pointer badge and the result agree. The cache is cleared when the drag leaves the pane or drops. Crossing from one row to another also raises leave and enter events, so the clear is deferred and skipped when an enter event follows.

## Behaviour

| Drag | Result |
|---|---|
| All items on the destination's drive | Move |
| Any item on another drive | Copy all items, except any already in the destination folder |
| Option held | Copy |
| Files from another app | Copy, as before |
| Drive cannot be determined | Copy, so the original is kept |
| All items already in the destination folder, no key held | Nothing happens, whatever the drive lookup says |

A symbolic link that is dragged counts as being on the drive of its parent folder. A symbolic link used as the destination counts as being on the drive it points to.

## Verification

- `DragVolumeCacheTests` covers same drive, different drive, mixed selections, symbolic links, unknown volumes and caching, with a fake volume lookup.
- `VolumeLocatorTests` checks the real macOS lookup, including `/Users` and `/Applications`.
- `CrossVolumeDropTests` sends headless drag and drop events to a pane, then checks the effect shown and the files on disk. It also covers one lookup per path while a drag crosses items in all three views, and a mixed drop that holds an item already in the destination.
- A throwaway test, not kept, repeated the drop with the real lookup and a temporary HFS+ disk image.

## Still to check by hand

- The copy and move badges on the real macOS drag pointer.
- A drag in the running app to a USB drive or a mounted disk image.

## Known limit

`statfs` runs on the UI thread. A network share that has stopped responding could stall the pointer once each time a drag enters the pane or reaches a new folder on it.
