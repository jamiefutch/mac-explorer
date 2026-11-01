#!/bin/bash

# Mac Explorer Clean Script

set -e

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(dirname "$SCRIPT_DIR")"
cd "$PROJECT_ROOT"

echo "Cleaning Mac Explorer..."

# Clean the project
echo "Cleaning project..."
dotnet clean src/MacExplorer/MacExplorer.csproj

# Remove bin and obj directories
echo "Removing build directories..."
rm -rf src/MacExplorer/bin
rm -rf src/MacExplorer/obj

echo "Clean complete!"
