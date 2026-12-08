@opanet @ts_27 @integration @kubernetes
Feature: Kubernetes integration
  OpaNet acceptance scenarios for catalog TS-27. Coverage map: docs/test-scenarios/coverage-map.md
  Kubernetes-style policies run through the .NET engine on AdmissionReview JSON fixtures from
  testdata/integration/k8s (no cluster). Webhook behavior needs OpaNet.Server (excluded by D6) and is scope-gated.
  Gatekeeper (ConstraintTemplates, audit controller) and kube-mgmt are separate products.

  Background:
    Given an engine built from testdata/integration/k8s/admission.rego, audit.rego and config.json with default options
    And the compliant AdmissionReview fixture "pod-compliant.json" for Pod "web" in namespace "prod" with uid "705ab4f5-6393-11e8-b7cc-42010a800002"

  @K8S-001 @p0 @PAR-INT-01 @in-process @gate @new
  Scenario: K8S-001 - Allow compliant Pod creation
    When "data.k8s.admission.response" is evaluated with the compliant fixture
    Then data.k8s.admission.deny is the empty set
    And the response is {"uid":"705ab4f5-6393-11e8-b7cc-42010a800002","allowed":true}
    And "opanet eval -d testdata/integration/k8s -i pod-compliant.json 'data.k8s.admission.response'" exits 0 with the same value

  @K8S-002 @p0 @PAR-INT-01 @in-process @gate @new
  Scenario: K8S-002 - Deny noncompliant Pod creation
    Given the fixture with securityContext.privileged true on container "app"
    When "data.k8s.admission.response" is evaluated
    Then the response is {"uid":"705ab4f5-6393-11e8-b7cc-42010a800002","allowed":false,"status":{"message":"container \"app\" must not be privileged"}}

  @K8S-003 @p0 @PAR-INT-02 @in-process @gate @new
  Scenario: K8S-003 - Reject privileged containers
    Given the fixture with securityContext.privileged true on container "app"
    When "data.k8s.admission.deny" is evaluated
    Then deny is exactly {"container \"app\" must not be privileged"}

  @K8S-004 @p0 @PAR-INT-02 @in-process @gate @new
  Scenario: K8S-004 - Require non-root container user
    Given the fixture with securityContext.runAsNonRoot removed from container "app"
    When "data.k8s.admission.deny" is evaluated
    Then deny is exactly {"container \"app\" must set securityContext.runAsNonRoot to true"}

  @K8S-005 @p0 @PAR-INT-02 @in-process @gate @new
  Scenario: K8S-005 - Reject unauthorized host networking
    Given the fixture with spec.hostNetwork true
    When "data.k8s.admission.deny" is evaluated
    Then deny is exactly {"pod must not use hostNetwork"}

  @K8S-006 @p0 @PAR-INT-02 @in-process @gate @new
  Scenario: K8S-006 - Reject unauthorized hostPath mounts
    Given the fixture with a volume "host" of hostPath {"path":"/var/run"}
    When "data.k8s.admission.deny" is evaluated
    Then deny is exactly {"volume \"host\" must not use hostPath"}

  @K8S-007 @p0 @PAR-INT-02 @in-process @gate @new
  Scenario: K8S-007 - Require CPU and memory limits
    Given the fixture with resources.limits.memory removed from container "app"
    When "data.k8s.admission.deny" is evaluated
    Then deny is exactly {"container \"app\" must set resources.limits.cpu and resources.limits.memory"}

  @K8S-008 @p0 @PAR-INT-03 @in-process @gate @new
  Scenario: K8S-008 - Require approved container registries
    Given the fixture with image "docker.io/library/nginx@sha256:<64 hex>" on container "app"
    When "data.k8s.admission.deny" is evaluated
    Then deny is exactly {"image \"docker.io/library/nginx@sha256:<64 hex>\" is not from an approved registry"}

  @K8S-009 @p0 @PAR-INT-03 @in-process @gate @new
  Scenario: K8S-009 - Reject latest image tags
    Given the fixture with image "registry.example.test/app:latest" on container "app"
    When "data.k8s.admission.deny" is evaluated
    Then deny has exactly 2 messages
    And deny contains "image \"registry.example.test/app:latest\" must not use the latest tag"

  @K8S-010 @p0 @PAR-INT-03 @in-process @gate @new
  Scenario: K8S-010 - Require image digest
    Given the fixture with image "registry.example.test/app:1.2.3" on container "app"
    When "data.k8s.admission.deny" is evaluated
    Then deny is exactly {"image \"registry.example.test/app:1.2.3\" must be pinned by digest"}

  @K8S-011 @p0 @PAR-INT-04 @in-process @gate @new
  Scenario: K8S-011 - Require mandatory resource labels
    Given the fixture with label "owner" removed
    When "data.k8s.admission.deny" is evaluated
    Then deny is exactly {"missing required label \"owner\""}

  @K8S-012 @p0 @PAR-INT-04 @in-process @gate @new
  Scenario: K8S-012 - Require mandatory annotations
    Given the fixture with annotation "example.test/cost-center" removed
    When "data.k8s.admission.deny" is evaluated
    Then deny is exactly {"missing required annotation \"example.test/cost-center\""}

  @K8S-013 @p0 @PAR-INT-04 @in-process @gate @new
  Scenario: K8S-013 - Validate namespace restrictions
    Given the fixture with request.namespace and metadata.namespace set to "kube-system"
    When "data.k8s.admission.deny" is evaluated
    Then deny is exactly {"namespace \"kube-system\" is reserved"}

  @K8S-014 @p0 @PAR-INT-04 @in-process @gate @new
  Scenario: K8S-014 - Validate service account restrictions
    Given the fixture with serviceAccountName "default", and a second fixture with serviceAccountName removed
    When "data.k8s.admission.deny" is evaluated for each
    Then both give exactly {"pod must not use the \"default\" service account"}

  @K8S-015 @p0 @PAR-INT-05 @in-process @gate @new
  Scenario: K8S-015 - Validate RBAC resource definitions
    Given an AdmissionReview for ClusterRole "admin-all" with a rule of verbs ["*"] on resources ["*"], and a ClusterRole "reader" with verbs ["get","list"] on ["pods"]
    When "data.k8s.admission.deny" is evaluated for each
    Then "admin-all" gives exactly {"ClusterRole \"admin-all\" grants wildcard verbs on wildcard resources"}
    And "reader" gives the empty set

  @K8S-016 @p0 @PAR-INT-05 @in-process @gate @new
  Scenario: K8S-016 - Validate ingress configuration
    Given an AdmissionReview for Ingress "web" with host "web.other.test" and no tls, and one with host "web.example.test" and tls
    When "data.k8s.admission.deny" is evaluated for each
    Then the first gives exactly {"ingress \"web\" host \"web.other.test\" is not under an allowed domain", "ingress \"web\" must define tls"}
    And the second gives the empty set

  @K8S-017 @p0 @PAR-INT-05 @in-process @gate @new
  Scenario: K8S-017 - Validate network policy configuration
    Given an AdmissionReview for NetworkPolicy "allow-all" in "prod" whose spec.ingress contains an empty rule {}
    When "data.k8s.admission.deny" is evaluated
    Then deny is exactly {"NetworkPolicy \"allow-all\" must not allow ingress from all sources"}
    And a NetworkPolicy whose ingress rule has a podSelector gives the empty set

  @K8S-018 @p0 @PAR-INT-05 @in-process @gate @new
  Scenario: K8S-018 - Validate persistent volume requirements
    Given an AdmissionReview for PersistentVolume "pv1" with hostPath {"path":"/data"}
    When "data.k8s.admission.deny" is evaluated
    Then deny is exactly {"PersistentVolume \"pv1\" must not use hostPath"}
    And a PersistentVolume backed by a csi driver gives the empty set

  @K8S-019 @p0 @PAR-INT-05 @in-process @gate @new
  Scenario: K8S-019 - Validate storage class restrictions
    Given an AdmissionReview for PersistentVolumeClaim "data" with storageClassName "premium"
    When "data.k8s.admission.deny" is evaluated
    Then deny is exactly {"PersistentVolumeClaim \"data\" uses storage class \"premium\" which is not allowed"}
    And storageClassName "fast" gives the empty set

  @K8S-020 @p0 @PAR-INT-05 @in-process @gate @new
  Scenario: K8S-020 - Validate deployment replica requirements
    Given an AdmissionReview for Deployment "web" in namespace "prod" with spec.replicas 1
    When "data.k8s.admission.deny" is evaluated
    Then deny is exactly {"Deployment \"web\" in namespace \"prod\" must have at least 2 replicas"}
    And spec.replicas 2 gives the empty set

  @K8S-021 @p0 @PAR-INT-05 @in-process @gate @new
  Scenario: K8S-021 - Validate custom resources
    Given an AdmissionReview for kind "Database" group "db.example.test" version "v1" named "orders" with spec.backup.enabled false
    When "data.k8s.admission.deny" is evaluated
    Then deny is exactly {"Database \"orders\" must enable backups"}
    And a ConfigMap, a kind the policy does not know, gives the empty set

  @K8S-022 @p0 @PAR-INT-06 @in-process @gate @new
  Scenario: K8S-022 - Validate resource updates
    Given an UPDATE request whose oldObject has label owner "team-a" and whose object has owner "team-b"
    When "data.k8s.admission.deny" is evaluated
    Then deny is exactly {"label \"owner\" is immutable"}

  @K8S-023 @p0 @PAR-INT-06 @in-process @gate @new
  Scenario: K8S-023 - Validate resource deletion
    Given a DELETE request with object null and oldObject labelled protected "true", and the same request without the label
    When "data.k8s.admission.deny" is evaluated for each
    Then the protected one gives exactly {"Pod \"web\" is protected and cannot be deleted"}
    And the unprotected one gives the empty set and no evaluation error is raised

  @K8S-024 @p0 @PAR-INT-06 @in-process @gate @new
  Scenario: K8S-024 - Validate dry-run admission
    Given the compliant fixture and the privileged fixture, each with request.dryRun true
    When "data.k8s.admission.response" is evaluated for each
    Then each response equals the response for the same fixture with dryRun false

  @K8S-025 @p0 @PAR-INT-07 @E2E-P4-11 @container @ci-only @scope-gated
  Scenario: K8S-025 - Admission webhook timeout
    Given a kind cluster with OpaNet.Server as a validating webhook with timeoutSeconds 2, and a policy variant whose deny calls a loopback stub that sleeps 5 s
    When a compliant Pod is created in namespace "guarded"
    Then the API server stops waiting after about 2 s and applies the webhook's failurePolicy

  @K8S-026 @p0 @PAR-INT-07 @container @ci-only @scope-gated
  Scenario: K8S-026 - Fail-open configuration
    Given the K8S-025 setup with failurePolicy Ignore
    When a compliant Pod is created while the webhook times out
    Then the Pod is admitted

  @K8S-027 @p0 @PAR-INT-07 @container @ci-only @scope-gated
  Scenario: K8S-027 - Fail-closed configuration
    Given the K8S-025 setup with failurePolicy Fail
    When a compliant Pod is created while the webhook times out
    Then the Pod is rejected with the API server's webhook timeout error

  @K8S-028 @p0 @PAR-NET-01 @process @ci-only @planned @scope-gated
  Scenario: K8S-028 - Webhook certificate rotation
    Given OpaNet.Server over HTTPS with --tls-cert-file, --tls-private-key-file and --tls-cert-refresh-period 100ms
    When the certificate files are replaced with a new serial, then with an empty file, then with the original
    Then new connections see the new serial within 10 s, the empty file keeps the previous certificate, and the original returns

  @K8S-029 @p0 @PAR-INT-07 @container @ci-only @scope-gated
  Scenario: K8S-029 - Admission availability during rolling upgrade
    Given OpaNet.Server with 2 replicas and a PodDisruptionBudget minAvailable 1 serving the admission policy
    When "kubectl rollout restart" runs while 100 Pod creations, half privileged, are submitted
    Then every compliant Pod is admitted, every privileged Pod is denied with "container \"app\" must not be privileged", and no request fails with a webhook-unavailable error

  @K8S-030 @p0 @PAR-INT-08 @in-process @gate @new
  Scenario: K8S-030 - Detect existing noncompliant resources
    Given replicated Pods added with AddData at "kubernetes/pods": prod/web compliant, prod/batch with container "worker" privileged, dev/tool compliant
    When "data.k8s.audit.violations" is evaluated with no input
    Then the result is exactly [{"namespace":"prod","name":"batch","message":"container \"worker\" must not be privileged"}]
    And after rebuilding the engine with prod/batch fixed the result is []
