# Kubernetes admission fixtures

Fixtures for suite `tests/bdd/suites/27-kubernetes-integration.yml`. Every case copies this directory into its
workspace with `fixture.copy` (`from: testdata/integration/k8s`, `to: k8s`).

| File | Used as |
| --- | --- |
| `admission.rego` | `data.k8s.admission`: `deny` (the set of denial messages) and `response` (`uid`, `allowed`, and `status.message` when denied) for an AdmissionReview input |
| `audit.rego` | `data.k8s.audit.violations`: the same denials for the Pods replicated into `data.kubernetes.pods[namespace][name]` |
| `config.json` | Policy settings, mounted at the data root as `k8s_config`: approved registries, required labels and annotations, reserved namespaces |
| `pod-compliant.json` | The compliant AdmissionReview (Pod `web` in namespace `prod`); cases derive their non-compliant variants inline from it |

`opanet eval -d k8s` loads every `.json` here at the data root, so a new JSON file must not share a top-level key with
`config.json` or `pod-compliant.json`.

The policies cover Pod CREATE and UPDATE requests only, which serve K8S-001..014, K8S-024 and K8S-030. The non-Pod kinds
(RBAC, Ingress, NetworkPolicy, PV/PVC, Deployment, CRD), the immutable-label UPDATE rules and the DELETE rules that
K8S-015..023 expect are not implemented yet; those requests get an empty `deny`, so activating those cases needs new rules.

## Provenance

Authored in this repository; nothing here is copied from another source, so the directory carries no `NOTICE` or
`LICENSE`. Content copied from an Apache-2.0 source must come with its attribution beside it: a `SOURCE.txt` naming the
origin and a `NOTICE` or `LICENSE` file (HC-14; `IntegrationFixtureTests` checks this). The policies call only builtins
OpaNet registers (HC-14), and `testdata/** -text` keeps the bytes as committed (HC-13).
