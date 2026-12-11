### Baseline capture evidence (Stage 3.2, D-26 (a))

Move `H2-conformance-core`, directory `testdata/harness-baselines/conformance`. The stage owner ran
`pwsh scripts/replay-baseline-capture.ps1 -Directory testdata/harness-baselines/conformance -PreMoveCommit 59a3253e5739dcf395182d6b4f1ae687a73daf44`
off-gate on the branch head, after `git fetch origin` (the move PR was squash-merged as fa7a754, so the pre-move commit is
its parent, the script's documented override). The scratch root of `outDirectory` is redacted as `<scratch>`.

authorReplay:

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

reproducedBy: <!-- baseline-replay:begin -->pending-review<!-- baseline-replay:end -->
