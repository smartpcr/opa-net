#!/usr/bin/env bash
# Entry script of the `tests` service in tests/e2e/bundles-and-cli/docker-compose.yml.
# Clones the read-only /src into the writable /work tmpfs and runs the Phase 5 suites from there.
set -euo pipefail

mkdir -p "$HOME" "$NUGET_PACKAGES"

if [ ! -d "${OPANET_E2E_FS_ROOT:?OPANET_E2E_FS_ROOT must be set on the compose path}" ] || [ ! -w "$OPANET_E2E_FS_ROOT" ]; then
  echo "OPANET_E2E_FS_ROOT=$OPANET_E2E_FS_ROOT must exist and be writable" >&2
  exit 1
fi

git config --global --add safe.directory /src
git clone --no-local /src /work/repo
cd /work/repo

# The Stage 5.1 bundle unit tests live in OpaNet.Tests.Bundles (the plan names OpaNet.Runtime.Tests.Bundles; both match).
dotnet restore OpaNet.sln
dotnet test OpaNet.sln -c Release --no-restore \
  --filter "FullyQualifiedName~OpaNet.Cli.Tests|FullyQualifiedName~OpaNet.Runtime.Tests.Bundles|FullyQualifiedName~OpaNet.Tests.Bundles|TestCategory=phase-bundles-and-cli"