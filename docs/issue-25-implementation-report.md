# Issue 25 implementation report

The Quick access sidebar lists external drives, disk images, and network shares below the built-in folders and above user-added shortcuts. One background monitor, shared by all windows, reads the operating system's mount table every two seconds. If a read fails, the last known list stays in place.

When a drive is removed, every pane showing it, including panes in inactive tabs, opens the nearest accessible parent of the mount point. A busy pane moves after its current operation finishes. Going back to the removed drive reports an error, as for any missing folder.

macOS lists browsable volumes directly in `/Volumes`. Linux lists mounts under `/media` and `/run/media`. Windows lists ready drives other than the system drive and does not check whether network drives are ready.

## Free space

Each drive shows its name with its free space below. Free space is measured on every read, but a drive that does not answer delays the update by at most 200 ms and keeps its last value. macOS network shares are never measured, because that can hang; they show the value macOS last recorded in the mount table. A drive whose free space is unknown shows only its name.

## Ejecting

Right-clicking a drive, or pressing `Shift+F10` on it, offers **Eject** when the drive can be ejected. All windows share one ejector, which runs a system tool without forcing it and stops waiting after 60 seconds:

| Drive | Command |
| --- | --- |
| macOS, on a disk other than the startup disk | `diskutil eject`, after `diskutil info` confirms that it is not a fixed internal drive |
| macOS network share | `diskutil unmount` |
| Linux | `umount` |
| Windows | Not available |

Before the command runs, every window cancels searches and stops live refresh on the drive. If any window is still changing files on it, nothing is ejected. On success, panes on the drive move to the nearest accessible parent. On failure, they stay and live refresh resumes. The reason appears in the status bar and in a dialog, including the name of the app using the drive if macOS reports it.

`Shift+F10` in the sidebar now opens the sidebar's own menu; it used to open the file pane's menu.

Known limit: an extraction started inside the archive window is not tracked, so Mac Explorer does not refuse to eject during it. The system tool may still report the drive as in use.

## Tests

Automated tests use fake monitors, synthetic mount records, and a fake command runner. They cover the monitor, free-space reads, the mount filters, the macOS record parser, the exact eject commands and their failures, sidebar updates, and pane behavior in several windows and tabs. A one-time check on Linux with a real `tmpfs` mount ejected it, and reported it as in use while another process had its working directory there.

## Not verified

The work was done on Linux. The native macOS `getfsstat` call, the `diskutil` commands and their exact messages, attaching and ejecting real drives, and macOS privacy prompts were not verified on a Mac.

Manual checklist for Apple Silicon and Intel Macs:

- [ ] Drives mounted before launch appear, and the log has no `getfsstat` warning.
- [ ] A USB drive, a disk image, and a network share each appear and disappear within about two seconds.
- [ ] System, Recovery, and Time Machine snapshot volumes do not appear.
- [ ] Ejecting a drive from Finder works while a pane shows it, with live refresh on and off, and the pane moves to `/Volumes`.
- [ ] Opening a drive for the first time shows the expected macOS privacy prompt, and denying it reports an error in the pane.
- [ ] An unreachable network share does not freeze the window.
- [ ] Free space roughly matches Finder's "available" value and changes after copying a large file. Mac Explorer counts 1 GB as 1024 MB and leaves out space that macOS could purge, so it can show less.
- [ ] Ejecting a USB drive works for an HFS+ or exFAT drive, an external APFS drive, a drive with several partitions (all its volumes disappear), and a disk image.
- [ ] Ejecting a network share unmounts it, and its free space is plausible.
- [ ] With a file from the drive open in another app, ejecting reports "in use" with that app's name.
- [ ] A second internal drive or partition offers no Eject action or is refused.
- [ ] Ejecting works while panes in two windows and an inactive tab show the drive, with live refresh on.
- [ ] Right-click and `Shift+F10` both offer Eject, and VoiceOver reads the drive's name and free space.
