# Issue 85: Remove leftover backup files and unused code — Implementation Report

Each entry was checked for use through code, XAML, reflection and dependency injection before it was removed. None was used.

- Removed the two `.bak` files and the two duplicate scripts. `*.bak` is now ignored.
- `BreadcrumbItem` is used by the address bar, so it moved to its own file.
- Removed `ViewModeService`, `ContextMenuService`, their interfaces, `FilePropertiesViewModel`, `FileSystemItemViewModel`, `AddressBarViewModel`, `PaneViewModel` and `ViewLocator`.
- Removed `SpotlightSearchAsync`, `FilterAsync`, `SearchFilters` and their tests.
- Removed `DirectoryItem.CalculateChildCount` and `HasSubfolders`.
- Removed the `System.Reactive` package and its licence notice.
