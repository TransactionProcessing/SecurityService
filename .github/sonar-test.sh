#!/usr/bin/env bash
set -euo pipefail

if [ "$GITHUB_EVENT_NAME" = "pull_request" ] || [ "$GITHUB_EVENT_NAME" = "push" ]; then
  mkdir -p TestResults/sonar
  report="$GITHUB_WORKSPACE/TestResults/sonar/SecurityService.UnitTests.xml"
  (
    cd SecurityService.UnitTests
    dotnet-coverage collect "dotnet test --project SecurityService.UnitTests.csproj --configuration Release --no-build --no-restore" --output-format xml --output "$report"
  )
  if [ ! -s "$report" ]; then
    echo "Coverage report missing for SecurityService.UnitTests" >&2
    exit 1
  fi
fi
