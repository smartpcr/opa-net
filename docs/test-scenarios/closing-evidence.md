This file is a supplemental index, not the evidence record: the records are the description of the pull request that adds this file (Stage 8.1's pull request) and the post-merge-evidence comment on #221.

# Harness closing evidence index

An index of the seven harness closures (`stage-h0` to `stage-h6`) and the #221 recovery (D-51 (e), D-55 (a);
implementation-plan Stage 8.1). None of the closing PRs published a record when it merged. Each closure stands under
its `closedIn` by the operator's answer B to `harness-closure-recovery` (D-51 (a)), and none is relabelled here.
The figures were read with read-only `git` and `gh` on 2026-12-14, after #221 merged. A run conclusion is that
run's own; `gateDurations[]` is the `OpaNet.Acceptance.MsTest` TRX `TestRun/Times` finish minus start of each
leg's `test-results-<os>-<configuration>` artifact. No historical leg ran over 600 s, so no closure has an
overrun note or remedy. `AcceptanceGuardTests.ClosingEvidenceIndex_MatchesTheLedgerAndHistory` checks this file
against `tests/bdd/stages.yaml` and git history.

Shared confirmation for all seven (`mainGateRun`): merge `eeceee920ac638dfd6fcb03d884102f5ff99ab14` (#221), push run
49263806213 `success`, recorded under `tests/e2e/corpus-and-golden-actions-h2/evidence/h2-gate-recovery`.

## Historical closures

### stage-h0, #103

- stage: `stage-h0`
- closedIn: `pr-103`
- closedIn written by the merge: `pr-103`
- PR: #103
- head: `a1327a4684ab8d7fa37ed6c2b82202f13b7c318e`
- merge: `ae4dce47ca3b32425a6cbfe22f2d5c3540d93943`
- PR run: 48234366157 `failure` (build-and-test 3 `cancelled`, 1 `failure`; e2e none; acceptance-process none); `build-and-test (ubuntu-latest, Release)` failed "corpus integrity"; the other three legs were cancelled
- push run: 48235878995 `failure` (build-and-test 3 `cancelled`, 1 `failure`; e2e none; acceptance-process none); `build-and-test (windows-latest, Release)` failed restoring `Smartpcr.BddSuite*` (NU1301, 401); the other legs were cancelled (D-51 (3))
- gateDurations: ubuntu-latest/Debug 1.271 s; ubuntu-latest/Release 1.346 s; windows-latest/Debug 1.084 s; windows-latest/Release 1.301 s; 0 cases ran, H0 activated none
- overrun note: none, no measured leg over 600 s
- mainGateRun: `eeceee9`, push run 49263806213 `success` (shared)

### stage-h1, #118

- stage: `stage-h1`
- closedIn: `pr-118`
- closedIn written by the merge: `pr-118`
- PR: #118
- head: `b61b55ac40f216471e3ffcd08333e6e5632306ac`
- merge: `c938e64d8a58609d85459a134ff0d48ef73e720a`
- PR run: 48451105963 `failure` (build-and-test 3 `cancelled`, 1 `failure`; e2e none; acceptance-process none); `build-and-test (windows-latest, Release)` failed at `Restore dependencies` (NU1301, 401); the other three legs were cancelled
- push run: 48453265257 `failure` (build-and-test 3 `cancelled`, 1 `failure`; e2e none; acceptance-process none); `build-and-test (windows-latest, Release)` failed restoring `Smartpcr.BddSuite*` (NU1301, 401); the other legs were cancelled (D-51 (3))
- gateDurations: ubuntu-latest/Debug unavailable (cancelled during Test; its artifact has no OpaNet.Acceptance.MsTest TRX); ubuntu-latest/Release unavailable (cancelled during Build; no test-results artifact); windows-latest/Debug unavailable (cancelled at Restore dependencies; no test-results artifact); windows-latest/Release unavailable (failed at Restore dependencies (NU1301); no test-results artifact)
- overrun note: none, no measured leg over 600 s
- mainGateRun: `eeceee9`, push run 49263806213 `success` (shared)

### stage-h2, #183

- stage: `stage-h2`
- closedIn: `pr-183`
- closedIn written by the merge: `pr-173`
- PR: #183
- head: `958b748681fab348522bc46632bcd008e5c3ca6c`
- merge: `e700089d8099eb6b3b56534eed035cd1a2907e35`
- PR run: 48945015684 `failure` (build-and-test 4 `success`; e2e 3 `cancelled`, 1 `failure`; acceptance-process none); `e2e (windows-latest, Debug)` failed "Every direct run of the E2E project opts in, and only by property"; the other `e2e` legs were cancelled
- push run: 48945019748 `failure` (build-and-test 4 `success`; e2e 3 `cancelled`, 1 `failure`; acceptance-process none); `e2e (ubuntu-latest, Release)` failed "Every direct run of the E2E project opts in, and only by property" (expected 11, found 12; D-51 (3)); stays red historical evidence, not rerun
- gateDurations: ubuntu-latest/Debug 43.78 s; ubuntu-latest/Release 32.553 s; windows-latest/Debug 36.383 s; windows-latest/Release 22.701 s
- overrun note: none, no measured leg over 600 s
- mainGateRun: `eeceee9`, push run 49263806213 `success` (shared)
- history: Historical identity error (D-51 (1)): the merge wrote `closedIn: pr-173`; #221's merge `eeceee9` corrected it to `pr-183`. Earlier H2 closures: #167 (merge `f7f1c42`, push run 48886723478 `failure`, D-35) and #170 (merge `77a0033`, push run 48911587825 `failure`, D-37).

### stage-h3, #175

- stage: `stage-h3`
- closedIn: `pr-175`
- closedIn written by the merge: `pr-175`
- PR: #175
- head: `7e4e634e7f39f4602d60e5084413b051b167518c`
- merge: `b06228cca95ef5a25e42af8da9f55c7dc4efc9cc`
- PR run: 48933246428 `failure` (build-and-test 4 `success`; e2e 3 `cancelled`, 1 `failure`; acceptance-process none); `e2e (ubuntu-latest, Debug)` failed four scenarios; the other `e2e` legs were cancelled
- push run: 48933393069 `failure` (build-and-test 4 `success`; e2e 3 `cancelled`, 1 `failure`; acceptance-process none); `e2e (windows-latest, Debug)` failed four scenarios (D-51 (3))
- gateDurations: ubuntu-latest/Debug 27.739 s; ubuntu-latest/Release 28.925 s; windows-latest/Debug 22.715 s; windows-latest/Release 23.979 s
- overrun note: none, no measured leg over 600 s
- mainGateRun: `eeceee9`, push run 49263806213 `success` (shared)

### stage-h4, #206

- stage: `stage-h4`
- closedIn: `pr-206`
- closedIn written by the merge: `pr-206`
- PR: #206
- head: `0c20ffbd60373e3757922c50377cf4e903ba1113`
- merge: `5b8a9782f1aa1f03ec742a083567e030973fcd66`
- PR run: 49026478511 `failure` (build-and-test 4 `success`; e2e 3 `cancelled`, 1 `failure`; acceptance-process 2 `success`); `e2e (ubuntu-latest, Debug)` failed "Forge's gate command skips the E2E project and fits in its limit"; the other `e2e` legs were cancelled
- push run: 49026762442 `failure` (build-and-test 4 `success`; e2e 3 `cancelled`, 1 `failure`; acceptance-process 2 `success`); `e2e (ubuntu-latest, Release)` failed the same scenario (expected 11 test projects, found 12; D-51 (3))
- gateDurations: ubuntu-latest/Debug 75.738 s; ubuntu-latest/Release 74.43 s; windows-latest/Debug 91.32 s; windows-latest/Release 57.043 s
- overrun note: none, no measured leg over 600 s
- mainGateRun: `eeceee9`, push run 49263806213 `success` (shared)

### stage-h5, #211

- stage: `stage-h5`
- closedIn: `pr-211`
- closedIn written by the merge: `pr-208`
- PR: #211
- head: `15940cf63d2d2d952b127b787064bae4e529fcb7`
- merge: `8d52603dc62289add0418f3d93f7a0270a79e64c`
- PR run: 49102619591 `success` (build-and-test 4 `success`; e2e 4 `success`; acceptance-process 2 `success`); every leg `success`
- push run: 49102909282 `success` (build-and-test 4 `success`; e2e 4 `success`; acceptance-process 2 `success`); every leg `success`
- gateDurations: ubuntu-latest/Debug 123.691 s; ubuntu-latest/Release 99.071 s; windows-latest/Debug 105.196 s; windows-latest/Release 64.688 s
- overrun note: none, no measured leg over 600 s
- mainGateRun: `eeceee9`, push run 49263806213 `success` (shared)
- history: Historical identity error (D-51 (2)): the merge wrote `closedIn: pr-208`; #221's merge `eeceee9` corrected it to `pr-211`.

### stage-h6, #214

- stage: `stage-h6`
- closedIn: `pr-214`
- closedIn written by the merge: `pr-214`
- PR: #214
- head: `e70c0641b21fb4e8843d0b7d3b6db8bd8bc087c6`
- merge: `a7c823635637cebdc57e9c0e5d8bcf8a285dc7d7`
- PR run: 49119089882 `failure` (build-and-test 4 `success`; e2e 3 `cancelled`, 1 `failure`; acceptance-process 2 `success`); `e2e (ubuntu-latest, Debug)` failed "Provider closure holds on the H5 candidate"; the other `e2e` legs were cancelled
- push run: 49119393331 `failure` (build-and-test 4 `success`; e2e 3 `cancelled`, 1 `failure`; acceptance-process 2 `success`); `e2e (ubuntu-latest, Debug)` failed "Provider closure holds on the H5 candidate" (D-51 (2), (3))
- gateDurations: ubuntu-latest/Debug 70.545 s; ubuntu-latest/Release 77.714 s; windows-latest/Debug 122.246 s; windows-latest/Release 75.559 s
- overrun note: none, no measured leg over 600 s
- mainGateRun: `eeceee9`, push run 49263806213 `success` (shared)

## Recovery: #221

Recovery-head figures, kept apart from the historical ones above; they are not any closure's original head or run.

- PR: #221
- recovery head: `5a95fbe425f335a742d135b297ab98850be08dc0`
- merge: `eeceee920ac638dfd6fcb03d884102f5ff99ab14`
- PR run: 49263655821 `success` (build-and-test 4 `success`; e2e 4 `success`; acceptance-process 2 `success`); attempt 1 concluded `failure` (`acceptance-process (windows-latest)`, ci-only harness unit test `Cancelled_AfterTheChildExited_KillsTheDescendantHoldingStdin_AndReturnsPromptly`), attempt 2 re-ran that job `success`
- push run: 49263806213 `success` (build-and-test 4 `success`; e2e 4 `success`; acceptance-process 2 `success`)
- recovery gateDurations: ubuntu-latest/Debug 125.125 s; ubuntu-latest/Release 88.418 s; windows-latest/Debug 104.94 s; windows-latest/Release 70.211 s
- checks after the merge: `verify-gate-legs.ps1 -HeadSha 5a95fbe... -PullRequest 221 -RunId 49263655821` exit 0; both `acceptance-process` jobs of run 49263655821 `completed`/`success`
