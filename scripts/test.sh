#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(cd -- "$SCRIPT_DIR/.." && pwd)"
TEST_PROJECT="$PROJECT_ROOT/src/MacExplorer.Tests/MacExplorer.Tests.csproj"
CONFIGURATION="${CONFIGURATION:-Debug}"

if ! command -v dotnet >/dev/null 2>&1; then
  echo "Error: .NET SDK (dotnet) is required." >&2
  exit 127
fi

cd "$PROJECT_ROOT"
dotnet test "$TEST_PROJECT" --configuration "$CONFIGURATION" "$@"
