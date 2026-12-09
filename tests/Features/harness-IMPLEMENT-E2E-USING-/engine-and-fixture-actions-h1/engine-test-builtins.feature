@story-harness:IMPLEMENT-E2E-USING- @phase-engine-and-fixture-actions-h1 @stage-engine-test-builtins @setup-compose @e2e
Feature: engine_and_fixture_actions_h1_engine_test_builtins
    Engine Test Builtins, Stage 2.6 of Phase "Engine and Fixture Actions H1" (story harness:IMPLEMENT-E2E-USING-).
    engine.build customBuiltins reads each TestBuiltinSpec { name, decl, behavior, returns, message, sleepMs }, and the
    product bridge registers it through RegoEngineBuilder.ConfigureBuiltins and declares it in the engine's
    capabilities. A per-engine TestBuiltinProbe counts the entries; engine.eval cancelWhenBuiltinEntered cancels the
    evaluation once the named builtin is entered, and builtinCalls lists every test builtin, 0 when not called (D-17 (b)).
    Gate provisioning: no docker and no service. The built OpaNet.Acceptance binding, its Smartpcr.BddSuite runtime, the
    OpaNet.Acceptance.UnitTest helpers and the product closure beside them are loaded from OpaNet.Acceptance.UnitTest's
    output folder, and the real engine.build, engine.eval and case.* handlers run in-process; every capture is checked
    against the embedded catalog copy. Every evaluation that can block runs under a step budget, so a missed
    cancellation fails the step as timed out instead of hanging the run. REGO-014 builds its rule in package sc, so its
    rule is data.sc.p; the same rule in package x is evaluated as data.x.p too. The sleepMs scenario reads the checkout
    (service:repo-tree, read-only) and runs TestHygieneTests in-process from OpaNet.Syntax.Tests' own output folder.

    @in-process @gate
    Scenario: Cancel after a blocking builtin is entered
        Given an AcceptanceRun with no workspace root and no journal
        And case "cancel" begun through "case.begin"
        When "engine.build" runs with module "p.rego" and customBuiltins
            """
            package p
            allow if test.block()
            ---
            - { name: test.block, decl: { args: [], result: boolean }, behavior: block }
            """
        Then the "engine.build" capture has ok true, no errors and no missing builtins, and its profile declares "test.block"
        When "engine.eval" runs with "query: data.p.allow\ncancelWhenBuiltinEntered: test.block"
        Then the "engine.eval" capture has error.code "eval_cancel_error" and defined false
        And the "engine.eval" capture has builtinCalls "test.block" 1
        And the TestBuiltinProbe of engine "default" counts 1 entry into "test.block"
        And the "engine.eval" capture has exactly the catalog keys, in catalog order
        When "case.end" runs for case "cancel"
        Then the "case.end" capture reports disposed 1 and leaks "[]"
        And the run holds no live case

    @in-process @gate
    Scenario: Evaluation timeout cancels a blocking builtin
        Given an AcceptanceRun with no workspace root and no journal
        And case "timeout" begun through "case.begin"
        When "engine.build" runs with module "p.rego" and customBuiltins
            """
            package p
            allow if test.block()
            ---
            - { name: test.block, decl: { args: [], result: boolean }, behavior: block }
            """
        And "engine.eval" runs with "query: data.p.allow\ntimeoutMs: 100"
        Then the "engine.eval" capture has error.code "eval_cancel_error" and defined false
        And the "engine.eval" capture reports durationMs as a non-negative number, without asserting its value
        And the TestBuiltinProbe of engine "default" counts 1 entry into "test.block"
        When "case.end" runs for case "timeout"
        Then the "case.end" capture reports disposed 1 and leaks "[]"

    @in-process @gate
    Scenario: Short-circuited builtin is never called
        Given an AcceptanceRun with no workspace root and no journal
        And case "short-circuit" begun through "case.begin"
        When the "engine.build" setup step "short" of REGO-014 in "01-rego-language.yml" runs as written
        Then that step declares "t.count" with behavior "throw" and the rule "p if true or t.count()"
        And the "engine.build" capture has ok true, no errors and no missing builtins, and its profile declares "t.count"
        When "engine.eval" runs with "engine: short\nquery: data.sc.p"
        Then the "engine.eval" capture has value true, a null error and builtinCalls "t.count" 0
        And the TestBuiltinProbe of engine "short" counts 0 entries into "t.count"
        And the same rule and builtin in package "x", built as engine "x", gives "data.x.p" true with builtinCalls "t.count" 0
        When "case.end" runs for case "short-circuit"
        Then the "case.end" capture reports disposed 2 and leaks "[]"

    @in-process @gate
    Scenario: Return uses the literal or the zero value
        Given an AcceptanceRun with no workspace root and no journal
        And case "return" begun through "case.begin"
        When "engine.build" runs with module "p.rego" and customBuiltins
            """
            package p
            v := acme.lookup("k")
            n := t.count()
            ---
            - name: acme.lookup
              decl: { type: function, args: [{ type: string }], result: { type: string } }
              behavior: return
              returns: value-for-k
            - name: t.count
              decl: { args: [], result: number }
              behavior: return
            """
        Then the "engine.build" capture has ok true, no errors and no missing builtins, and its profile declares "acme.lookup"
        When "engine.eval" runs with "query: data.p.v"
        Then the "engine.eval" capture has defined true, value "value-for-k" and builtinCalls "acme.lookup" 1
        When "engine.eval" runs with "query: data.p.n"
        Then the "engine.eval" capture has defined true, the number 0 as its value and builtinCalls "t.count" 1
        When "case.end" runs for case "return"
        Then the "case.end" capture reports disposed 1 and leaks "[]"

    @in-process @gate
    Scenario: Unsupported builtin form fails the step
        Given an AcceptanceRun with no workspace root and no journal
        And case "unsupported" begun through "case.begin"
        When "engine.build" runs expecting a failure with module "p.rego" and customBuiltins
            """
            package p
            v := t.x(1)
            ---
            - { name: t.x, decl: { args: [number], result: number }, behavior: return, returns: 2 * x }
            """
        Then the step failed with ActionException.Failed naming "customBuiltins[0].returns" and "2 * x"
        And no engine "default" was registered on the case
        When "case.end" runs for case "unsupported"
        Then the "case.end" capture reports disposed 0 and leaks "[]"

    @repo-tree @gate
    Scenario: sleepMs never sleeps the thread
        Given the binding sources under "tests/bdd/bindings/dotnet" after this stage, including "OpaNet.Acceptance/Support/TestBuiltinSpec.cs", "OpaNet.Acceptance/Drivers/TestBuiltinProbe.cs", "OpaNet.Acceptance/Drivers/EngineDriver.cs" and "OpaNet.Acceptance.ProductBridge/TestBuiltins.cs"
        When TestHygieneTests runs in-process from the built "OpaNet.Syntax.Tests"
        Then every TestHygieneTests test method passes
        And HygieneScanner reports no "real-wait" finding under "tests/bdd/bindings/dotnet", and the allow-list excuses none there
        And a "sleepMs" builtin of 600000 ms is cancelled as "eval_cancel_error" once entered, so it waits on the evaluation's cancellation token
