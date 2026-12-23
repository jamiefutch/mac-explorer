# Issue 16 implementation report

Quick Access now supports adding folders with its context menu or by dropping folders from a file pane or an external application. User-added shortcuts can be removed from their context menu without deleting the folders. Shortcuts are stored in the existing settings file and synchronized across open windows. Duplicate paths are ignored, and saved shortcuts remain visible when their folders are unavailable.

Validation: the .NET test suite passed (232 tests), including coverage for persistence, synchronization, duplicate and invalid paths, and removal. The interactive folder picker and drag-and-drop flows were not manually exercised.
