---
name: gortex-1-dirs
description: "Work in the . +1 dirs area — 52 symbols across 2 files (100% cohesion)"
---

# . +1 dirs

52 symbols | 2 files | 100% cohesion

## When to Use

Use this skill when working on files in:
- ``
- `scripts/generate-icon-layers.py`

## Key Files

| File | Symbols |
|------|---------|
| `` | extend, append |
| `scripts/generate-icon-layers.py` | main, blend_over, b, y, x, ... |

## How to Explore

```
analyze(operation:"communities", id:"community-0")
explore(operation:"context", task:"understand . +1 dirs", format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
