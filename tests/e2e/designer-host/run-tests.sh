#!/usr/bin/env bash
# Entry script of the `tests` service in tests/e2e/designer-host/docker-compose.yml.
# Clones the read-only /src into the writable /work tmpfs, waits for the designer host's address and runs the
# Phase 7 host-contract scenarios against it over a real socket.
set -euo pipefail

mkdir -p "$HOME" "$NUGET_PACKAGES"

if [ ! -d "${OPANET_E2E_FS_ROOT:?OPANET_E2E_FS_ROOT must be set on the compose path}" ] || [ ! -w "$OPANET_E2E_FS_ROOT" ]; then
  echo "OPANET_E2E_FS_ROOT=$OPANET_E2E_FS_ROOT must exist and be writable" >&2
  exit 1
fi

git config --global --add safe.directory /src
git clone --no-local /src /work/repo
cd /work/repo

dotnet restore OpaNet.sln

url_file=/run/opanet/host-url
for _ in $(seq 1 600); do
  [ -s "$url_file" ] && break
  sleep 0.5
done
if [ ! -s "$url_file" ]; then
  echo "The designer host did not publish its address to $url_file" >&2
  exit 1
fi

OPANET_DESIGNER_HOST_URL=$(cat "$url_file")
export OPANET_DESIGNER_HOST_URL
echo "OPANET_DESIGNER_HOST_URL=$OPANET_DESIGNER_HOST_URL"

dotnet test tests/OpaNet.E2E.Tests/OpaNet.E2E.Tests.csproj -p:OpaNetRunE2E=true -c Release --no-restore \
  --filter "Category=e2e&TestCategory=phase-designer-host&TestCategory=HostContract"
