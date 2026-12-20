---
name: gortex-macexplorer-tests-services-1-dirs-windowregistryservice
description: "Work in the MacExplorer.Tests/Services +1 dirs · WindowRegistryService area — 61 symbols across 2 files (76% cohesion)"
---

# MacExplorer.Tests/Services +1 dirs · WindowRegistryService

61 symbols | 2 files | 76% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer.Tests/Services/WindowRegistryServiceTests.cs`
- `src/MacExplorer/Services/WindowRegistryService.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer.Tests/Services/WindowRegistryServiceTests.cs` | FillTogglesOffAndRestoresPreviousBoundsEvenWhenMaximized, BoundsHelpersFallbackWhenScalingIsNonPositive, IsFilledReturnsFalseForFullScreenAndMinimizedWindows, ComputeCenterBoundsHandlesNonZeroOriginAndScaling, WindowRegistryServiceTests, ... |
| `src/MacExplorer/Services/WindowRegistryService.cs` | _lastFillToggleTick, sizeB, window, posB, currentSize, ... |

## Connected Communities

- **MacExplorer/Services · ArrangeTwoWindows** (3 cross-edges)
- **MacExplorer/Services +1 dirs · MacWindowFrameHelperComputesBot…** (2 cross-edges)
- **MacExplorer/Services · TryGetNSWindow** (2 cross-edges)
- **MacExplorer · MainWindow** (2 cross-edges)
- **MacExplorer/Services +4 dirs · Add** (1 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-36")
explore(operation:"context", task:"understand MacExplorer.Tests/Services +1 dirs · WindowRegistryService", format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
