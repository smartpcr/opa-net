@story-harness:PORT-OPA-TO-.NET @phase-foundations-and-harness @stage-conformance-runner @setup-compose @e2e
Feature: Conformance Runner
    Stage 1.3 of Phase "Foundations and Harness": the embedded OPA 1.23.0 corpus loads into ConformanceCase
    records, ResultComparer honours the YAML comparison flags, and ConformanceSummary discovers the v2 files
    from the modules and logs its metrics. Everything runs in-process against embedded resources.

    @S8 @A5 @in-process @gate @E2E-P1-08
    Scenario: every case enumerates
        Given the embedded corpus
        When ConformanceCaseLoader loads all files
        Then no file fails to deserialize
        And every file yields at least one case
        And every case id joins its file and note with "#" and is unique
        And the total case count is logged

    @S8 @A5 @in-process @gate @E2E-P1-08
    Scenario: M0 NotReadyTarget reports zero passing without failing the gate
        Given the embedded corpus
        And the conformance target is NotReadyTarget
        When every case runs through the conformance target
        Then there is exactly one outcome per loaded case
        And every case that is not excluded or skipped is Inconclusive "engine_not_ready"
        And no case is passed, failed or unsupported
        And the log contains "conformance.pass_count=0"
        And the log contains "conformance.fail_count=0"
        And the total case count is logged

    @S8 @in-process @gate @E2E-P1-10
    Scenario Outline: sort_bindings honoured
        Given a case with want_result rows "<want>"
        And the engine produced rows "<actual>"
        When ResultComparer compares them with sort_bindings <flag>
        Then the verdict is "<verdict>"

        Examples:
            | want    | actual  | flag  | verdict |
            | x=1,x=2 | x=2,x=1 | true  | pass    |
            | x=1,x=2 | x=2,x=1 | unset | fail    |
            | x=1,x=2 | x=1,x=2 | unset | pass    |

    @S8 @in-process @gate @E2E-P1-10
    Scenario Outline: strict_error text
        Given a case with want_error "<want>"
        And the engine failed with code "rego_unsafe_var_error" and message "1 error occurred: a.rego:3: rego_unsafe_var_error: var x is unsafe"
        When ResultComparer compares them with strict_error <flag>
        Then the verdict is "<verdict>"
        And the error text match is recorded as <matched>

        Examples:
            | want            | flag  | verdict | matched |
            | var x is unsafe | false | pass    | true    |
            | var x is unsafe | true  | pass    | true    |
            | var y is unsafe | false | fail    | false   |
            | var y is unsafe | true  | fail    | false   |

    @A3 @in-process @gate @E2E-P1-09
    Scenario: v2 discovery
        Given the embedded corpus
        When the conformance summary runs
        Then the discovered v2 file set is non-empty
        And the discovered v2 file set includes files under "logic_operators"
        And the discovered v2 file set includes files under "negation"
        And every discovered v2 file has a module importing "rego.v2"
        And the v2 file count is logged
