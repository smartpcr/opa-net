# Test scenarios

Acceptance scenarios for OpaNet, organised by the 30 categories of an imported OPA test catalog.

| Path | What it is |
| --- | --- |
| [upstream/](upstream/README.md) | The OPA test catalog as received (`opa-test-catalog.zip`, extracted unchanged): 703 proposed scenarios, one Markdown catalog and one Gherkin feature per category. It is reference input; do not edit it. Replace it wholesale if a new version arrives. |
| [coverage-map.md](coverage-map.md) | Every catalog scenario mapped to the OpaNet scenario that proves it (`existing`, `planned`, `new`, `new-gated`) or marked `na` with a reason. |
| [opanet/](opanet/) | OpaNet Gherkin, one feature per catalog category with the same file name. Every catalog id appears exactly once, tagged with its OpaNet scenario id, tier, gating and status. |
| [catalog-scenarios.md](catalog-scenarios.md) | The 222 `PAR-*` scenarios added because of the catalog, in Given / When / Then / Cleanup form. |
| [../../tests/bdd/](../../tests/bdd/README.md) | The same scenarios as YAML suites for the Suite Authoring extension, with the C# action binding skeleton. |
| [implementation.md](implementation.md) | The plan to make the YAML suites run: test host, handlers, fixtures, goldens, CI, and which stage switches on each case. |

Related pages:

- [docs/parity/feature-parity.md](../parity/feature-parity.md): upstream OPA v1.23.0 feature comparison, outcomes
  (`PO-*`), design decisions (`PD-*`) and deliverables (`PG-*`).
- [docs/parity/upstream-e2e-scenarios.md](../parity/upstream-e2e-scenarios.md): upstream e2e and CLI suites mapped to
  OpaNet, the first 112 `PAR-*` scenarios, tiers and status definitions.

## Which scenarios will be built

Not all of them. The [coverage vote](../parity/upstream-e2e-scenarios.md#3-coverage-vote) records a recommendation
(Cover, Defer, Merge, Out) for every scenario, derived from the recorded decisions, and the maintainers' votes. Only
*Cover* scenarios are acceptance criteria.

## How the OpaNet feature files are tagged

```gherkin
@K8S-003 @p0 @PAR-INT-02 @in-process @gate @new
Scenario: K8S-003 - Reject privileged containers
```

| Tag | Meaning |
| --- | --- |
| `@K8S-003` | Catalog id (matches [upstream/](upstream/README.md)) |
| `@p0` | Catalog priority |
| `@PAR-INT-02`, `@E2E-P4-16` | The OpaNet scenario(s) that prove it |
| `@in-process`, `@golden`, `@local-fs`, `@loopback-http`, `@designer-host`, `@process`, `@container` | Environment tier ([definitions](../parity/upstream-e2e-scenarios.md#02-environment-tiers)) |
| `@gate`, `@ci-only`, `@off-gate` | Where it must pass |
| `@existing`, `@planned`, `@new`, `@scope-gated`, `@na` | Coverage status |

## From specification to YAML suites

The feature files here are the specification. The executable form is the YAML suites in
[tests/bdd/](../../tests/bdd/README.md), one per category with the same file name, generated from these features
and authored for the **Suite Authoring** VS Code extension (the pattern the Update Service uses for its BVTs).
Edit the YAML suites from now on; each case keeps its catalog id and tags. Their C# action binding
(`tests/bdd/bindings/dotnet`) is a skeleton: every action handler throws `NotImplementedException` until it is
implemented.
