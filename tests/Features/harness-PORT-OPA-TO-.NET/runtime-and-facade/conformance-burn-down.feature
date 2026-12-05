@story-harness:PORT-OPA-TO-.NET @phase-runtime-and-facade @stage-conformance-burn-down @setup-inline @e2e
Feature: Conformance Burn Down
    Stage 4.6 of Phase "Runtime and Facade": the whole embedded OPA 1.23.0 corpus runs through the public facade
    (FacadeConformanceTarget) and the A5 gate holds: every case is passed, excluded with an exclusions.json reason,
    classified "unsupported_builtin: <name>", or skipped upstream (skip: true); zero cases fail and the counts are
    logged. The A6 differential set, evaluated through the facade, equals the committed `opa eval --format json`
    goldens (goldens/eval.tar.gz, generated off-gate by scripts/regen-goldens.ps1). Corpus, exclusions and goldens
    are embedded; clock and randomness are injected; no network, clock or DNS is touched.

    @A5 @in-process @gate
    Scenario: A5 conformance gate
        Given the full embedded conformance corpus with its embedded exclusions.json
        And the burn-down conformance target is the public facade
        When every corpus case runs through the facade conformance target
        Then zero corpus cases fail through the facade
        And every corpus case is passed, excluded with an exclusions.json reason, unsupported_builtin, or upstream-skipped
        And every excluded corpus case has a non-blank exclusions.json reason and owner
        And every unsupported corpus case names a builtin outside the facade capabilities
        And at least one corpus case passes through the facade
        And the burn-down log contains the pass, excluded and unsupported counts

    @in-process @gate
    Scenario: unsupported classification
        Given the full embedded conformance corpus with its embedded exclusions.json
        And the corpus case that calls "crypto.sha256"
        And that corpus case has no exclusions.json entry
        And the facade capabilities do not contain the builtin "crypto.sha256"
        When that corpus case runs through the facade conformance target
        Then the corpus case outcome is Unsupported with reason "unsupported_builtin: crypto.sha256"
        And a conformance summary of that corpus case counts 1 in unsupported_count and 0 in excluded_count

    @A6 @golden @gate
    Scenario: A6 differential results
        Given the committed opa eval goldens for the differential set
        And the differential goldens are not stale and cover every manifest policy
        When every differential policy is evaluated through the facade
        Then every differential result equals its opa eval golden

    @A6 @golden @gate
    Scenario: A6 differential comparison is not vacuous
        Given the committed opa eval goldens for the differential set
        And the differential golden for "numbers" has its first expression value replaced by the JSON '"tampered"'
        When every differential policy is evaluated through the facade
        Then the differential comparison reports a mismatch for "numbers"
