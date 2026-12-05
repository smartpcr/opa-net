# Story close-out: harness:PORT-OPA-TO-.NET

Recorded by Stage 9.2 (Packaging Benchmarks and Docs) from `ConformanceGateTests` on the Stage 9.2 branch
(`dotnet test tests/OpaNet.Conformance/OpaNet.Conformance.csproj --filter ConformanceGateTests`, run 2026-12-05).

## Conformance (OPA 1.23.0 corpus, E2E-P9-01)

| Metric | Value |
| --- | ---: |
| `conformance.file_count` | 1208 |
| `conformance.case_count` | 2538 |
| `conformance.pass_count` | **1400** |
| `conformance.fail_count` | 0 |
| `conformance.excluded_count` | **5** |
| `conformance.unsupported_count` | **1133** |
| `conformance.inconclusive_count` | 0 |
| `conformance.skipped_count` | 0 |
| `conformance.error_text_case_count` | 248 |
| `conformance.error_text_pass_count` | 79 |
| `conformance.v2_file_count` | 2 |

`pass_count + excluded_count + unsupported_count = case_count`; no case fails, is skipped or is inconclusive for any
other reason. `unsupported_count` covers cases that call a builtin outside the supported capabilities profile
(`unsupported_builtin`).

## Exclusions audit (E2E-P9-03, A5)

`testdata/opa-1.23.0/exclusions.json` has 5 entries. Each has a non-empty `reason` citing a tracked Stage 4.6 follow-up
and an `owner`, and names an existing case (`ExclusionsFileTests` passes):

| Case | Follow-up | Owner |
| --- | --- | --- |
| `refheads/test-generic-refs.yaml#refheads/general, multiple result-set entries` | 4.6-FU-3 | runtime-and-facade |
| `refheads/test-generic-refs.yaml#refheads/general, overlapping rule, deep injection into other rule object value, conflict` | 4.6-FU-4 | runtime-and-facade |
| `comprehensions/test-comprehensions-indexed-object-conflict.yaml#comprehensions/indexed object conflict in another group` | 4.6-FU-5 | runtime-and-facade |
| `baseandvirtualdocs/test-baseandvirtualdocs-0704.yaml#baseandvirtualdocs/base/virtual: conflicts` | 4.6-FU-1 | runtime-and-facade |
| `baseandvirtualdocs/test-baseandvirtualdocs-0705.yaml#baseandvirtualdocs/enumerate virtual errors` | 4.6-FU-2 | runtime-and-facade |

## Packaging (E2E-P9-09..11)

The Release / ubuntu CI leg packs 11 packages (10 libraries of `architecture.md` 1.2 plus the `OpaNet.Cli` tool,
command `opanet`), verifies them with `scripts/verify-packages.ps1`, and installs the tool offline. Publishing stays
follow-on: every `dotnet nuget push` is gated on `vars.OPANET_PUBLISH_ENABLED == 'true'`.

## Performance (A19)

`tests/OpaNet.Benchmarks` (BenchmarkDotNet 0.15.8) runs in the optional, non-gating `benchmarks` job; no target is set
(NG-8). `BenchmarkSmokeTests` checks each benchmark's decision on the gate.
