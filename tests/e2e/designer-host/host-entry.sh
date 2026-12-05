#!/bin/sh
# Entry script of the `designer-host` service in tests/e2e/designer-host/docker-compose.yml.
# Starts the published host on loopback with an OS-assigned port (D11: no fixed port), then writes the address it
# logged on the "Now listening on:" line to /run/opanet/host-url for the `tests` service.
set -eu

url_file=/run/opanet/host-url
log=/tmp/designer-host.log
rm -f "$url_file" "$url_file.tmp"

dotnet /app/OpaNet.Designer.Host.dll --contentRoot /app --urls http://127.0.0.1:0 --Workspace:Root /workspaces >"$log" 2>&1 &
pid=$!
trap 'kill -TERM "$pid" 2>/dev/null || true' TERM INT

# Mirror the host log to the container output.
tail -n +1 -f "$log" &
tail_pid=$!

while kill -0 "$pid" 2>/dev/null; do
  url=$(sed -n 's/.*Now listening on: \(http:\/\/127\.0\.0\.1:[0-9][0-9]*\).*/\1/p' "$log" | head -n 1)
  if [ -n "$url" ]; then
    printf '%s' "$url" >"$url_file.tmp"
    mv "$url_file.tmp" "$url_file"
    break
  fi
  sleep 0.2
done

status=0
wait "$pid" || status=$?
kill "$tail_pid" 2>/dev/null || true
exit "$status"
