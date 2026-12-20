---
name: gortex-macexplorer-services-findmenuitembytitle
description: "Work in the MacExplorer/Services · FindMenuItemByTitle area — 47 symbols across 2 files (89% cohesion)"
---

# MacExplorer/Services · FindMenuItemByTitle

47 symbols | 2 files | 89% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer/Services/FileSystemService.cs`
- `src/MacExplorer/Services/MacWindowMenuShortcutHelper.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer/Services/FileSystemService.cs` | DllImport |
| `src/MacExplorer/Services/MacWindowMenuShortcutHelper.cs` | expectedTitle, receiver, arg1, receiver, ModifierControl, ... |

## Connected Communities

- **MacExplorer/Services +3 dirs · Parse** (1 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-27")
explore(operation:"context", task:"understand MacExplorer/Services · FindMenuItemByTitle", format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
