#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(cd -- "$SCRIPT_DIR/.." && pwd)"
APP_PROJECT="$PROJECT_ROOT/src/MacExplorer/MacExplorer.csproj"
TEST_PROJECT="$PROJECT_ROOT/src/MacExplorer.Tests/MacExplorer.Tests.csproj"
CONFIGURATION="${CONFIGURATION:-Release}"
TEST_FILTER=(--filter 'FullyQualifiedName!~MacIntegrationTests')

for argument in "$@"; do
  case "$argument" in
    --integration) TEST_FILTER=() ;;
    *)
      echo "Usage: $0 [--integration]" >&2
      exit 2
      ;;
  esac
done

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
if [[ ${#TEST_FILTER[@]} -gt 0 ]]; then
  echo "Skipping the tests that open Finder and Terminal and use the Trash. Add --integration to include them."
fi
dotnet test "$TEST_PROJECT" --configuration "$CONFIGURATION" ${TEST_FILTER[@]+"${TEST_FILTER[@]}"}

echo "Build and tests completed successfully."
