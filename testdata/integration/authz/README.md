# Application authorization fixtures

Fixtures for suite `tests/bdd/suites/28-application-and-authorization-integration.yml`. Every case copies this
directory into its workspace with `fixture.copy` (`from: testdata/integration/authz`, `to: authz`) and builds an engine
from `authz/app.rego` with `authz/data.json`.

| File | Used as |
| --- | --- |
| `app.rego` | `data.app.authz`: `allow` (false by default) and `decision` (`allow` and the sorted denial `reasons`) for an input `{user, action, resource: {type, tenant, id?, owner?, department?, classification?}}` |
| `data.json` | Mounted at the data root: `users` (tenant, department, clearance), `user_roles`, `groups`, `group_roles`, `role_permissions` (`<type>:<action>`), `owner_actions`, `clearance_levels` and `blocked` |

The policy serves the `stage-h6` cases AUTH-001, -002, -004, -005, -007 and -011 (AUTH-013 and -014 only build it before
`conformance.run`) and the decision cases AUTH-008..-012. The other suite 28 cases also name `rebac.rego`, `time.rego`,
`network.rego`, `jwt.rego`, `entitlements.rego` and rules such as `visible_record`, `visible_rows` and `service_allow`;
they are deferred and not provided here yet, so activating them needs those files and rules.

## Provenance

Authored in this repository; nothing here is copied from another source, so the directory carries no `NOTICE` or
`LICENSE`. Content copied from an Apache-2.0 source must come with its attribution beside it: a `SOURCE.txt` naming the
origin and a `NOTICE` or `LICENSE` file (HC-14; `IntegrationFixtureTests` checks this). The policy calls only builtins
OpaNet registers (HC-14), and `testdata/** -text` keeps the bytes as committed (HC-13).
