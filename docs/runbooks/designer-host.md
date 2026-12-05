# Runbook: OpaNet designer host

Owner: language-services engineer. Host: `src/OpaNet.Designer.Host` (architecture.md 2.8). It is a local,
single-user tool bound to `127.0.0.1` with no authentication (D11). The `/lsp` WebSocket bridge and `/api/v1/eval`
run in the same process (architecture.md 1.1.1).

## 1. Telemetry

The engine libraries emit through `System.Diagnostics` only. The host is the only component that references
OpenTelemetry (1.9.0); it subscribes to these sources:

| Source | Kind | Emits |
| --- | --- | --- |
| `OpaNet.Rego` | ActivitySource + Meter | `rego.compile`, `rego.eval` spans; `opanet.compile.duration`, `opanet.eval.duration`, `opanet.builtin.errors` |
| `OpaNet.Rego.LanguageServer` | ActivitySource + Meter | `lsp.request` spans (tags `rpc.method`, `outcome`); `opanet.lsp.request.duration`, `opanet.lsp.diagnostics.lag`, `opanet.blockedit.rejections` |
| `OpaNet.Designer.Host` | Meter | `opanet.lsp.sessions.active` (up-down counter) |
| `Microsoft.AspNetCore` | ActivitySource | `http.server` spans (each request, including the `/lsp` WebSocket upgrade) |

Trace context: an incoming W3C `traceparent` on `POST /api/v1/eval` continues into its `rego.eval` span. On
`GET /lsp`, every `lsp.request` span of the session is a child of the upgrade request's span (and so of its
`traceparent`).

Export is off by default; spans and metrics are collected in-process only. To export to an OTLP collector, set one of:

```bash
dotnet OpaNet.Designer.Host.dll --Telemetry:OtlpEndpoint http://127.0.0.1:4317
# or the standard OpenTelemetry variable
OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:4317 dotnet OpaNet.Designer.Host.dll
```

Setting only `OTEL_EXPORTER_OTLP_TRACES_ENDPOINT` or `OTEL_EXPORTER_OTLP_METRICS_ENDPOINT` exports just that signal, to
that exact URL; a signal-specific variable takes precedence over `Telemetry:OtlpEndpoint`. `Telemetry:OtlpEndpoint`
is a base URL like `OTEL_EXPORTER_OTLP_ENDPOINT`: with `OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf` the host appends
`/v1/traces` and `/v1/metrics` to it (for example `http://127.0.0.1:4318`); with gRPC (the default) it is used as is.

A `Telemetry:OtlpEndpoint` that is not an absolute URI stops the host at startup. The OTel service name is
`opanet-designer-host`.

Known issue: the OpenTelemetry 1.9.0 pin carries moderate NuGet advisories GHSA-g94r-2vxg-569j (`OpenTelemetry.Api`)
and GHSA-4625-4j76-fww9 (`OpenTelemetry.Exporter.OpenTelemetryProtocol`). The pin stays for this release by operator
decision; a follow-up bumps it. Until then, export only to a trusted collector on a trusted network.

## 2. SLIs and SLOs (architecture.md 6.2)

| SLI | Signal | SLO | Kill switch |
| --- | --- | --- | --- |
| `rego/applyBlockEdit` p95 latency | `opanet.lsp.request.duration{method="rego/applyBlockEdit"}` | < 100 ms on a 500-line module | `Designer:CanvasEnabled=false` |
| Compile diagnostics lag p95 | `opanet.lsp.diagnostics.lag` | < 750 ms (incl. 250 ms debounce) | `Lsp:CompileDebounceMs` raise (planned: the host does not bind this key yet; the debounce is fixed at 250 ms) |
| `/api/v1/eval` non-policy error rate | `http.server` spans of `POST /api/v1/eval` with a 5xx status other than `503 opanet_eval_disabled`, over all such spans | < 0.5 % of requests | `Designer:EvalEnabled=false` |
| Network builtins in designer | calls to `http.send`, `net.lookup_ip_addr`, `opa.runtime` from `/api/v1/eval` | 0 calls unless enabled | `Designer:AllowNetworkBuiltins` (default `false`) |

The network-builtin SLO holds structurally in this release. No implementation of `http.send`, `net.lookup_ip_addr` or
`opa.runtime` ships yet (the skeleton builtin set excludes them, and `AddNetBuiltins` registers nothing; tech-spec
C-61). So a policy calling them fails to compile (`422`, undefined function) whatever the switch says. The guard runs
anyway: with the default, the host removes those names after every engine customization, so a future registration
cannot reach `/api/v1/eval` unless an operator opts in.

Supporting signals:

- `opanet.lsp.sessions.active`: open `/lsp` sessions. The host refuses the 17th with `503 opanet_session_limit`; a
  gauge pinned at 16 means clients are not closing their sessions.
- `opanet.lsp.request.duration{outcome="error"}`: handler failures; each fails one request only (1.1.1).
- `opanet.eval.duration{outcome="error"|"cancelled"}`: evaluation errors and timeouts (`408 eval_cancel_error`).
- `opanet.blockedit.rejections{code}`: canvas edits the planner refused; a spike after a release points at the planner.
- Host log `LSP session faulted; closing its WebSocket with 1011.` marks a session fault.

## 3. Kill switches

All three live in the `Designer` configuration section: `appsettings.json`, environment variables
(`Designer__EvalEnabled=false`) or the command line (`--Designer:EvalEnabled false`). Rego files are the only persisted
state, so turning a switch back needs no data migration.

| Switch | Default | Effect when changed | Takes effect |
| --- | --- | --- | --- |
| `Designer:CanvasEnabled` | `true` | `false`: `initialize` reports `capabilities.experimental.canvasEnabled: false` so the designer falls back to the text editor; `rego/blockModel` and `rego/applyBlockEdit` fail with JSON-RPC error `-32803` (RequestFailed) | Each new `/lsp` session; an open session keeps its value until the designer reconnects (page reload) |
| `Designer:EvalEnabled` | `true` | `false`: `POST /api/v1/eval` returns `503 { "code": "opanet_eval_disabled" }`; the LSP keeps serving | Next request |
| `Designer:AllowNetworkBuiltins` | `false` | `true`: the host stops removing `http.send`, `net.lookup_ip_addr` and `opa.runtime` from the eval engine. **No-op in this release:** none of them is implemented or registered (tech-spec C-61), so calls still fail to compile. It only takes effect once a later release, or an embedder's engine customization, registers them | Next request |

The host reads the switches per request or per session, so an edit to a reloadable source (`appsettings.json`, which
ASP.NET Core watches by default) applies without a restart. Environment variables and command-line arguments are read
at startup only: change them and restart (section 4). Live reload applies to all three switches, including
`AllowNetworkBuiltins` (operator-approved security review). With the default `false`, the network builtins are removed
after every engine customization; because an edit can flip that live, restrict write access to `appsettings.json` to
operators.

When to pull a switch:

- `applyBlockEdit` p95 over 100 ms, or a spike in `opanet.blockedit.rejections` or canvas handler errors: set
  `Designer:CanvasEnabled=false`. Users keep editing text; Monaco buffers are unaffected.
- `/api/v1/eval` non-policy error rate over 0.5 %, or eval driving the host out of memory: set
  `Designer:EvalEnabled=false`.
- Any network builtin call that was not intentionally enabled (possible only once an implementation is registered):
  confirm `Designer:AllowNetworkBuiltins` is `false` and look for an override in the environment or on the command
  line.

## 4. Restart recovery

A process crash (`OutOfMemoryException`, `StackOverflowException`, native fault) takes down both LSP and eval
(architecture.md 1.1.1); recovery is a restart.

1. Capture the last log lines and, when exported, the last `rego.eval` / `lsp.request` spans: they name the request
   that was running.
2. If the same request crashes the host again, pull the matching kill switch before restarting (`EvalEnabled` for
   eval, `CanvasEnabled` for canvas methods).
3. Restart with the same `--urls` and `--Workspace:Root`, then check that `GET /healthz` returns
   `200 { "status": "ok", "opaCapabilities": "1.23.0" }`.
4. The designer reconnects `/lsp` on its own and replays `didOpen` from its Monaco models, so unsaved buffers survive
   in the browser. Saved files are on disk under `Workspace:Root`. Without `Workspace:Root` the host uses the
   in-memory workspace store, whose contents are lost on restart.
5. Confirm `opanet.lsp.sessions.active` climbs back to the number of open designer tabs.

A session fault (WebSocket closed with 1011) needs no action: only that session ends and the designer reconnects.
