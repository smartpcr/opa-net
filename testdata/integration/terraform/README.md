# Terraform plan fixtures

Fixtures for case AUTH-032 of `tests/bdd/suites/28-application-and-authorization-integration.yml`, which copies this
directory into its workspace with `fixture.copy` (`from: testdata/integration/terraform`, `to: terraform`), builds an
engine from it and evaluates `data.terraform.deny` against a plan it writes inline with `fixture.writeFiles`.

| File | Used as |
| --- | --- |
| `terraform.rego` | `data.terraform.deny`: `"<address> must not be public"` for every `aws_s3_bucket` the plan creates or updates with a `public-read` or `public-read-write` ACL |

The input is the JSON of `terraform show -json <plan>` (`resource_changes[].change.{actions,after}`); no plan is
committed here because the case writes its own.

## Provenance

Authored in this repository; nothing here is copied from another source, so the directory carries no `NOTICE` or
`LICENSE` (HC-14; `IntegrationFixtureTests` checks this). The policy calls only builtins OpaNet registers (HC-14), and
`testdata/** -text` keeps the bytes as committed (HC-13).
