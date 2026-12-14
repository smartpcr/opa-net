# Stage 8.1 closing records (D-51 (e), D-55 (a), (b))

Drafted by Stage 8.1's agent from read-only `git` and `gh` after #221 merged (D-55 (b)). #224, Stage 8.1's impl PR, merged with Forge's generated summary as its description, so its draft was not published; this draft is rebuilt from the history by the same procedure, not copied from it. Each closure stands under its `closedIn` by the operator's answer B to `harness-closure-recovery` (D-51 (a)); none is new and none is reversed. `gateDurations[]` is each leg's `OpaNet.Acceptance.MsTest` TRX `TestRun/Times` finish minus start, from the `test-results-<os>-<configuration>` artifacts downloaded with read-only `gh run download` and kept under `durations/`.

pendingByStage{} (`suiterun ledger report` on this head, shared by all seven records): {stage-pg-04: 4, stage-pg-05: 4, stage-pg-06: 6, stage-pg-07: 4, stage-pg-08: 4, stage-pg-09: 3, stage-pg-10: 10, stage-pg-11: 4, stage-pg-12: 11, stage-pg-13: 3, stage-pg-14: 7, stage-pg-17: 15, stage-pg-18: 14, stage-pg-19: 21, stage-pg-20: 14, stage-pg-21: 17, stage-pg-22: 1, stage-pg-25: 0, stage-pg-28: 0, stage-pg-29: 0, stage-pg-32: 0, stage-pg-37: 3, stage-pg-40: 3}

## Records

### Record: stage-h0, #103

- stage: `stage-h0`
- closedIn: `pr-103`
- headSha: `a1327a4684ab8d7fa37ed6c2b82202f13b7c318e`
- gateRuns[]: run 48234366157 (`pull_request`, attempt 1, `failure`): build-and-test (ubuntu-latest, Debug) `cancelled` at Check the acceptance TRX files; build-and-test (ubuntu-latest, Release) `failure` at Test; build-and-test (windows-latest, Debug) `cancelled` at Check the acceptance TRX files; build-and-test (windows-latest, Release) `cancelled` at Check the acceptance TRX files; e2e none
- acceptanceProcessRun: unavailable (run 48234366157 has no acceptance-process job)
- casesActivated[]: none (H0 activated no case)
- pendingByStage{}: the shared table above
- movedCases[]: none (no HC-23 move out of this stage)
- productDefects[]: none
- baselineCapture[]: none (no baseline move in this stage)
- gateDurations[]: ubuntu-latest/Debug 1.271 s; ubuntu-latest/Release 1.346 s; windows-latest/Debug 1.084 s; windows-latest/Release 1.301 s
- budgetOverrun: none, no measured leg over 600 s
- mergeCommit: `ae4dce47ca3b32425a6cbfe22f2d5c3540d93943`
- pushRun: run 48235878995 (`push`, `failure`): build-and-test (ubuntu-latest, Debug) `cancelled` at Check the acceptance TRX files; build-and-test (ubuntu-latest, Release) `cancelled` at Check the acceptance TRX files; build-and-test (windows-latest, Debug) `cancelled`; build-and-test (windows-latest, Release) `failure` at Restore dependencies; e2e none
- exceptionNote: retrospective record under answer B (D-51 (a), D-55 (a)); triggering runs 48234366157 and 48235878995; drafted after #221 merged
- mainGateRun: `eeceee920ac638dfd6fcb03d884102f5ff99ab14` (#221's merge), push run 49263806213 `success`

### Record: stage-h1, #118

- stage: `stage-h1`
- closedIn: `pr-118`
- headSha: `b61b55ac40f216471e3ffcd08333e6e5632306ac`
- gateRuns[]: run 48451105963 (`pull_request`, attempt 1, `failure`): build-and-test (ubuntu-latest, Debug) `cancelled` at Verify acceptance run identity; build-and-test (ubuntu-latest, Release) `cancelled`; build-and-test (windows-latest, Debug) `cancelled`; build-and-test (windows-latest, Release) `failure` at Restore dependencies; e2e none
- acceptanceProcessRun: unavailable (run 48451105963 has no acceptance-process job)
- casesActivated[]: 30 cases, catalog ids BLT-039, BLT-041, CMP-001, CMP-003, CMP-007, EVA-001, EVA-003, EVA-009, EVA-021, EVA-027, PAR-002, PAR-010, POL-006, POL-007, POL-008, POL-012, POL-013, REGO-037, SDK-001, SDK-002, SDK-003, SDK-004, SDK-006, SDK-014, SDK-020, STO-001, STO-003, STO-004, STO-006, STO-010
- pendingByStage{}: the shared table above
- movedCases[]: SEC-027, CMP-014, EVA-007
- productDefects[]: SEC-027 (PG-17): `engine.build` `services.timeProvider`/`autoAdvanceMs`: no `TimeProvider` seam on the facade (D-17 (d)). / CMP-014 (PG-06): The policy calls `glob.match`, which the product does not implement yet. / EVA-007 (PG-14): The conflict error lacks upstream's value listing (`1 at x.rego:3`, `opa` 1.23.0 `topdown/conflicts.go`).
- baselineCapture[]: none (no baseline move in this stage)
- gateDurations[]: ubuntu-latest/Debug unavailable (cancelled during Test; its artifact has no OpaNet.Acceptance.MsTest TRX); ubuntu-latest/Release unavailable (cancelled during Build; the run has no test-results artifact for this leg); windows-latest/Debug unavailable (cancelled at Restore dependencies; the run has no test-results artifact for this leg); windows-latest/Release unavailable (failed at Restore dependencies (NU1301); the run has no test-results artifact for this leg)
- budgetOverrun: none, no measured leg over 600 s
- mergeCommit: `c938e64d8a58609d85459a134ff0d48ef73e720a`
- pushRun: run 48453265257 (`push`, `failure`): build-and-test (ubuntu-latest, Debug) `cancelled` at Verify acceptance run identity; build-and-test (ubuntu-latest, Release) `cancelled` at Verify acceptance run identity; build-and-test (windows-latest, Debug) `cancelled`; build-and-test (windows-latest, Release) `failure` at Restore dependencies; e2e none
- exceptionNote: retrospective record under answer B (D-51 (a), D-55 (a)); triggering runs 48451105963 and 48453265257; drafted after #221 merged
- mainGateRun: `eeceee920ac638dfd6fcb03d884102f5ff99ab14` (#221's merge), push run 49263806213 `success`

### Record: stage-h2, #183

- stage: `stage-h2`
- closedIn: `pr-183`
- headSha: `958b748681fab348522bc46632bcd008e5c3ca6c`
- gateRuns[]: run 48945015684 (`pull_request`, attempt 1, `failure`): build-and-test (ubuntu-latest, Debug) `success`; build-and-test (ubuntu-latest, Release) `success`; build-and-test (windows-latest, Debug) `success`; build-and-test (windows-latest, Release) `success`; e2e (ubuntu-latest, Debug) `cancelled`; e2e (ubuntu-latest, Release) `cancelled`; e2e (windows-latest, Debug) `failure` at Test E2E suite; e2e (windows-latest, Release) `cancelled`
- acceptanceProcessRun: unavailable (run 48945015684 has no acceptance-process job)
- casesActivated[]: 54 cases, catalog ids BLT-001, BLT-002, BLT-003, BLT-004, BLT-005, BLT-006, BLT-007, BLT-008, BLT-009, BLT-012, BLT-013, BLT-014, CMP-008, CMP-009, EVA-002, EVA-004, EVA-006, EVA-013, EVA-014, PAR-004, PAR-005, PAR-006, PAR-008, POL-014, REGO-001, REGO-004, REGO-005, REGO-006, REGO-007, REGO-008, REGO-009, REGO-010, REGO-011, REGO-013, REGO-014, REGO-015, REGO-016, REGO-017, REGO-018, REGO-019, REGO-020, REGO-021, REGO-022, REGO-024, REGO-025, REGO-027, REGO-029, REGO-030, REGO-031, REGO-032, REGO-033, REGO-034, REGO-036, REGO-039 (re-activated within #183 after it reopened `stage-h2`: `ef03cae` reopened, `6e3a18f` activated; merge `e700089` changed no switch tag)
- pendingByStage{}: the shared table above
- movedCases[]: BLT-016, REGO-026, REGO-023, CMP-020
- productDefects[]: BLT-016 (PG-04): Corpus `base64builtins/test-base64builtins-0935` calls `base64.is_valid`, which the product does not implement yet. / REGO-026 (PG-07): Corpus `functionerrors` `undefined builtin result` calls `units.parse_bytes`, which the product does not implement yet. / REGO-023 (PG-14): The evaluator does not consult the rule index: 100 `input.method == <M_i>` rules trace `matched 100 rules`, `opa` 1.23.0 `matched 1 rule`. Tracked as 4.6-FU-6 in PG-14's scope; TD-indexing (equality, or) is Partial until it closes. / CMP-020 (PG-21): Template strings are rejected at compile time with OpaNet's text, not by the parser against the capabilities (D-29 (c)).
- baselineCapture[]: H2-conformance-core, `testdata/harness-baselines/conformance`, captured at `ce53edaa8c31c18ff2df11900d122f6c014e790b`; reproducedBy: <!-- baseline-replay:begin -->pending-review<!-- baseline-replay:end --> (Forge's review crew runs `pwsh scripts/replay-baseline-capture.ps1 -Directory testdata/harness-baselines/conformance -PreMoveCommit 59a3253e5739dcf395182d6b4f1ae687a73daf44`, D-51 (g))
- gateDurations[]: ubuntu-latest/Debug 43.78 s; ubuntu-latest/Release 32.553 s; windows-latest/Debug 36.383 s; windows-latest/Release 22.701 s
- budgetOverrun: none, no measured leg over 600 s
- mergeCommit: `e700089d8099eb6b3b56534eed035cd1a2907e35`
- pushRun: run 48945019748 (`push`, `failure`): build-and-test (ubuntu-latest, Debug) `success`; build-and-test (ubuntu-latest, Release) `success`; build-and-test (windows-latest, Debug) `success`; build-and-test (windows-latest, Release) `success`; e2e (ubuntu-latest, Debug) `cancelled`; e2e (ubuntu-latest, Release) `failure` at Test E2E suite; e2e (windows-latest, Debug) `cancelled`; e2e (windows-latest, Release) `cancelled`
- earlierClosures: #167 (push run 48886723478 `failure`, D-35) and #170 (push run 48911587825 `failure`, D-37)
- exceptionNote: retrospective record under answer B (D-51 (a), D-55 (a)); triggering runs 48945015684 and 48945019748; drafted after #221 merged
- mainGateRun: `eeceee920ac638dfd6fcb03d884102f5ff99ab14` (#221's merge), push run 49263806213 `success`

### Record: stage-h3, #175

- stage: `stage-h3`
- closedIn: `pr-175`
- headSha: `7e4e634e7f39f4602d60e5084413b051b167518c`
- gateRuns[]: run 48933246428 (`pull_request`, attempt 1, `failure`): build-and-test (ubuntu-latest, Debug) `success`; build-and-test (ubuntu-latest, Release) `success`; build-and-test (windows-latest, Debug) `success`; build-and-test (windows-latest, Release) `success`; e2e (ubuntu-latest, Debug) `failure` at Test E2E suite; e2e (ubuntu-latest, Release) `cancelled`; e2e (windows-latest, Debug) `cancelled`; e2e (windows-latest, Release) `cancelled`
- acceptanceProcessRun: unavailable (run 48933246428 has no acceptance-process job)
- casesActivated[]: 36 cases, catalog ids BND-001, BND-003, BND-004, BND-005, BND-007, BND-008, BND-012, BND-033, CLI-003, CLI-005, CLI-006, CLI-007, CLI-010, CLI-014, CLI-018, CLI-021, CLI-022, CMP-002, CMP-004, CMP-010, CMP-012, CPT-008, CPT-009, DAT-017, DEP-010, DEP-017, EVA-008, EVA-012, FUZ-005, HA-007, PAR-001, PAR-009, PAR-014, REGO-002, REGO-038, SEC-022
- pendingByStage{}: the shared table above
- movedCases[]: BND-010, CMP-006, REGO-003, CMP-024, OBS-019, EVA-005, EVA-010
- productDefects[]: BND-010 (PG-21): The split remainder runs `opanet build --revision`, which the CLI does not have yet (D-23 (a)). / CMP-006 (PG-20): `check --format json` has no structured type-error details, which `opa` 1.23.0 writes for each argument type error (D-29 (b5)). / REGO-003 (PG-04): 98 corpus `strings` cases call `strings.any_prefix_match`, `strings.any_suffix_match`, `strings.count`, `strings.replace_n` or `strings.split_n`, which the product does not implement yet. / CMP-024 (PG-17): The split remainder builds with `engine.build` `disableIndexing`, which the facade does not offer yet. / OBS-019 (PG-18): The split remainder compares `opanet eval --explain` with the `opa` goldens; the CLI has no `--explain`/`--var-values` (PAR-CLI-03). / EVA-005 (PG-18): `opa` 1.23.0 `eval` exits 2 on a compile error (`v2-unsafe-wildcard`); `opanet eval` exits 1 (PO-4). / EVA-010 (PG-18): `opa` 1.23.0 `eval -i` of malformed input exits 2 with `unable to parse input: yaml: ...`; `opanet` exits 1 with its own text (PO-4; the catalog names PG-33, which has no ledger stage).
- baselineCapture[]: none (no baseline move in this stage)
- gateDurations[]: ubuntu-latest/Debug 27.739 s; ubuntu-latest/Release 28.925 s; windows-latest/Debug 22.715 s; windows-latest/Release 23.979 s
- budgetOverrun: none, no measured leg over 600 s
- mergeCommit: `b06228cca95ef5a25e42af8da9f55c7dc4efc9cc`
- pushRun: run 48933393069 (`push`, `failure`): build-and-test (ubuntu-latest, Debug) `success`; build-and-test (ubuntu-latest, Release) `success`; build-and-test (windows-latest, Debug) `success`; build-and-test (windows-latest, Release) `success`; e2e (ubuntu-latest, Debug) `cancelled`; e2e (ubuntu-latest, Release) `cancelled`; e2e (windows-latest, Debug) `failure` at Test E2E suite; e2e (windows-latest, Release) `cancelled`
- exceptionNote: retrospective record under answer B (D-51 (a), D-55 (a)); triggering runs 48933246428 and 48933393069; drafted after #221 merged
- mainGateRun: `eeceee920ac638dfd6fcb03d884102f5ff99ab14` (#221's merge), push run 49263806213 `success`

### Record: stage-h4, #206

- stage: `stage-h4`
- closedIn: `pr-206`
- headSha: `0c20ffbd60373e3757922c50377cf4e903ba1113`
- gateRuns[]: run 49026478511 (`pull_request`, attempt 1, `failure`): build-and-test (ubuntu-latest, Debug) `success`; build-and-test (ubuntu-latest, Release) `success`; build-and-test (windows-latest, Debug) `success`; build-and-test (windows-latest, Release) `success`; e2e (ubuntu-latest, Debug) `failure` at Test E2E suite; e2e (ubuntu-latest, Release) `cancelled`; e2e (windows-latest, Debug) `cancelled`; e2e (windows-latest, Release) `cancelled`
- acceptanceProcessRun: run 49026478511: acceptance-process (ubuntu-latest) `success`; acceptance-process (windows-latest) `success`
- casesActivated[]: 42 cases, catalog ids BND-011, BND-032, CON-001, CON-002, CON-005, CON-006, CON-007, CON-011, CON-012, CON-014, EVA-011, EVA-019, EVA-020, EVA-022, EVA-029, HA-010, HA-011, HA-012, PAR-007, POL-001, POL-002, POL-004, POL-005, POL-010, POL-011, REL-024, SDK-007, SDK-008, SDK-009, SDK-010, SDK-015, SDK-017, SDK-018, SDK-019, SEC-009, SEC-021, SEC-023, SEC-024, SEC-028, STO-005, STO-007, STO-011
- pendingByStage{}: the shared table above
- movedCases[]: OBS-008, EVA-030, CPT-018, DEP-016, PLG-017
- productDefects[]: OBS-008 (PG-17): `engine.build` `services.timeProvider`: no `TimeProvider` seam on the facade (D-17 (d)), as SEC-027. / EVA-030 (PG-18): `opa` 1.23.0 `eval` exits 2 on `v2-unsafe-wildcard`'s compile error; `opanet eval` exits 1 (PO-4), as EVA-005. / CPT-018 (PG-18): `opanet eval --format json` writes a non-BMP character as a `\uD83D\uDE00` surrogate pair; `opa` 1.23.0 writes it as UTF-8 (`strings.json` golden, PO-4). / DEP-016 (PG-18): The remainder runs `opanet eval -b r2.tar.gz -I` (input on stdin); the CLI has no `-I/--stdin-input` (CLI-eval-inputs (rest), PAR-CLI-01). / PLG-017 (PG-20): The setup runs `opanet capabilities --current`; the CLI has no `capabilities` command (CLI-capabilities, CLI-012).
- baselineCapture[]: H4-designer-host-factory, `testdata/harness-baselines/designer-host`, captured at `8d316415e380381e2c3afb680371aecfac842ec0`; reproducedBy: kept as #164 recorded it (https://github.com/smartpcr/opa-net/pull/164)
- gateDurations[]: ubuntu-latest/Debug 75.738 s; ubuntu-latest/Release 74.43 s; windows-latest/Debug 91.32 s; windows-latest/Release 57.043 s
- budgetOverrun: none, no measured leg over 600 s
- mergeCommit: `5b8a9782f1aa1f03ec742a083567e030973fcd66`
- pushRun: run 49026762442 (`push`, `failure`): build-and-test (ubuntu-latest, Debug) `success`; build-and-test (ubuntu-latest, Release) `success`; build-and-test (windows-latest, Debug) `success`; build-and-test (windows-latest, Release) `success`; e2e (ubuntu-latest, Debug) `cancelled`; e2e (ubuntu-latest, Release) `failure` at Test E2E suite; e2e (windows-latest, Debug) `cancelled`; e2e (windows-latest, Release) `cancelled`
- exceptionNote: retrospective record under answer B (D-51 (a), D-55 (a)); triggering runs 49026478511 and 49026762442; drafted after #221 merged
- mainGateRun: `eeceee920ac638dfd6fcb03d884102f5ff99ab14` (#221's merge), push run 49263806213 `success`

### Record: stage-h5, #211

- stage: `stage-h5`
- closedIn: `pr-211`
- headSha: `15940cf63d2d2d952b127b787064bae4e529fcb7`
- gateRuns[]: run 49102619591 (`pull_request`, attempt 1, `success`): build-and-test (ubuntu-latest, Debug) `success`; build-and-test (ubuntu-latest, Release) `success`; build-and-test (windows-latest, Debug) `success`; build-and-test (windows-latest, Release) `success`; e2e (ubuntu-latest, Debug) `success`; e2e (ubuntu-latest, Release) `success`; e2e (windows-latest, Debug) `success`; e2e (windows-latest, Release) `success`
- acceptanceProcessRun: run 49102619591: acceptance-process (ubuntu-latest) `success`; acceptance-process (windows-latest) `success`
- casesActivated[]: 13 cases, catalog ids CPT-001, CPT-003, DAT-016, DEP-009, FUZ-001, FUZ-002, FUZ-003, FUZ-004, FUZ-006, FUZ-017, FUZ-018, REGO-035, SDK-016
- pendingByStage{}: the shared table above
- movedCases[]: FUZ-019
- productDefects[]: FUZ-019 (PG-18): The off-gate differential run of 5,000 generated programs found 3,715 mismatches, all compile errors: `opa` 1.23.0 `eval` exits 2 where `opanet eval` exits 1 (PO-4, as EVA-005), and `opanet` writes each `rego_type_error` without the `details` object (`ref`, `have`, `want`) that `opa` writes.
- baselineCapture[]: none (no baseline move in this stage)
- gateDurations[]: ubuntu-latest/Debug 123.691 s; ubuntu-latest/Release 99.071 s; windows-latest/Debug 105.196 s; windows-latest/Release 64.688 s
- budgetOverrun: none, no measured leg over 600 s
- mergeCommit: `8d52603dc62289add0418f3d93f7a0270a79e64c`
- pushRun: run 49102909282 (`push`, `success`): build-and-test (ubuntu-latest, Debug) `success`; build-and-test (ubuntu-latest, Release) `success`; build-and-test (windows-latest, Debug) `success`; build-and-test (windows-latest, Release) `success`; e2e (ubuntu-latest, Debug) `success`; e2e (ubuntu-latest, Release) `success`; e2e (windows-latest, Debug) `success`; e2e (windows-latest, Release) `success`
- exceptionNote: retrospective record under answer B (D-51 (a), D-55 (a)); triggering runs 49102619591 and 49102909282; drafted after #221 merged
- mainGateRun: `eeceee920ac638dfd6fcb03d884102f5ff99ab14` (#221's merge), push run 49263806213 `success`

### Record: stage-h6, #214

- stage: `stage-h6`
- closedIn: `pr-214`
- headSha: `e70c0641b21fb4e8843d0b7d3b6db8bd8bc087c6`
- gateRuns[]: run 49119089882 (`pull_request`, attempt 1, `failure`): build-and-test (ubuntu-latest, Debug) `success`; build-and-test (ubuntu-latest, Release) `success`; build-and-test (windows-latest, Debug) `success`; build-and-test (windows-latest, Release) `success`; e2e (ubuntu-latest, Debug) `failure` at Test E2E suite; e2e (ubuntu-latest, Release) `cancelled`; e2e (windows-latest, Debug) `cancelled`; e2e (windows-latest, Release) `cancelled`
- acceptanceProcessRun: run 49119089882: acceptance-process (ubuntu-latest) `success`; acceptance-process (windows-latest) `success`
- casesActivated[]: 8 cases, catalog ids AUTH-001, AUTH-002, AUTH-004, AUTH-005, AUTH-007, AUTH-011, K8S-001, K8S-002
- pendingByStage{}: the shared table above
- movedCases[]: AUTH-013, AUTH-014
- productDefects[]: AUTH-013 (PG-06): `conformance.run` of the ported upstream authz workload (`v1/test/authz`): its `policy.restauthz` module calls `regex.match`, which the product does not implement yet (`opanet eval`: `rego_type_error` `undefined function regex.match`; `conformance.run` counts each case `unsupported_builtin`). It still copies `testdata/integration/authz`, so PG-06 also needs H6 (7.2). / AUTH-014 (PG-06): The same workload and builtin as AUTH-013, for the `forbid-method` and `allow-10-paths` cases.
- baselineCapture[]: none (no baseline move in this stage)
- gateDurations[]: ubuntu-latest/Debug 70.545 s; ubuntu-latest/Release 77.714 s; windows-latest/Debug 122.246 s; windows-latest/Release 75.559 s
- budgetOverrun: none, no measured leg over 600 s
- mergeCommit: `a7c823635637cebdc57e9c0e5d8bcf8a285dc7d7`
- pushRun: run 49119393331 (`push`, `failure`): build-and-test (ubuntu-latest, Debug) `success`; build-and-test (ubuntu-latest, Release) `success`; build-and-test (windows-latest, Debug) `success`; build-and-test (windows-latest, Release) `success`; e2e (ubuntu-latest, Debug) `failure` at Test E2E suite; e2e (ubuntu-latest, Release) `cancelled`; e2e (windows-latest, Debug) `cancelled`; e2e (windows-latest, Release) `cancelled`
- exceptionNote: retrospective record under answer B (D-51 (a), D-55 (a)); triggering runs 49119089882 and 49119393331; drafted after #221 merged
- mainGateRun: `eeceee920ac638dfd6fcb03d884102f5ff99ab14` (#221's merge), push run 49263806213 `success`

## Recovery: #221

- recovery head: `5a95fbe425f335a742d135b297ab98850be08dc0`
- PR run: 49263655821 (`pull_request`, attempt 2, `success`)
- merge: `eeceee920ac638dfd6fcb03d884102f5ff99ab14`
- push run: 49263806213 `success`
- recovery gateDurations[]: ubuntu-latest/Debug 125.125 s; ubuntu-latest/Release 88.418 s; windows-latest/Debug 104.94 s; windows-latest/Release 70.211 s
- verify-gate-legs: `pwsh scripts/verify-gate-legs.ps1 -HeadSha 5a95fbe425f335a742d135b297ab98850be08dc0 -PullRequest 221 -RunId 49263655821 -RequiredE2ETest 'The environment read check waits in PG-13,The PG-13 owed count in the H3 feature matches the ledger again,Provider closure holds on the H5 candidate'` exit 0: verify-gate-legs: 8 legs of build.yml run https://github.com/smartpcr/opa-net/actions/runs/49263655821 concluded 'success' on 5a95fbe425f335a742d135b297ab98850be08dc0 and each e2e TRX passed / verify-gate-legs: verified
- acceptance-process (`gh run view 49263655821`, event `pull_request`, head `5a95fbe`): acceptance-process (ubuntu-latest) `completed`/`success`; acceptance-process (windows-latest) `completed`/`success`
- These checks ran after #221 merged, not before it.

<!-- gate-evidence:begin -->
pending: filled by the PR creator with finalize-closing-pr.ps1 -Phase PreMerge
<!-- gate-evidence:end -->
