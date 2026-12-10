# CI/CD deployment fixtures

Fixtures for case AUTH-033 of `tests/bdd/suites/28-application-and-authorization-integration.yml`, which copies this
directory into its workspace with `fixture.copy` (`from: testdata/integration/cicd`, `to: cicd`) and runs
`opanet eval --fail-defined -d cicd/ -i <deploy file> 'data.cicd.deny[_]'` for deploy requests it writes inline.

| File | Used as |
| --- | --- |
| `deploy.rego` | `data.cicd.deny`: `"deployment to <environment> requires <n> approval"` when the request's `approvals` hold fewer than `required_approvals[environment]` (`prod`: 1) |

`opanet eval -d cicd/` loads every `.rego` and `.json` here, so a JSON file added to this directory becomes data at the
data root; keep its top-level keys clear of `cicd`.

## Provenance

Authored in this repository; nothing here is copied from another source, so the directory carries no `NOTICE` or
`LICENSE` (HC-14; `IntegrationFixtureTests` checks this). The policy calls only builtins OpaNet registers (HC-14), and
`testdata/** -text` keeps the bytes as committed (HC-13).
