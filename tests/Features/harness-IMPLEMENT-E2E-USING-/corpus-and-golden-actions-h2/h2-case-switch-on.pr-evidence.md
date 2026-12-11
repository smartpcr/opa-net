Supplemental audit note for #167. This is not the H2 evidence record (architecture 3.6); the record is the PR description of Stage 3.6's re-closing PR.

### #167 as it merged (D-35 (a))

The Stage 3.5 qa-e2e workstream wrote this note after #167, the H2 closing candidate, merged. #167's body is Forge's
generated summary: it carries no `gate-evidence` block and no record fields, and `finalize-closing-pr.ps1` ran for
neither phase. Nothing here is rerun for #167 and nothing here backfills its record. Stage 3.6 reopens `stage-h2` under
tech-spec section 9 and closes it again. Its PR description is the H2 evidence record, and that record may cite this
note. The run facts below were read with `gh` on the workstation on 2026-12-11, after both runs had completed. They are
stated as the runs concluded. No CI step reads them from GitHub.

```json
{
  "pullRequest": 167,
  "headSha": "7567ec6a60d6ca7c89cb4c90d6527c31318061f0",
  "mergeCommit": "f7f1c426c03b6f77e1edf5a7fb140e8d5b629bda",
  "runs": [
    {
      "id": 48886396167,
      "event": "pull_request",
      "headSha": "7567ec6a60d6ca7c89cb4c90d6527c31318061f0",
      "conclusion": "failure",
      "url": "https://github.com/smartpcr/opa-net/actions/runs/48886396167",
      "jobs": [
        { "name": "build-and-test (ubuntu-latest, Debug)", "conclusion": "success", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886396167/job/150341230954" },
        { "name": "build-and-test (ubuntu-latest, Release)", "conclusion": "success", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886396167/job/150341231145" },
        { "name": "build-and-test (windows-latest, Debug)", "conclusion": "success", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886396167/job/150341230986" },
        { "name": "build-and-test (windows-latest, Release)", "conclusion": "success", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886396167/job/150341230610" },
        { "name": "e2e (ubuntu-latest, Debug)", "conclusion": "failure", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886396167/job/150341231168" },
        { "name": "e2e (ubuntu-latest, Release)", "conclusion": "cancelled", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886396167/job/150341231078" },
        { "name": "e2e (windows-latest, Debug)", "conclusion": "cancelled", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886396167/job/150341231222" },
        { "name": "e2e (windows-latest, Release)", "conclusion": "cancelled", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886396167/job/150341231306" },
        { "name": "playwright", "conclusion": "success", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886396167/job/150341231202" },
        { "name": "benchmarks", "conclusion": "success", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886396167/job/150341231131" }
      ]
    },
    {
      "id": 48886723478,
      "event": "push",
      "headSha": "f7f1c426c03b6f77e1edf5a7fb140e8d5b629bda",
      "conclusion": "failure",
      "url": "https://github.com/smartpcr/opa-net/actions/runs/48886723478",
      "jobs": [
        { "name": "build-and-test (ubuntu-latest, Debug)", "conclusion": "success", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886723478/job/150342370880" },
        { "name": "build-and-test (ubuntu-latest, Release)", "conclusion": "success", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886723478/job/150342370860" },
        { "name": "build-and-test (windows-latest, Debug)", "conclusion": "success", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886723478/job/150342370784" },
        { "name": "build-and-test (windows-latest, Release)", "conclusion": "success", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886723478/job/150342370744" },
        { "name": "e2e (ubuntu-latest, Debug)", "conclusion": "cancelled", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886723478/job/150342370950" },
        { "name": "e2e (ubuntu-latest, Release)", "conclusion": "failure", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886723478/job/150342370657" },
        { "name": "e2e (windows-latest, Debug)", "conclusion": "cancelled", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886723478/job/150342370662" },
        { "name": "e2e (windows-latest, Release)", "conclusion": "cancelled", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886723478/job/150342370813" },
        { "name": "playwright", "conclusion": "success", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886723478/job/150342370222" },
        { "name": "benchmarks", "conclusion": "success", "url": "https://github.com/smartpcr/opa-net/actions/runs/48886723478/job/150342370688" }
      ]
    }
  ],
  "failingScenario": {
    "feature": "tests/Features/harness-IMPLEMENT-E2E-USING-/cli-bundle-and-key-actions-h3/cli-and-bundle-drivers.feature",
    "scenario": "The environment read check waits in PG-13",
    "line": 60,
    "cause": "Line 60 read \"stage-pg-13\" owes 4, but stage-pg-13 owes 3 (BLT-038, BLT-040, FUZ-013). #167 changed it from 3 to 4 when it moved REGO-039 to stage-pg-13. It then moved REGO-039 back to stage-h2 after the crew's review and left the line. No stage-h2 case failed on either run."
  },
  "movedCases": [
    { "id": "CMP-020", "suite": "03-compiler.yml", "from": "stage-h2", "to": "stage-pg-21", "reason": "HC-23 by the D-17 (d) procedure (D-29 (c)): the rehearsal's golden.compare kind capabilities differs under /errors/0 (code, message and details); template strings are rejected at compile time with OpaNet's text, not by the parser against the capabilities (PG-21)" },
    { "id": "BLT-016", "suite": "04-built-in-functions.yml", "from": "stage-h2", "to": "stage-pg-04", "reason": "HC-23: base64.is_valid is not implemented" },
    { "id": "REGO-026", "suite": "01-rego-language.yml", "from": "stage-h2", "to": "stage-pg-07", "reason": "HC-23: units.parse_bytes is not implemented" },
    { "id": "REGO-023", "suite": "01-rego-language.yml", "from": "stage-h2", "to": "stage-pg-14", "reason": "HC-23: the evaluator does not consult the rule index (4.6-FU-6)" }
  ]
}
```

The conformance move `H2-conformance-core` (#143, `fa7a754`) has one committed author replay, in
`conformance-runner-move.pr-evidence.md` beside this note (#149, `86d333f`). It is the author's replay, so it is not
copied here and nothing here is its provenance. Forge's review crew runs the move's replay check on Stage 3.6's PR, and
that PR's description carries the verdict (D-34 (b), D-35 (d)).
