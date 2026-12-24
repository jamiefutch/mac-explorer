# Issue 25 implementation report

The Quick access sidebar lists external drives, disk images, and network shares below the built-in folders and above user-added shortcuts. One background monitor, shared by all windows, reads the operating system's mount table every two seconds. It does not access the drives themselves. If a read fails, the last known list stays in place.

When a drive is removed, every pane showing it, including panes in inactive tabs, opens the nearest accessible parent of the mount point. A busy pane moves after its current operation finishes. Going back to the removed drive reports an error, as for any missing folder.

macOS lists browsable volumes directly in `/Volumes`. Linux lists mounts under `/media` and `/run/media`. Windows lists ready drives other than the system drive and does not check whether network drives are ready. There is no eject action.

Automated tests use fake monitors and synthetic mount records. They cover the monitor, the mount filters, the macOS record parser, sidebar updates, and pane recovery.

## Not verified

The work was done on Linux. The native macOS `getfsstat` call, attaching and ejecting real drives, and macOS privacy prompts were not verified on a Mac.

Manual checklist for Apple Silicon and Intel Macs:

- [ ] Drives mounted before launch appear, and the log has no `getfsstat` warning.
- [ ] A USB drive, a disk image, and a network share each appear and disappear within about two seconds.
- [ ] System, Recovery, and Time Machine snapshot volumes do not appear.
- [ ] Ejecting a drive from Finder works while a pane shows it, with live refresh on and off, and the pane moves to `/Volumes`.
- [ ] Opening a drive for the first time shows the expected macOS privacy prompt, and denying it reports an error in the pane.
- [ ] An unreachable network share does not freeze the window.
