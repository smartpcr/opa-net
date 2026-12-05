<overview>
I'm the Forge Engineer agent on workstream "Workspace Store and Eval API" (Stage 7.2 of implementation-plan.md, iteration 1), branch `ws/harness-PORT-OPA-TO-.NET/phase-designer-host-stage-workspace-store-and-eval-api`, worktree `e:\work\github\opa-net\.worktree\stage-7.2-workspace-store-and-eval-api`. The task: in `src/OpaNet.Designer.Host`, implement `IWorkspaceStore` (InMemory + FileSystem with path confinement), the workspace endpoints with ETag/If-Match, `POST /api/v1/eval` through the facade using the designer capabilities profile, the outcome→status mapping, and TimeProvider-based timeouts. Add tests in `tests/OpaNet.Designer.Host.Tests` for the 5 scenarios. Constraints: no git mutations, no deleting production code, keep the diff under about 800 lines, the build must pass (`dotnet build --nologo --verbosity minimal`), run tests, write `.forge/iter-notes.md`, and finish with a summary (commands and results, open-questions JSON block if needed) followed by `DONE`.
</overview>

<history>
1. Read `.forge/memory/workstream-context.md`. This is iteration 1, with no prior notes or evaluator feedback.
2. Read the plan docs:
   - implementation-plan.md Stage 7.2 (lines 576-596)
   - tech-spec 7.0.2/7.0.4/7.0.5 (the IWorkspaceStore signature) and 7.1 (error catalog)
   - architecture.md 4.5 endpoint table (lines 473-481) and S6
   - e2e-scenarios.md P7-08 to P7-13 (lines 1215-1275)
   - the attachment, briefly
3. Inspected the existing host:
   - `Program.cs`, `Lsp/LspBridge.cs` (pattern for `AddLspBridge`/`MapLsp`, error record `{code, message}`), `LspSessionLimiter`.
   - Tests: `DesignerHostFactory` (ctor `(string? webRootPath = null, Action<IServiceCollection>? configureTestServices = null)`), `HostEndpointTests`, `TempDirFixture`.
4. Inspected the facade: `RegoEngineBuilder` (WithRegoVersion, ConfigureBuiltins, AddModule, AddData, Build throws RegoCompileException), `PreparedQuery.EvaluateAsync(RegoValue?, EvalOptions?, CancellationToken)`, `ResultSet`, `TraceEvent`, `RegoEvalException` (`CancelErrorCode = "eval_cancel_error"`, `ToDiagnostic()`), `Capabilities` (private ctor; `Capabilities.Load(stream)` from JSON is the only extension path; `Supported` sentinel resolves to Opa_1_23_0 ∩ registry names).
5. Started implementing. Files were created as listed below; nothing has been built yet.
</history>

<work_done>
Files modified:
- `Directory.Packages.props`: added `<PackageVersion Include="Microsoft.Extensions.TimeProvider.Testing" Version="10.0.0" />` after Mvc.Testing, with a comment.
- `tests/OpaNet.Designer.Host.Tests/OpaNet.Designer.Host.Tests.csproj`: added `<PackageReference Include="Microsoft.Extensions.TimeProvider.Testing" />`.

Files created, under `src/OpaNet.Designer.Host/`:
- `Workspaces/IWorkspaceStore.cs` (namespace `OpaNet.Rego.Designer`):
  - records `WorkspaceInfo`, `WorkspaceFileInfo(Path, ETag)`, `WorkspaceFile`
  - enum `WriteOutcome {Created, Updated, ETagMismatch}`
  - `WriteResult`
  - interface `IWorkspaceStore`, per tech-spec. Delete success returns `Updated`; not found returns null.
- `Workspaces/WorkspacePaths.cs`:
  - `WorkspacePathException : ArgumentException` (`InvalidPathCode = "opanet_invalid_path"`, `Code`).
  - `WorkspacePaths.NormalizeWorkspaceId` (single segment) and `NormalizeFilePath`:
    - treats `\` as `/`
    - rejects rooted paths and those starting with `/`
    - rejects `..`, control characters and `<>:"|?*`
    - rejects segments with a leading space or a trailing dot/space
    - drops empty and `.` segments
  - `WorkspaceETags.Compute` (quoted hex of the first 16 bytes of the SHA-256 of the UTF-8 content) and `Satisfies(ifMatch, current)`: null/empty ifMatch means no precondition; `*`; comma-separated list; strong comparison where `W/` never matches; unquoted tags are tolerated.
- `Workspaces/InMemoryWorkspaceStore.cs`: lock plus sorted dictionaries; has an `AddWorkspace(id)` helper; a write creates the workspace implicitly.
- `Workspaces/FileSystemWorkspaceStore.cs`:
  - `RootConfigurationKey = "Workspace:Root"`. Each directory under the root is a workspace.
  - Confinement: the lexical GetFullPath must be under the root, and each existing component with a `LinkTarget` must `ResolveLinkTarget(true)` under the root (or the resolved root).
  - Atomic write: a temp file `.opanet-<guid>.tmp` in the target directory, then `File.Move(overwrite)`; `Resolve` is re-checked after `CreateDirectory`.
  - A `SemaphoreSlim` serializes writes and deletes. Text is UTF-8 without BOM.
  - Listing skips reparse points and temp files.
- `ApiResults.cs` (internal static):
  - codes `opanet_invalid_request`, `opanet_body_too_large`, `opanet_etag_mismatch`, `opanet_invalid_rego_version`
  - `Error(status, code, msg)` returns `Results.Json(ApiError)`
  - `BodyTooLarge(limit)` returns 413
  - `ReadBodyAsync(request, limit, ct)` checks Content-Length first, then counts bytes as it reads; returns null when over the limit.
- `DesignerOptions.cs` (section "Designer"): `AllowNetworkBuiltins` (false), `MaxRequestBodyBytes` (1 MiB), `DefaultEvalTimeoutMs` (5000), `MaxEvalTimeoutMs` (30000).
- `Workspaces/WorkspaceEndpoints.cs` (internal static):
  - `AddWorkspaceStore()`: TryAddSingleton factory. When `Workspace:Root` is configured (read from the IConfiguration in the service provider) it uses FileSystemWorkspaceStore; otherwise InMemoryWorkspaceStore and logs a warning.
  - `MapWorkspaceApi()` group `/api/v1/workspaces`:
    - GET list returns `[{id,name}]`
    - GET `/{id}/files` returns `[{path, etag}]`
    - GET file returns text/plain with an ETag header, or 404
    - PUT validates the path before reading the body; 413 when too large; 201 Created or 200 with ETag header and `{path, etag}`; 412 on mismatch
    - DELETE returns 200 `{path}`, 404 or 412
  - `Guard` catches ArgumentException and returns 400 `opanet_invalid_path`. Route values are decoded with `Uri.UnescapeDataString`, because `%2F` stays encoded in the routing value.
- `Eval/EvalRequest.cs` (namespace `OpaNet.Rego.Designer.Eval`): internal record parsed from JSON, plus `EvalRequestException(code, message)`.
  - `query` is required and non-empty.
  - `modules` is an array of `{path, text}`; duplicates give 400.
  - `data` must be an object; it is cloned into a JsonDocument (the record is IDisposable).
  - `input` uses `RegoValue.FromJson` when present.
  - `regoVersion`: 1 or 2; any other number gives `opanet_invalid_rego_version`; a non-number gives invalid_request.
  - `trace`: off, notes or full.
  - `timeoutMs`: positive integer.
- `Eval/EvalEngineCustomization.cs`: public `record EvalEngineCustomization(Action<RegoEngineBuilder> Configure)`, a DI seam applied after the designer profile (used by tests for the blocking builtin).
- `Eval/EvalEndpoints.cs` (internal static):
  - `AddEvalApi()` binds the options section and does `TryAddSingleton(TimeProvider.System)`. `MapEvalApi()` maps `POST /api/v1/eval`.
  - `CreateBuilder(version, options)` removes `http.send`, `net.lookup_ip_addr` and `opa.runtime` via ConfigureBuiltins unless AllowNetworkBuiltins is set.
  - Handler flow:
    1. Read the body (413).
    2. Parse (400).
    3. Collect workspace `.rego` files and overlay the request modules (paths normalized when valid). A WorkspacePathException gives 400.
    4. Build the engine (designer profile, then customizations, then AddModule/AddData) and Prepare. A RegoCompileException gives 422 `{errors:[{code,message,severity,location?}]}`.
    5. Create `new CancellationTokenSource(timeout, time)` linked with RequestAborted; the timeout is clamped to the max.
    6. Evaluate with `EvalOptions{Trace, Metrics=true}`. A cancel gives 408 `{code:"eval_cancel_error", message}`. Any other RegoEvalException gives 200 `{results:[], error, durationMs}`.
    7. Success gives 200 `{results, bindings?, trace?, traceTruncated?, metrics{evalMs, ruleEvaluations, builtinCalls, cacheHits}, durationMs}`.
  - `results[i]` is the value of the single expression, or an array when there are several expressions. Trace event: `{op (lowercase), queryId, parentId, node, location?, locals, message?}`.
  - Private `JsonBody : IResult` writes the body with Utf8JsonWriter.

Not done yet:
- [ ] Wire `Program.cs`: `builder.Services.AddWorkspaceStore(); builder.Services.AddEvalApi();`, then `app.MapWorkspaceApi(); app.MapEvalApi();` before `MapFallbackToFile`. Needs `using OpaNet.Rego.Designer.Eval;`. Update the class doc comment.
- [ ] Build and fix compile errors. Possible issues:
  - the `RegoNull` cref in EvalRequest docs (check the type name)
  - analyzer/StyleCop warnings (static vs instance member ordering in FileSystemWorkspaceStore; `this.` qualifier)
  - `Convert.ToHexStringLower` (exists in .NET 9+)
  - `BindConfiguration` availability
  - the namespace of `TraceLevel`/`EvalOptions` (`OpaNet.Rego`)
- [ ] Extend `DesignerHostFactory` with an optional settings dictionary (e.g. a `settings` ctor param applied via `builder.UseSetting(key, value)`) so tests can set `Workspace:Root`. Keep existing named-arg callers compiling.
- [ ] Write tests in `tests/OpaNet.Designer.Host.Tests` (new `EvalApiTests.cs`, `WorkspaceApiTests.cs`), then run them.
- [ ] Write `.forge/iter-notes.md` and the final summary, then `DONE`.
</work_done>

<technical_details>
- Custom builtins need declarations in the capabilities, otherwise compilation fails with "undefined function". For the timeout test, use an `EvalEngineCustomization`: `b => b.WithCapabilities(caps).ConfigureBuiltins(r => r.Add(blockingBuiltin))`. Build `caps` with `Capabilities.Load` of JSON shaped like `{builtins:[{name:"test.block", decl:{type:"function", args:[], result:{type:"boolean"}}}], features: Capabilities.Opa_1_23_0.Features (or CapabilityFeatures.All), future_keywords: ...}` (pattern from tests/OpaNet.Runtime.Tests/LogicalOperatorsAndTraceTests.cs:236-247).
  - Policy: `package t\n\nallow if test.block()`; query `data.t.allow`.
  - The builtin sets an "entered" signal, then `ctx.CancellationToken.WaitHandle.WaitOne(); ThrowIfCancellationRequested();`.
  - Test flow: start PostAsync without awaiting, wait until entered, `fakeTime.Advance(100ms)`, await, expect 408 `eval_cancel_error`.
  - Register FakeTimeProvider via `ConfigureTestServices(s => s.AddSingleton<TimeProvider>(fake))`.
  - Do NOT use `EvalOptions.Timeout`, because it uses the real clock.
- `IBuiltinImplementation { string Name; RegoValue? Invoke(BuiltinContext, ReadOnlySpan<RegoValue>) }`. The registry builder throws ArgumentException on a duplicate `Add`; `Remove(name)` is safe when the builtin is absent. `http.send`, `net.lookup_ip_addr`, `opa.runtime` and `time.now_ns` are not implemented yet (NetBuiltins registers nothing), so the profile removal is currently a no-op but correct.
- The evaluator converts an OperationCanceledException from a builtin into RegoEvalException `eval_cancel_error`. `PreparedQuery.EvaluateAsync` runs on a LongRunning task.
- Slot test: a module with `__slot_3__` (e.g. `package authz\n\nallow if input.user.role == __slot_3__`) should produce 422 with `rego_unsafe_var_error`.
- Eval success test: modules `[{path:"authz.rego", text:"package authz\n\nallow if input.user.admin == true"}]` (or similar), input `{"user":{"admin":true}}`, `trace:"full"`; expect results[0] == true and a non-empty trace.
- A15b etag test: Workspace:Root = TempDirFixture path. PUT without If-Match gives 201 (E1); PUT with If-Match E1 and new content gives 200 (E2); PUT with If-Match E1 gives 412; the disk file under `<root>/w/authz.rego` keeps the second content.
- Path test: `PUT /api/v1/workspaces/w/files/..%2Fescape.rego` gives 400 `opanet_invalid_path`, and no `escape.rego` is created in the root's parent or root. Optionally also test a junction/symlink (`Directory.CreateSymbolicLink`; on Windows a junction may need `mklink /J`).
- e2e spec says DELETE returns 200 (implemented). The spec's mismatch PUT returns 412 with body code `opanet_etag_mismatch`.
- Content-based etags have an ABA possibility, which is accepted. ETag values are stored quoted so the header and the JSON list match exactly.
- E2E Reqnroll features/steps live in `tests/Features` and `tests/Steps` (E2E workstreams). This impl workstream puts tests in `OpaNet.Designer.Host.Tests` only.
- Code style: `this.` qualifier, using directives inside the namespace, file header comment, net10.0 only, central package management.
- Open-question candidates for the summary:
  - The `results` JSON shape (values vs OPA's `{expressions, bindings}`) is not specified in the docs. I chose values plus an optional `bindings`.
  - When `Workspace:Root` is unset the host falls back to InMemory.
- Policy flags to note in the summary: CI files untouched; no security/auth paths, although the path-confinement code is security-relevant, so name it for human review per rule 2; no migrations; keep the diff under about 800 lines (it is already sizable; the tests must stay compact).
</technical_details>

<important_files>
- `src/OpaNet.Designer.Host/Program.cs`
  - Host entry point. Still needs DI and endpoint wiring for the new APIs (Main around lines 33-48).
- `src/OpaNet.Designer.Host/Eval/EvalEndpoints.cs`
  - Core eval handler and outcome mapping (new).
- `src/OpaNet.Designer.Host/Eval/EvalRequest.cs`
  - Request parsing and validation (new).
- `src/OpaNet.Designer.Host/Eval/EvalEngineCustomization.cs`
  - Test seam for builtins and capabilities (new).
- `src/OpaNet.Designer.Host/Workspaces/*.cs`
  - IWorkspaceStore, WorkspacePaths/ETags, InMemory and FileSystem stores, WorkspaceEndpoints (all new). The confinement logic is in FileSystemWorkspaceStore `Confine()`.
- `src/OpaNet.Designer.Host/ApiResults.cs`, `DesignerOptions.cs`
  - Shared helpers and config (new).
- `tests/OpaNet.Designer.Host.Tests/DesignerHostFactory.cs`
  - Needs a settings/configuration parameter for `Workspace:Root`.
- `tests/OpaNet.TestFixtures/TempDirFixture.cs`
  - `Path`, `Combine`, `WriteFile`; used for the FS tests.
- `Directory.Packages.props`, `tests/OpaNet.Designer.Host.Tests/OpaNet.Designer.Host.Tests.csproj`
  - Package additions.
- Docs:
  - `docs/stories/harness-PORT-OPA-TO-.NET/implementation-plan.md` lines 576-596
  - `tech-spec.md` lines 508-595
  - `e2e-scenarios.md` lines 1215-1275
</important_files>

<next_steps>
1. Edit Program.cs to wire `AddWorkspaceStore`/`AddEvalApi` and `MapWorkspaceApi`/`MapEvalApi` (before the fallback).
2. Run `dotnet build OpaNet.sln --nologo --verbosity minimal` (a restore is needed for the new package) and fix errors and warnings.
3. Add a settings parameter to DesignerHostFactory (`IReadOnlyDictionary<string, string?>? settings = null`, applied via `builder.UseSetting`).
4. Write tests:
   - eval success with trace
   - slots give 422 `rego_unsafe_var_error`
   - timeout gives 408 using FakeTimeProvider and `test.block`
   - A15b etag on real files
   - path confinement `..%2Fescape.rego`
   - optionally: 400 invalid_request/bad JSON, 413 body too large, an eval-time error giving 200 `{error}` (two conflicting complete rules, e.g. `p := 1` and `p := 2` give `eval_conflict_error`), a network builtin being undefined (422), a DELETE round trip.
5. Run `dotnet test tests/OpaNet.Designer.Host.Tests/OpaNet.Designer.Host.Tests.csproj` and make sure the existing LspBridge and HostEndpoint tests still pass. Then run the full `dotnet build` from the worktree root.
6. Write `.forge/iter-notes.md` (files touched, decisions, open questions, remaining work).
7. Final reply:
   - a Change Summary with commands and results
   - name the security-relevant path-confinement files for human review
   - an open-questions JSON block (results shape; InMemory fallback when no root)
   - then `DONE`.
</next_steps>