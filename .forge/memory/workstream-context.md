# Forge workstream memory

Concise context required to move the next iteration forward. Do not treat this as a transcript; raw prompts, full logs, and full file contents are intentionally omitted.

- Work item: `ws-harness-port-opa-to-.net-phase-designer-host-stage-workspace-store-and-eval-api`
- Generated UTC: 2026-12-05T14:01:47.7046646+00:00

## Current workstream
- Work item title: Workspace Store and Eval API
- State/execution: `active` / `live`; pair attempt 1; trial 1; points 13
- Work item plan anchor: `phase-designer-host/stage-workspace-store-and-eval-api`
- Workstream: Workspace Store and Eval API
- Status/category: `active` / `impl`
- Branch/base: `ws/harness-PORT-OPA-TO-.NET/phase-designer-host-stage-workspace-store-and-eval-api` -> `main`
- Workstream plan anchor: `phase-designer-host/stage-workspace-store-and-eval-api`
- Summary: Workspace Store and Eval API (5 steps)

## Story and plan context
- Story: `harness:PORT-OPA-TO-.NET` — port opa to .net
- Spawn phase/base: `implement` / `main`

## Dependency context
- Block Edit Planner — E2E — status `complete`, branch `ws/harness-PORT-OPA-TO-.NET/phase-language-server-stage-block-edit-planner-e2e`
- Block Projection — E2E — status `complete`, branch `ws/harness-PORT-OPA-TO-.NET/phase-language-server-stage-block-projection-e2e`
- Builtin Plugin Packages — E2E — status `complete`, branch `ws/harness-PORT-OPA-TO-.NET/phase-runtime-and-facade-stage-builtin-plugin-packages-e2e`
- Conformance Burn Down — E2E — status `complete`, branch `ws/harness-PORT-OPA-TO-.NET/phase-runtime-and-facade-stage-conformance-burn-down-e2e`
- Evaluator Core — E2E — status `complete`, branch `ws/harness-PORT-OPA-TO-.NET/phase-runtime-and-facade-stage-evaluator-core-e2e`
- Host Endpoints and LSP Bridge — E2E — status `complete`, branch `ws/harness-PORT-OPA-TO-.NET/phase-designer-host-stage-host-endpoints-and-lsp-bridge-e2e`
- IntelliSense Features — E2E — status `complete`, branch `ws/harness-PORT-OPA-TO-.NET/phase-language-server-stage-intellisense-features-e2e`
- Logical Operators and Tracing — E2E — status `complete`, branch `ws/harness-PORT-OPA-TO-.NET/phase-runtime-and-facade-stage-logical-operators-and-tracing-e2e`
- LSP Session and Diagnostics — E2E — status `complete`, branch `ws/harness-PORT-OPA-TO-.NET/phase-language-server-stage-lsp-session-and-diagnostics-e2e`
- Public Facade API — E2E — status `complete`, branch `ws/harness-PORT-OPA-TO-.NET/phase-runtime-and-facade-stage-public-facade-api-e2e`
- Skeleton Builtins — E2E — status `complete`, branch `ws/harness-PORT-OPA-TO-.NET/phase-runtime-and-facade-stage-skeleton-builtins-e2e`

## Iteration summaries and evaluator feedback
### Iteration 1 — verdict `iterate`, score 82, pair 1
- Commit: `e66a514108ad` forge[YG2] iter 1: ws-harness-port-opa-to-.net-phase-designer-host-stage-workspace-store-and-eval-api
- Files changed: 24 (added 12, modified 5, deleted 7)
- Generator summary:
  igner.Host.Tests.csproj`: Passed 28, Failed 0, Skipped 0.
  
  **Notes**
  - **Restore**: nuget.org is disabled in this machine's NuGet settings, so restore couldn't find the new package. I restored that test project once with `--source https://api.nuget.org/v3/index.json`, which only fills the local package cache. The repo's `NuGet.config` is unchanged.
  - **Security review (rule 2)**: the path-confinement code needs a person to review it: `Workspaces/WorkspacePaths.cs`, `Workspaces/FileSystemWorkspaceStore.cs` (`Confine`) and `Workspaces/WorkspaceEndpoints.cs`.
  - **Unchanged**: no CI files or database migrations were touched.
  - **Diff size (rule 5)**: the diff is about 1,830 lines, well over the roughly 800-line guideline. I've raised this as a question below.
  
  ```json open-questions
  { "openQuestions": [
    { "id": "diff-size-split", "text": "The Stage 7.2 diff is ~1,830 lines (over the ~800 guideline). How should it be reviewed?", "type": "choice",
      "choices": ["Accept as one reviewable change", "Split into two iterations: workspace store + endpoints first, eval API second"],
      "explanation": "Policy rule 5 asks for diffs under about 800 changed lines. This stage adds two new featu
  ...(truncated)
- Evaluator feedback:
  Improvements this iteration:
  - Independently read all 16 changed files and the complete story attachment; implementation is substantive, not scaffolding.
  - Workspace CRUD, real-file stale ETags, traversal rejection, link rejection, unsaved overlays, traced evaluation, policy-error mapping and FakeTimeProvider cancellation have working coverage.
  - `dotnet build tests\OpaNet.Designer.Host.Tests\OpaNet.Designer.Host.Tests.csproj --no-restore --verbosity quiet` passed with zero warnings/errors. `dotnet test tests\OpaNet.Designer.Host.Tests\OpaNet.Designer.Host.Tests.csproj --no-build --no-restore --verbosity minimal` passed all 28 tests, with none skipped.
  - No generator narrative or prior `[x] FIXED` claims were supplied, so none could be independently verified. Tracked files remained unchanged during review.
  
  Still needs improvement:
  - [ ] 1. Fix inconsistent JSON depth handling in src/OpaNet.Designer.Host/Eval/EvalRequest.cs:43,72. The outer parser accepts depth 1000, but reparsing data uses the default depth 64 outside the JsonException handler. A runtime POST with query `true` and a 70-level nested data object returned an empty HTTP 500, with JsonReaderException at line 72. Preserve the accepted depth or deliberately reject excess depth with 400 opanet_invalid_request; add an API regression test.
  - [ ] 2. Enforce remaining-slot rejection in src/OpaNet.Designer.Host/Eval/EvalEndpoints.cs:134 and tests/OpaNet.Designer.Host.Tests/EvalApiTests.cs. A runtime request containing `package p\nx := __slot_3__ if { __slot_3__ := 1 }` returned 200 with results [1]. architecture.md:358
  ...(truncated)

## Open questions and operator answers
- Q: The Stage 7.2 diff is ~1,830 lines (over the ~800 guideline). How should it be reviewed?
  A: UNANSWERED
- Q: What shape should each entry of `results` in the eval response have?
  A: UNANSWERED
- Q: When Workspace:Root is not configured, what should the host do?
  A: UNANSWERED

## Prompt audit pointers
- Iter 1 generator attempt 1: iteration_prompt id 4840, 24210 chars, model `claude-opus-5.5`.
- Iter 1 evaluator attempt 1: iteration_prompt id 4842, 19381 chars, model `gpt-6.1-sol`.
- Iter 2 generator attempt 1: iteration_prompt id 4844, 34052 chars, model `claude-opus-5.5`.
- Iter 2 evaluator attempt 1: iteration_prompt id 4846, 19429 chars, model `gpt-6.1-sol`.

## Agent working notes
### Iteration 2

# Iteration 2 notes — evaluator items 1-3

## Files touched
- src/OpaNet.Designer.Host/Eval/EvalRequest.cs: `MaxJsonDepth = 256` shared by the outer parse and the `data` reparse (deeper -> 400 opanet_invalid_request, never 500); `CanonicalModulePath` (moved from EvalEndpoints.NormalizeModulePath); duplicate check on canonical paths.
- src/OpaNet.Designer.Host/Eval/EvalEndpoints.cs: overlays use canonical paths; SlotGuard before compile; 422 merges compile errors + slot errors (deduped by file/row/col); `CompileErrors` helper.
- src/OpaNet.Designer.Host/Eval/SlotGuard.cs (new): lexes every module + the query; IdentifierToken matching `^__slot_[0-9]+__$` -> rego_unsafe_var_error "var __slot_n__ is unsafe" (same message as the compiler so the LSP relabel regex still matches).
- tests/OpaNet.Designer.Host.Tests/EvalApiTests.cs: bound-slot 422 (2 rows), slot text in string/comment -> 200, duplicate `p.rego`/`./p.rego` -> 400, `./lib\p.rego` overlays saved `lib/p.rego`, depth 70/254 -> 200 and 266 -> 400.

## Decisions
- Lowered depth from 1000 to 256 deliberately, as one constant, so the reparse can never throw.
- The slot check is lexer-based, so strings and comments are excluded for free; it runs even when compilation succeeds.

## Dead ends
- Test policy `y := __slot_3__; ...; __slot_3__ := 1` is itself invalid (rego_compile_error "referenced above"); replaced with `some __slot_1__ in [1,2]`.

## Left
- Operator answers to the 3 open questions from iter 1; a human review of the security-relevant files. Nothing running.

### Iteration 1

# Iteration 1 notes — Stage 7.2 Workspace Store and Eval API

## Files touched
- src/OpaNet.Designer.Host/Program.cs: wires AddWorkspaceStore/AddEvalApi + MapWorkspaceApi/MapEvalApi (before SPA fallback).
- src/OpaNet.Designer.Host/Workspaces/{IWorkspaceStore,WorkspacePaths,InMemoryWorkspaceStore,FileSystemWorkspaceStore,WorkspaceEndpoints}.cs (new) — SECURITY-RELEVANT: path confinement in WorkspacePaths + FileSystemWorkspaceStore.Confine.
- src/OpaNet.Designer.Host/Eval/{EvalRequest,EvalEndpoints,EvalEngineCustomization}.cs (new).
- src/OpaNet.Designer.Host/{ApiResults,DesignerOptions}.cs (new).
- Directory.Packages.props + Designer.Host.Tests.csproj: Microsoft.Extensions.TimeProvider.Testing 10.0.0.
- tests/OpaNet.Designer.Host.Tests/DesignerHostFactory.cs: optional `settings` dictionary (in-memory config).
- tests/OpaNet.Designer.Host.Tests/{EvalApiTests,WorkspaceApiTests}.cs (new): all 5 brief scenarios + 400/413/200-error/net-profile/list+delete/junction.

## Decisions
- Designer profile (network builtin removal) applied AFTER EvalEngineCustomization so a customization can't re-enable http.send.
- Workspace:Root unset -> InMemoryWorkspaceStore (warning logged).
- results[i] = expression value (array when multi-expression); optional `bindings`.
- Etag = quoted 16-byte SHA-256 prefix of content; strong compare; DELETE -> 200.
- Timeout: CancellationTokenSource(timeout, TimeProvider) linked to Req
...(truncated)
