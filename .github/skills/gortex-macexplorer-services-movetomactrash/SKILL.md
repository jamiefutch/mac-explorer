---
name: gortex-macexplorer-services-movetomactrash
description: "Work in the MacExplorer/Services · MoveToMacTrash area — 52 symbols across 2 files (81% cohesion)"
---

# MacExplorer/Services · MoveToMacTrash

52 symbols | 2 files | 81% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer/Services/FileSystemService.cs`
- `src/MacExplorer/Services/MacWindowFrameHelper.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer/Services/FileSystemService.cs` | name, TryCloneFile, destination, selector, selector, ... |
| `src/MacExplorer/Services/MacWindowFrameHelper.cs` | MarshalAs |

## Connected Communities

- **MacExplorer/Services +3 dirs · Parse** (1 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-15")
explore(operation:"context", task:"understand MacExplorer/Services · MoveToMacTrash", format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
