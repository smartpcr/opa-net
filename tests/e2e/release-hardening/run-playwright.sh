#!/usr/bin/env bash
# Entry script of the `tests` service in tests/e2e/release-hardening/docker-compose.yml.
# Copies the read-only /src into the writable /work tmpfs, restores web/designer there, stages the QA-owned A17 spec
# next to the browser suite, waits for the designer host's address and runs the suite against it. Playwright's
# globalSetup sees OPANET_DESIGNER_HOST_URL set, so it only probes the host and spawns nothing.
set -euo pipefail

mkdir -p "$HOME" /work/repo

# Only the sources the browser suite needs; host build outputs and any local node_modules stay behind.
tar -C /src --exclude=node_modules --exclude=bin --exclude=obj --exclude=artifacts --exclude=.git -cf - web tests/Features \
  | tar -C /work/repo -xf -

cd /work/repo/web/designer
npm ci --no-audit --no-fund

stage=e2e/__forge_e2e__/compose
mkdir -p "$stage"
cp /work/repo/tests/Features/harness-PORT-OPA-TO-.NET/release-hardening/playwright/*.spec.ts "$stage/"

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

# Traces, screenshots and the HTML report go to the bind-mounted /out (artifacts/e2e/release-hardening on the host),
# not the /work tmpfs that `down -v` discards. umask 0 keeps them removable by the runner's (different) uid.
umask 0000
export PLAYWRIGHT_HTML_OUTPUT_DIR=/out/playwright-report
npx playwright test -c e2e --output /out/test-results
