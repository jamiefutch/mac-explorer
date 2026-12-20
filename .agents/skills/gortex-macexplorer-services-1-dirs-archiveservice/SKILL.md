---
name: gortex-macexplorer-services-1-dirs-archiveservice
description: "Work in the MacExplorer/Services +1 dirs · ArchiveService area — 115 symbols across 5 files (87% cohesion)"
---

# MacExplorer/Services +1 dirs · ArchiveService

115 symbols | 5 files | 87% cohesion

## When to Use

Use this skill when working on files in:
- `src/MacExplorer.Tests/Services/ArchiveServiceTests.cs`
- `src/MacExplorer/Services/ArchiveProcessRunner.cs`
- `src/MacExplorer/Services/ArchiveService.cs`
- `src/MacExplorer/Services/IArchiveProcessRunner.cs`
- `src/MacExplorer/Services/IArchiveService.cs`

## Key Files

| File | Symbols |
|------|---------|
| `src/MacExplorer.Tests/Services/ArchiveServiceTests.cs` | cancellationToken, arguments, RunAsync, output, executable |
| `src/MacExplorer/Services/ArchiveProcessRunner.cs` | reader, ReadLinesAsync, RunAsync, cancellationToken, executable, ... |
| `src/MacExplorer/Services/ArchiveService.cs` | cancellationToken, _runner, ArchiveService, cancellationToken, progress, ... |
| `src/MacExplorer/Services/IArchiveProcessRunner.cs` | ArchiveProcessResult, IArchiveProcessRunner, executable, output, ExitCode, ... |
| `src/MacExplorer/Services/IArchiveService.cs` | InstallAsync, ArchiveFormat, Zip, progress, ArchiveInstallResult, ... |

## Connected Communities

- **MacExplorer · FullPath** (5 cross-edges)
- **MacExplorer/Services +4 dirs · Add** (1 cross-edges)
- **MacExplorer/Services +3 dirs · Parse** (1 cross-edges)
- **MacExplorer/Dialogs +3 dirs** (1 cross-edges)

## How to Explore

```
analyze(operation:"communities", id:"community-17")
explore(operation:"context", task:"understand MacExplorer/Services +1 dirs · ArchiveService", format:"gcx")
```

_`format: "gcx"` returns the [GCX1 compact wire format](../../docs/wire-format.md) — round-trippable, ~27% fewer tokens than JSON. Drop it for JSON output; agents using `@gortex/wire` or the Go `github.com/gortexhq/gcx-go` package decode either._
