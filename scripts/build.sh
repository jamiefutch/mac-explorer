#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(cd -- "$SCRIPT_DIR/.." && pwd)"
APP_PROJECT="$PROJECT_ROOT/src/MacExplorer/MacExplorer.csproj"
TEST_PROJECT="$PROJECT_ROOT/src/MacExplorer.Tests/MacExplorer.Tests.csproj"
CONFIGURATION="${CONFIGURATION:-Release}"

if ! command -v dotnet >/dev/null 2>&1; then
  echo "Error: .NET SDK (dotnet) is required." >&2
  exit 127
fi

cd "$PROJECT_ROOT"
echo "Building Mac Explorer ($CONFIGURATION)..."
dotnet build "$APP_PROJECT" --configuration "$CONFIGURATION"

echo "Running tests..."
# The app build does not build the separate test project. Let test compile it so
# changes to tests (and a clean checkout) cannot silently use stale test binaries.
dotnet test "$TEST_PROJECT" --configuration "$CONFIGURATION"

echo "Build and tests completed successfully."
