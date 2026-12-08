# Design

OpaNet is a managed .NET 10 port of the [Open Policy Agent](https://www.openpolicyagent.org/) Rego engine (Rego v2 by
default, v1 supported), plus a web policy designer that edits the same source as text (Monaco) and as a drag-and-drop
canvas. This page is an index; the design itself lives in the story documents below.

## Source documents

| Document | What it owns |
| --- | --- |
| [Architecture](stories/harness-PORT-OPA-TO-.NET/architecture.md) | Components, data model, interfaces, sequence flows, cross-cutting concerns and the test & environment contract |
| [Tech spec](stories/harness-PORT-OPA-TO-.NET/tech-spec.md) | Problem, scope and non-goals, hard constraints, C# signatures, error-code catalog, `BlockEdit` payload schema, package versions, risks and rollback |
| [E2E scenarios](stories/harness-PORT-OPA-TO-.NET/e2e-scenarios.md) | Every gate and CI-only scenario (`E2E-P<phase>-<n>`) and its traceability to the acceptance areas |
| [Implementation plan](stories/harness-PORT-OPA-TO-.NET/implementation-plan.md) | Phases and stages; see [implementation.md](implementation.md) |
| [Designer host runbook](runbooks/designer-host.md) | Telemetry, SLIs/SLOs, kill switches and restart recovery |
| [Story close-out](stories/harness-PORT-OPA-TO-.NET/close-out.md) | Final conformance counts, exclusions audit, packaging and benchmark status |
| [Feature parity](parity/feature-parity.md) | Every upstream OPA v1.23.0 feature compared with OpaNet, and the staged plan (`PG-*`) that closes each gap |
| [Upstream E2E scenarios](parity/upstream-e2e-scenarios.md) | Every upstream e2e and CLI test suite mapped to an OpaNet scenario (`PAR-*`), and the scenarios themselves |
| [Test scenarios](test-scenarios/README.md) | Imported OPA test catalog (30 categories), its coverage map, OpaNet feature files per category, and catalog-derived scenarios |

## Where to start

- **Layering and projects**: architecture.md 1.1 (layer diagram) and 1.2 (project inventory, including which projects
  are packable).
- **Per-project responsibilities**: architecture.md 2.1 (`OpaNet.Syntax`) through 2.11 (`tests/OpaNet.Conformance`).
- **Public API**: architecture.md 4.1 (facade: `RegoEngineBuilder` -> `RegoEngine` -> `PreparedQuery` -> `ResultSet`),
  with exact signatures in tech-spec.md 7.0.
- **Editor protocol**: architecture.md 4.4 (LSP over `ws://host/lsp`, custom `rego/blockModel` and
  `rego/applyBlockEdit`) and 4.5 (host HTTP API), with payloads in tech-spec.md 7.2.
- **Flows**: architecture.md 5, from S1 (embedder evaluates a v2 policy) to S8 (conformance run).
- **Observability, security, errors**: architecture.md 6.2-6.4 and tech-spec.md 7.1.
- **Testing rules**: architecture.md 9 (provisioning policy, proof strategy per acceptance area, golden regeneration
  in 9.3).
- **Pinned decisions and constraints**: architecture.md 0.1 and tech-spec.md 6.
