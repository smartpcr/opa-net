@story-harness:PORT-OPA-TO-.NET @phase-runtime-and-facade @stage-evaluator-core @setup-inline @e2e
Feature: Evaluator Core
    Stage 4.1 of Phase "Runtime and Facade": the top-down Evaluator runs a compiled query against a compiled policy,
    an InMemoryStore and an optional input document. Partial sets serialize in sorted order, conflicting complete
    rules raise eval_conflict_error, a cancelled CancellationToken raises eval_cancel_error, `with` replaces input for
    one expression, and BuiltinRegistry.ValidateAgainst fails fast on a capabilities profile it does not cover.
    Everything runs in-process on the pinned Capabilities.Opa_1_23_0 profile with an injected FakeClock and
    SeededRandom; no network, clock or DNS is touched.

    @partial-set-ordering @in-process @gate
    Scenario: partial set ordering
        Given the evaluator-core policy:
            """
            package p

            s contains x if some x in input.xs
            """
        And the evaluator-core input is '{"xs":[3,1,2,1]}'
        When "data.p.s" is evaluated by the evaluator core
        Then the evaluator-core result is a set serialized as "[1,2,3]"

    @complete-rule-conflict @in-process @gate
    Scenario: complete rule conflict
        Given the evaluator-core policy:
            """
            package x

            p := 1 if true
            p := 2 if true
            """
        When "data.x.p" is evaluated by the evaluator core
        Then the evaluator core raises RegoEvalException "eval_conflict_error" with message "complete rules must not produce multiple outputs"
        And no evaluator-core result is returned

    @cancellation @in-process @gate
    Scenario: cancellation
        Given a test-only builtin "count" that waits on its CancellationToken
        And the evaluator-core policy:
            """
            package x

            p := count([1])
            """
        When "data.x.p" is evaluated by the evaluator core with a token cancelled after the builtin is entered
        Then the test-only builtin was entered before cancellation
        And the evaluator core raises RegoEvalException "eval_cancel_error" with message "caller cancelled query execution"
        And no evaluator-core result is returned

    @with-modifier @in-process @gate
    Scenario: with modifier
        Given the evaluator-core policy:
            """
            package x

            allow if input.user == "alice"
            """
        And the evaluator-core input is '{}'
        When 'data.x.allow with input.user as "alice"' is evaluated by the evaluator core
        Then the evaluator-core result is true
        And "data.x.allow" without the with modifier is undefined against the same input

    @registry-fails-fast @in-process @gate
    Scenario: registry fails fast
        Given a BuiltinRegistry containing only "count"
        When ValidateAgainst runs with Capabilities.Opa_1_23_0
        Then RegoConfigurationException is thrown with code "opanet_missing_builtins"
        And MissingBuiltins has 206 names including "crypto.sha256"
        And MissingBuiltins does not include "count"
