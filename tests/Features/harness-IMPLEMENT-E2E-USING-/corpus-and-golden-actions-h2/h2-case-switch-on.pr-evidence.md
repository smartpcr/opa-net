### H2 closing-candidate evidence record (Stage 3.5, D-29 (c), D-32 (c), D-34 (a), (b))

The H2 closing candidate merged as #167 (`f7f1c42`, head `7567ec6`). Its PR body is Forge's generated summary; the
implementer's untracked `.forge/pr-description.md`, which held this record, never reached it (`.forge` is never
committed). This file is a **post-merge reproduction** of the record's pre-merge fields that Stage 3.5 names, written by
the Stage 3.5 qa-e2e workstream from the committed sources each field is copied from, as the Stage 3.4 handover was
(D-32 (e)). The gate fields (`gateRuns[]`, `gateDurations[]`, `nbgvVersion`) and the post-merge `mainGateRun` are
written by `scripts/finalize-closing-pr.ps1` into the PR, not reproduced here.

```json
{
  "stage": "stage-h2",
  "closedIn": "pr-167",
  "headSha": "7567ec6a60d6ca7c89cb4c90d6527c31318061f0",
  "mergeCommit": "f7f1c426c03b6f77e1edf5a7fb140e8d5b629bda",
  "movedCases": [
    { "id": "BLT-016", "suite": "04-built-in-functions.yml", "from": "stage-h2", "to": "stage-pg-04", "reason": "HC-23: corpus base64builtins/test-base64builtins-0935 calls base64.is_valid, which the product does not implement yet" },
    { "id": "REGO-026", "suite": "01-rego-language.yml", "from": "stage-h2", "to": "stage-pg-07", "reason": "HC-23: corpus functionerrors 'undefined builtin result' calls units.parse_bytes, which the product does not implement yet" },
    { "id": "REGO-023", "suite": "01-rego-language.yml", "from": "stage-h2", "to": "stage-pg-14", "reason": "HC-23: the evaluator does not consult the rule index (4.6-FU-6)" },
    { "id": "CMP-020", "suite": "03-compiler.yml", "from": "stage-h2", "to": "stage-pg-21", "reason": "HC-23 by the D-17 (d) procedure (D-29 (c)): the rehearsal's golden.compare kind capabilities differs under /errors/0 (code, message and details)" }
  ],
  "productDefects": [
    { "case": "BLT-016", "symptom": "base64.is_valid is not implemented", "owner": "PG-04" },
    { "case": "REGO-026", "symptom": "units.parse_bytes is not implemented", "owner": "PG-07" },
    { "case": "REGO-023", "symptom": "100 input.method == <M_i> rules trace 'matched 100 rules', opa 1.23.0 'matched 1 rule'", "owner": "PG-14" },
    { "case": "CMP-020", "symptom": "template strings are rejected at compile time with OpaNet's text, not by the parser against the capabilities (PG-21)", "owner": "PG-21" }
  ]
}
```

### baselineCapture[]

#### H2-conformance-core

Move `H2-conformance-core`, directory `testdata/harness-baselines/conformance`, `capturedAtCommit`
`ce53edaa8c31c18ff2df11900d122f6c014e790b` (from `baselines.meta.json`):

| file | sha256 |
| --- | --- |
| `conformance-api.v1.txt` | `fc8ef5efd1e824026a2e53a3cb642946316127a8443f1f834f3945a3f45388fe` |
| `conformance-outcomes.v1.txt` | `33f67d04d4d2f530cd72091228a122079b776d54ed859d5e98d6fecbf6ec2e08` |
| `moved-test-inventory.v1.txt` | `034b18ab38e49f962f9a1704de7f33e8ed50c20ea62e85a1bb5dce7a6c1753b7` |

authorReplay, copied verbatim from
`tests/Features/harness-IMPLEMENT-E2E-USING-/corpus-and-golden-actions-h2/conformance-runner-move.pr-evidence.md` at
`origin/main` (added by #149, `86d333f`), the stage owner's replay of the move #143 (`fa7a754`). It is the author's
replay, not the crew's, so it is not `reproducedBy`:

```json
{
  "schema": "opanet-baseline-replay/v1",
  "verdict": "pass",
  "directory": "testdata/harness-baselines/conformance",
  "move": "H2-conformance-core",
  "mainRef": "origin/main",
  "preMoveCommit": "59a3253e5739dcf395182d6b4f1ae687a73daf44",
  "commandAllowlist": "recorded-shape",
  "results": [
    {
      "commit": "ce53edaa8c31c18ff2df11900d122f6c014e790b",
      "verdict": "pass",
      "ancestorOfMain": true,
      "toolingPresent": true,
      "movedPathsUnchanged": true,
      "commandAllowed": true,
      "commandExitCode": 0,
      "testsExecuted": 1,
      "testsPassed": 1,
      "filesExpected": 3,
      "filesProduced": 3,
      "filesMatched": 3,
      "worktreeRemoved": true,
      "outDirectory": "<scratch>\\out-ce53edaa8c31-c17e58e7658b4b058fba1346494efe71",
      "problems": []
    }
  ]
}
```

Check for Forge's review crew: run, on this PR's head after `git fetch origin`,
`pwsh scripts/replay-baseline-capture.ps1 -Directory testdata/harness-baselines/conformance -PreMoveCommit 59a3253e5739dcf395182d6b4f1ae687a73daf44`
(`59a3253` is the parent of the squash merge `fa7a754`), and the PR creator replaces `pending-review` with the crew's
verdict before Forge merges.

reproducedBy: <!-- baseline-replay:begin -->pending-review<!-- baseline-replay:end -->

### goldenRegenLog

The record's `goldenRegenLog` is the single `golden-regen-log` block of
`docs/stories/harness-IMPLEMENT-E2E-USING/evidence/stage-3.4-handover.md` at `origin/main` (added by #163, `436bb9a`),
the regeneration of #161 (`9220ba1`). It is not repeated here; that file is its committed copy.
