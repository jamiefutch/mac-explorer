---
name: gortex-macexplorer-services-1-dirs-macwindowframehelpercomputesbot
description: "Work in the MacExplorer/Services +1 dirs · MacWindowFrameHelperComputesBot… area — 51 symbols across 3 files (79% cohesion)"
---

# MacExplorer/Services +1 dirs · MacWindowFrameHelperComputesBot…

51 symbols | 3 files | 79% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer.Tests/Services/WindowRegistryServiceTests.cs`
- `src/MacExplorer/Services/MacWindowFrameHelper.cs`
- `src/MacExplorer/Services/WindowRegistryService.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer.Tests/Services/WindowRegistryServiceTests.cs` | MacWindowFrameHelperComputesBottomLeftRectsAccurately, ComputeTileBoundsCoversHalvesAndQuarters |
| `src/MacExplorer/Services/MacWindowFrameHelper.cs` | Y, ComputeCenterRect, receiver, visibleFrame, Size, ... |
| `src/MacExplorer/Services/WindowRegistryService.cs` | TopRightQuarter, region, TopHalf, ComputeTileBounds, TopLeftQuarter, ... |

## Entry Points

- `src/MacExplorer.Tests/Services/WindowRegistryServiceTests.cs::WindowRegistryServiceTests.ComputeTileBoundsCoversHalvesAndQuarters`
- `src/MacExplorer.Tests/Services/WindowRegistryServiceTests.cs::WindowRegistryServiceTests.MacWindowFrameHelperComputesBottomLeftRectsAccurately`

## How to Explore

```
analyze(operation:"communities", id:"community-25")
explore(operation:"context", task:"understand MacExplorer/Services +1 dirs · MacWindowFrameHelperComputesBot…", format:"gcx")
relations(operation:"usages", target:{symbol:"src/MacExplorer.Tests/Services/WindowRegistryServiceTests.cs::WindowRegistryServiceTests.ComputeTileBoundsCoversHalvesAndQuarters"}, format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
