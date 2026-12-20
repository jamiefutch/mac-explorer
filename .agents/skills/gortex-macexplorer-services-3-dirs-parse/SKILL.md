---
name: gortex-macexplorer-services-3-dirs-parse
description: "Work in the MacExplorer/Services +3 dirs · Parse area — 138 symbols across 10 files (77% cohesion)"
---

# MacExplorer/Services +3 dirs · Parse

138 symbols | 10 files | 77% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer.Tests/Services/GhosttyThemeTests.cs`
- `src/MacExplorer.Tests/Services/SettingsServiceTests.cs`
- `src/MacExplorer.Tests/Services/ThemeServiceTests.cs`
- `src/MacExplorer.Tests/Views/MainWindowTests.cs`
- `src/MacExplorer/App.xaml.cs`
- `src/MacExplorer/Services/GhosttyThemeParser.cs`
- `src/MacExplorer/Services/GhosttyThemes.cs`
- `src/MacExplorer/Services/RexThemes.cs`
- `src/MacExplorer/Services/SettingsService.cs`
- `src/MacExplorer/Services/ThemeService.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer.Tests/Services/GhosttyThemeTests.cs` | ParsesValidGhosttyThemeWithCommentsAndPalette, ParseReturnsNullWithoutRequiredColors, GhosttyThemeTests, ThemeServicePersistsLocalGhosttySelectionAcrossReloadAndValidatesOverrides, BuiltInGhosttyThemesHaveAllRolesAndAccessibleContrast |
| `src/MacExplorer.Tests/Services/SettingsServiceTests.cs` | SaveWritesAtomicallyAndLeavesNoTempFiles |
| `src/MacExplorer.Tests/Services/ThemeServiceTests.cs` | PreviewAppliesWithoutPersistingOrRaisingChanged, StartupFailurePreservesCustomSelectionUntilReload, InvalidReloadKeepsValidThemesAndRemovingSelectionFallsBack, BundledRexPalettesHaveAccessibleTextAndFocusColors, FailedFallbackSaveRetainsThemeState, ... |
| `src/MacExplorer.Tests/Views/MainWindowTests.cs` | RexSelectedRowsUseThemedTextAndDimWhenFocusLeaves, name, OpenWindowsApplyAndRemoveRexControlStyles, mode |
| `src/MacExplorer/App.xaml.cs` | Initialize |
| `src/MacExplorer/Services/GhosttyThemeParser.cs` | GhosttyThemeParser, content, TryParseColor, color, ToThemeId, ... |
| `src/MacExplorer/Services/GhosttyThemes.cs` | theme, GhosttyThemes, BuiltInGroup, key, IsColorRole, ... |
| `src/MacExplorer/Services/RexThemes.cs` | Resolve, Create, IsImported, id, theme |
| `src/MacExplorer/Services/SettingsService.cs` | SettingsService.<init>, TryBackupCorruptFile, Save, T, _configPath, ... |
| `src/MacExplorer/Services/ThemeService.cs` | settings, ThemeCatalogEntry, _settings, Catalog, _lastPreviewAppliedUtc, ... |

## Entry Points

- `src/MacExplorer.Tests/Services/ThemeServiceTests.cs::ThemeServiceTests.BundledRexPalettesHaveAccessibleTextAndFocusColors`
- `src/MacExplorer.Tests/Views/MainWindowTests.cs::MainWindowTests.OpenWindowsApplyAndRemoveRexControlStyles`
- `src/MacExplorer.Tests/Services/GhosttyThemeTests.cs::GhosttyThemeTests.BuiltInGhosttyThemesHaveAllRolesAndAccessibleContrast`
- `src/MacExplorer.Tests/Views/MainWindowTests.cs::MainWindowTests.RexSelectedRowsUseThemedTextAndDimWhenFocusLeaves`
- `src/MacExplorer.Tests/Services/ThemeServiceTests.cs::ThemeServiceTests.ExistingFileGetsRexThemesAndCanOverrideThem`

## Connected Communities

- **MacExplorer/Services +7 dirs** (13 cross-edges)
- **MacExplorer/Services +4 dirs · Add** (7 cross-edges)
- **MacExplorer/Services · Map** (6 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-32")
explore(operation:"context", task:"understand MacExplorer/Services +3 dirs · Parse", format:"gcx")
relations(operation:"usages", target:{symbol:"src/MacExplorer.Tests/Services/ThemeServiceTests.cs::ThemeServiceTests.BundledRexPalettesHaveAccessibleTextAndFocusColors"}, format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
