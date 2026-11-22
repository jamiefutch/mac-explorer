#!/bin/bash

# Mac Explorer Build Script

set -e

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(dirname "$SCRIPT_DIR")"
cd "$PROJECT_ROOT"

echo "Building Mac Explorer..."

# Restore packages
echo "Restoring packages..."
dotnet restore src/MacExplorer/MacExplorer.csproj

# Build the project
echo "Building project..."
dotnet build src/MacExplorer/MacExplorer.csproj --configuration Release

# Run tests
echo "Running tests..."
dotnet test src/MacExplorer.Tests/MacExplorer.Tests.csproj

# Publish for macOS
echo "Publishing for macOS..."
dotnet publish src/MacExplorer/MacExplorer.csproj --configuration Release --runtime osx-x64 --self-contained true

echo "Build complete!"
