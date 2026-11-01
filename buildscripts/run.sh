#!/bin/bash

# Mac Explorer Run Script

set -e

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(dirname "$SCRIPT_DIR")"
cd "$PROJECT_ROOT"

echo "Running Mac Explorer..."

# Build the project first
echo "Building project..."
dotnet build src/MacExplorer/MacExplorer.csproj --configuration Debug

# Run the application
echo "Starting Mac Explorer..."
dotnet run --project src/MacExplorer/MacExplorer.csproj

echo "Mac Explorer exited."
