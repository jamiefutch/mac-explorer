---
name: gortex-macexplorer-services-map
description: "Work in the MacExplorer/Services · Map area — 47 symbols across 4 files (88% cohesion)"
---

# MacExplorer/Services · Map

47 symbols | 4 files | 88% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer/Services/GhosttyThemeMapper.cs`
- `src/MacExplorer/Services/GhosttyThemeParser.cs`
- `src/MacExplorer/Services/RexThemeColors.cs`
- `src/MacExplorer/Services/RexThemes.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer/Services/GhosttyThemeMapper.cs` | bg, c, background, group, alpha, ... |
| `src/MacExplorer/Services/GhosttyThemeParser.cs` | GhosttyPalette, SelectionForeground, Foreground, Name, Background, ... |
| `src/MacExplorer/Services/RexThemeColors.cs` | Roles, UiColors, RexThemes |
| `src/MacExplorer/Services/RexThemes.cs` | Legacy, IsColorRole, Contrast, Keys, CreateLegacy, ... |

## Connected Communities

- **MacExplorer/Services +3 dirs · Parse** (5 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-18")
explore(operation:"context", task:"understand MacExplorer/Services · Map", format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
