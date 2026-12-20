---
name: gortex-macexplorer-services-undoredoservice
description: "Work in the MacExplorer/Services · UndoRedoService area — 45 symbols across 3 files (80% cohesion)"
---

# MacExplorer/Services · UndoRedoService

45 symbols | 3 files | 80% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer/Services/FileOperationCompletedEventArgs.cs`
- `src/MacExplorer/Services/IUndoRedoService.cs`
- `src/MacExplorer/Services/UndoRedoService.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer/Services/FileOperationCompletedEventArgs.cs` | FileOperationCompletedEventArgs, AffectedDirectories, affectedDirectories, FileOperationCompletedEventArgs.<init> |
| `src/MacExplorer/Services/IUndoRedoService.cs` | Timestamp, UndoableOperation, UndoAsync, Metadata, SourcePath, ... |
| `src/MacExplorer/Services/UndoRedoService.cs` | operation, UndoRedoService.<init>, handlers, Notify, _undoStack, ... |

## Connected Communities

- **MacExplorer/Services +3 dirs · Parse** (1 cross-edges)
- **MacExplorer/Services +7 dirs** (1 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-33")
explore(operation:"context", task:"understand MacExplorer/Services · UndoRedoService", format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
