#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(cd -- "$SCRIPT_DIR/.." && pwd)"
APP_PROJECT="$PROJECT_ROOT/src/MacExplorer/MacExplorer.csproj"

if ! command -v dotnet >/dev/null 2>&1; then
  echo "Error: .NET SDK (dotnet) is required." >&2
  exit 127
fi

cd "$PROJECT_ROOT"

echo "Cleaning Mac Explorer..."

# Clean the project
echo "Cleaning project..."
dotnet clean "$APP_PROJECT"

# Remove bin and obj directories
echo "Removing build directories..."
rm -rf "$PROJECT_ROOT/src/MacExplorer/bin" "$PROJECT_ROOT/src/MacExplorer/obj"

echo "Clean complete!"
