<!-- Thanks for sending a pull request! -->

**What this PR does / why we need it**:

**Which issue this PR fixes** *(optional, in `fixes #<issue number>(, fixes #<issue_number>, ...)` format, will close that issue when PR gets merged)*: fixes #

**Special notes for your reviewer**:

**Stage switch-on checklist** *(only for a PR that completes a stage: a product stage `PG-NN` (`stage-pg-NN`) or a harness switch-on stage (`stage-hN`); delete this section otherwise)*:

Switch-on rule (HD-10): a PR completing `PG-NN` is a single closing candidate that flips every `stage-pg-NN` case to
`active` with `suiterun ledger apply --activate stage-pg-NN --closed-in pr-<number>`, implements any stub those cases
reach, closes `stage-pg-NN` in `tests/bdd/stages.yaml` in the same PR (the same command writes it), and merges only
with the gate (and `acceptance-process` when a `ci-only` case is activated) green on the PR's head commit, as recorded
in the PR body by `scripts/finalize-closing-pr.ps1 -Phase PreMerge` (D-13), with `closedIn` checked against the PR
number (D-14). The same rule applies to the harness switch-on stages (`stage-hN`). Activation and closure never land
in separate PRs.

- [ ] `suiterun ledger report --stage stage-pg-NN --assume-closed` reports no violation (HC-26 preflight)
- [ ] `suiterun ledger apply --activate stage-pg-NN --closed-in pr-<number>` ran in this PR; no switch tag is edited by hand
- [ ] Every stub the activated cases reach is implemented and listed in `OpaNetActions.Implemented`
- [ ] When this PR activates a `ci-only` case: the required `acceptance-process` job (`.github/workflows/build.yml`, Release, `ubuntu-latest` and `windows-latest`) is green on this PR's head on both legs; it runs `pwsh scripts/run-acceptance-selection.ps1 -Selection ci-only -Configuration Release`, then the `TestCategory=ci-only` harness unit tests, and its `acceptance-process-results-<os>` artifact holds `TestResults/ci-only/acceptance-expected.json` with `selection: ci-only` and this PR's head SHA (D-12)
- [ ] `tests/bdd/stages.yaml` has `stage-pg-NN` at `status: closed`, `closedIn: pr-<number>` (this PR's number; a predicted number is corrected by `finalize-closing-pr.ps1 -Phase PreMerge -FixClosedIn`, D-14)
- [ ] The evidence record (`stage`, `closedIn`, `casesActivated[]`, `pendingByStage{}`) is in this description, with the CI fields left as the one `gate-evidence` placeholder block (D-13; the template itself holds no finalizer marker, `tests/bdd/README.md`)
- [ ] Immediately before merge, `pwsh scripts/finalize-closing-pr.ps1 -PullRequest <number> -Phase PreMerge -Wait` exited 0 on the current head: the gate (`build-and-test`, all four legs, and `acceptance-process` when a `ci-only` case is activated) is green on this PR's head commit, each of the four `e2e (<os>, <configuration>)` legs appears once, concluded success and its `e2e-results-<os>-<configuration>` artifact holds exactly one `OpaNet.E2E.Tests` TRX with failed 0 and executed above 0 (a red or missing `e2e` leg blocks finalization, D-28 (4)), and the `gate-evidence` block holds `headSha`, `gateRuns[]`, `gateDurations[]` and `e2eRuns[]`; a `build-and-test` leg over 10 minutes needs a reviewed `budget-overrun-note` (HC-25; the `e2e` legs never count against the budget, D-28 (7))
- [ ] After merge, `finalize-closing-pr.ps1 -PullRequest <number> -Phase PostMerge -Wait` posts `mergeCommit` and `mainGateRun` as a PR comment

**Release notes**:
<!--  Steps to write your release note:
1. Use the release-note-* labels to set the release note state (if you have access)
2. Enter your extended release note in the below block; leaving it blank means using the PR title as the release note. If no release note is required, just write `NONE`.
-->
```release-note
```