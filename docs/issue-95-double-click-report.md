# Issue 95: Double-clicking opens an item twice — Implementation Report

## Problem

`FolderPaneView` raised `OpenRequested` from two places for one double-click: when the second press arrived, and again for the double-tap event that Avalonia raises for the same press.

## Change

The double-tap handler is removed. The press handler already opens the item in Details, List and Icons, and ignores empty space, scroll bars and column headers. Double-clicking the edge of a column header to fit its width uses a separate handler and is unchanged. Enter and "Open" in the context menu do not use either handler.

## Verification

A headless test double-clicks a file and a folder in all three views and expects one open request. It then double-clicks empty space, and a column header in Details, and expects no further request.

The running app was not checked.
