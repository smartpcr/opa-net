<!-- Thanks for sending a pull request! -->

**What this PR does / why we need it**:

**Which issue this PR fixes** *(optional, in `fixes #<issue number>(, fixes #<issue_number>, ...)` format, will close that issue when PR gets merged)*: fixes #

**Special notes for your reviewer**:

**Stage switch-on checklist** *(only for a PR that completes a stage: a product stage `PG-NN` (`stage-pg-NN`) or a harness switch-on stage (`stage-hN`); delete this section otherwise)*:

Switch-on rule (HD-10): a PR completing `PG-NN` is a single closing candidate that flips every `stage-pg-NN` case to
`active` with `suiterun ledger apply --activate stage-pg-NN --closed-in pr-<number>`, implements any stub those cases
reach, closes `stage-pg-NN` in `tests/bdd/stages.yaml` in the same PR (the same command writes it), and merges only
with the gate (and `acceptance-process` when a `ci-only` case is activated) green on the PR's head commit. The same
rule applies to the harness switch-on stages (`stage-hN`). Activation and closure never land in separate PRs.

- [ ] `suiterun ledger report --stage stage-pg-NN --assume-closed` reports no violation (HC-26 preflight)
- [ ] `suiterun ledger apply --activate stage-pg-NN --closed-in pr-<number>` ran in this PR; no switch tag is edited by hand
- [ ] Every stub the activated cases reach is implemented and listed in `OpaNetActions.Implemented`
- [ ] `tests/bdd/stages.yaml` has `stage-pg-NN` at `status: closed`, `closedIn: pr-<number>` (this PR's number)
- [ ] The gate (`build-and-test`, all four legs) is green on this PR's head commit, and `acceptance-process` too when a `ci-only` case is activated
- [ ] The evidence record (`stage`, `closedIn`, `headSha`, `gateRuns[]`, `gateDurations[]`, `casesActivated[]`, `pendingByStage{}`) is in this description; `mergeCommit` and `mainGateRun` follow as a PR comment after merge

**Release notes**:
<!--  Steps to write your release note:
1. Use the release-note-* labels to set the release note state (if you have access)
2. Enter your extended release note in the below block; leaving it blank means using the PR title as the release note. If no release note is required, just write `NONE`.
-->
```release-note
```