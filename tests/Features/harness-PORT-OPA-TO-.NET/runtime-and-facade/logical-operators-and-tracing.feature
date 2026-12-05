@story-harness:PORT-OPA-TO-.NET @phase-runtime-and-facade @stage-logical-operators-and-tracing @setup-inline @e2e
Feature: Logical Operators and Tracing
    Stage 4.2 of Phase "Runtime and Facade": the evaluator's `not`, `and` and `or` nodes (C-4, C-6) and trace emission
    with its 50,000-event cap. Identical text negates differently at Rego v1 and v2, `or` short-circuits its right
    operand, every discovered corpus file importing rego.v2 passes through the evaluator with the skeleton builtins
    (no exclusion, skip or unsupported case), and a Full trace stops at exactly EvalOptions.DefaultMaxTraceEvents.
    Everything runs in-process on the pinned Capabilities.Opa_1_23_0 profile with an injected FakeClock and
    SeededRandom and the embedded corpus; no network, clock or DNS is touched.

    @s2-v1-vs-v2-not @in-process @gate
    Scenario: S2 v1 vs v2 not
        Given the logical-operators policy:
            """
            package neg

            deny if not count(input.user.roles) > 0
            """
        And the logical-operators input is '{"user":{}}'
        When "data.neg.deny" is evaluated with the module parsed at V2 and at V1
        Then at V2 the logical-operators result is true
        And at V1 the logical-operators result is undefined
        And with input '{"user":{"roles":[]}}' both V2 and V1 yield true

    @or-short-circuits @in-process @gate
    Scenario: or short-circuits
        Given a counting test builtin "t.count" declared in the capabilities profile
        And the logical-operators policy:
            """
            package x

            p if true or t.count()
            """
        When "data.x.p" is evaluated by the logical-operators evaluator
        Then the logical-operators result is true
        And "t.count" was invoked 0 times
        And with "false or t.count()" as the body "t.count" is invoked 1 time

    @a3-v2-corpus @in-process @gate
    Scenario: A3 v2 corpus
        Given every discovered corpus file importing rego.v2
        When each of their cases is run through the evaluator with the skeleton builtins
        Then no v2 case is excluded or skipped
        And every v2 case passes

    @trace-cap @in-process @gate
    Scenario: trace cap
        Given the logical-operators policy:
            """
            package x

            n := count([i | some i in numbers.range(1, 100000)])
            """
        When "data.x.n" is evaluated by the logical-operators evaluator with Trace = Full
        Then ResultSet.Trace holds exactly 50000 events
        And ResultSet.TraceTruncated is true
        And the logical-operators result is the number 100000
        And the same policy produces more than 50000 trace events when the cap is raised
