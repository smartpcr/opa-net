# Cloud resource compliance fixtures

Fixtures for case AUTH-034 of `tests/bdd/suites/28-application-and-authorization-integration.yml`, which copies this
directory into its workspace with `fixture.copy` (`from: testdata/integration/cloud`, `to: cloud`), builds an engine
from it and evaluates `data.cloud.deny` against resources it writes inline with `fixture.writeFiles`.

| File | Used as |
| --- | --- |
| `storage.rego` | `data.cloud.deny`: for each `Microsoft.Storage/storageAccounts` resource, `storage account "<name>" must require HTTPS` unless `properties.supportsHttpsTrafficOnly` is `true`, and `storage account "<name>" must use TLS1_2` unless `properties.minimumTlsVersion` is `TLS1_2` or `TLS1_3` |

The input is `{"resources": [...]}` with resources in ARM shape (`type`, `name`, `properties`); a missing property
counts as the insecure default.

## Provenance

Authored in this repository; nothing here is copied from another source, so the directory carries no `NOTICE` or
`LICENSE` (HC-14; `IntegrationFixtureTests` checks this). The policy calls only builtins OpaNet registers (HC-14), and
`testdata/** -text` keeps the bytes as committed (HC-13).
