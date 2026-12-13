@story-harness:IMPLEMENT-E2E-USING- @phase-corpus-and-golden-actions-h2 @stage-conformance-and-golden-drivers @setup-compose @e2e
Feature: corpus_and_golden_actions_h2_conformance_and_golden_drivers
    Conformance and Golden Drivers, Stage 3.3 of Phase "Corpus and Golden Actions H2" (story harness:IMPLEMENT-E2E-USING-).
    ConformanceDriver backs conformance.run: it reaches OpaNet.Conformance.Core only through IProductHost.RunConformance,
    implemented in OpaNet.Acceptance.ProductBridge (D-26 (d)), and a source whose testdata is not vendored fails the step
    naming it, as does a golden.compare step naming a golden that does not exist. GoldenDriver backs golden.compare over GoldenSet and GoldenComparer: a mismatch is capture data
    (match false with a diff), never an exception, and bytes are compared raw unless the step lists normalize.
    Gate provisioning: no docker, no opa binary and no network. The real case.*, conformance.run, golden.compare and
    syntax.format handlers run in the test process, loaded from OpaNet.Acceptance.UnitTest's output folder; the corpus
    and the opa 1.23.0 goldens (generated off-gate by scripts/regen-goldens.ps1) are embedded resources, so the goldens
    alone carry the "same as OPA" claim. Every capture is checked against the action catalog. Nothing skips.
    ES-3.04 names REGO-001, whose categories (eqexpr, evaltermexpr, comparisonexpr) are run as REGO-001 runs them and
    must all pass. None of their cases is in exclusions.json, so they cannot show that the driver and the runner apply
    the same exclusions; "refheads", two of whose cases exclusions.json excludes, stands in for that leg.
    ES-3.05 names PAR-004, so its golden is PAR-004's opa fmt golden, the tab-indented module with a line comment and
    blank lines (withkeyword/test-with-function-mocks-issue-5299/3/0.rego).

    @in-process @gate @ES-3.04
    Scenario: conformance.run agrees with the runner on REGO-001's categories
        Given a case begun for "conformance-rego-001"
        And REGO-001's corpus categories "eqexpr", "evaltermexpr" and "comparisonexpr", which exclusions.json excludes no cases of
        When conformance.run runs the categories through IProductHost
        And ConformanceRunner runs the same cases directly in the product load context with the same exclusions
        Then the capture's fileCount, caseCount, pass, fail, excluded and unsupported equal the direct run's counts
        And the capture's failures name exactly the direct run's failed and inconclusive cases
        And every case passes, with fail, excluded and unsupported 0 as REGO-001 asserts

    @in-process @gate @ES-3.04
    Scenario: conformance.run agrees with the runner
        Given a case begun for "conformance-agrees"
        And the corpus category "refheads", which exclusions.json excludes cases of
        When conformance.run runs the categories through IProductHost
        And ConformanceRunner runs the same cases directly in the product load context with the same exclusions
        Then the capture's fileCount, caseCount, pass, fail, excluded and unsupported equal the direct run's counts
        And the capture's failures name exactly the direct run's failed and inconclusive cases
        And the capture's excluded count equals the category's exclusions.json entries

    @in-process @gate @ES-3.06
    Scenario: golden.compare mismatch is data, not an exception
        Given a case begun for "golden-mismatch"
        And the existing "cli" golden "eval-authz.json" with one byte changed at offset 2
        When golden.compare runs against the changed bytes
        Then the step succeeds with the capture match false
        And the diff names the first difference at byte 2

    @golden @gate @ES-3.05
    Scenario: golden.compare matches OPA output
        Given a case begun for "golden-fmt"
        And the opa 1.23.0 "fmt" golden "withkeyword/test-with-function-mocks-issue-5299/3/0.rego", fresh against its corpus input
        And the golden's corpus module is PAR-004's tab-indented module with a line comment and blank lines
        When syntax.format formats the golden's corpus module
        And golden.compare compares the formatted output with the golden without normalize
        Then the capture is match true with an empty diff
        And the formatted output is byte-identical to the committed golden

    @in-process @gate @ES-3.08
    Scenario: Missing source fails loudly
        Given a case begun for "missing-source"
        And no "integration" testdata is embedded in OpaNet.Conformance.Core
        When conformance.run runs with source "integration" and all true
        Then the step fails with ActionException.Failed naming "integration"
        And the failure is neither ActionException.Unsupported nor a match false capture
        When golden.compare runs for the missing "fmt" golden "no/such/0/0.rego"
        Then the step fails with ActionException.Failed naming "no/such/0/0.rego"
        And the failure is neither ActionException.Unsupported nor a match false capture
