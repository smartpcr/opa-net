@story-harness:IMPLEMENT-E2E-USING- @phase-engine-and-fixture-actions-h1 @stage-engine-compile-and-syntax-drivers @setup-compose @e2e
Feature: engine_and_fixture_actions_h1_engine_compile_and_syntax_drivers
    Engine Compile and Syntax Drivers, Stage 2.3 of Phase "Engine and Fixture Actions H1" (story
    harness:IMPLEMENT-E2E-USING-). EngineDriver, CompileDriver and SyntaxDriver back engine.build, engine.eval,
    engine.dispose, compile.check and syntax.format: each calls RegoEngineBuilder, CompilerPipeline, Parser and
    Formatter through OpaNet.Acceptance.ProductBridge in the product load context, reports product errors as data, and
    adapts the case's ServiceSeams one to one to the product's BuiltinServices (D-16), so no engine reads the real clock.
    Gate provisioning: no docker and no service. The built OpaNet.Acceptance binding, its Smartpcr.BddSuite runtime, the
    OpaNet.Acceptance.UnitTest helpers (FakeActionRequest, CatalogShape) and the product closure beside them ("product/")
    are loaded from OpaNet.Acceptance.UnitTest's output folder, and the real OpaNetActions handlers run in-process;
    every capture is checked against the embedded catalog copy. No scenario writes a file, so the run gets neither
    OPANET_E2E_FS_ROOT nor OPANET_ACCEPTANCE_JOURNAL and its fake cases never reach the acceptance journal.
    time.now_ns() is not in the product yet (PG-08), so the clock seam is proven by its reads; print statements cannot
    be enabled through the facade yet (PG-17), so print() is erased at compile time and printOutput stays empty.

    @in-process @gate @ES-2.06 @ES-2.07
    Scenario: Build and evaluate a module in memory
        Given an AcceptanceRun with no workspace root and no journal
        And case "build-eval" begun through "case.begin"
        When "engine.build" runs with module "p.rego" and "name: default"
            """
            package p
            allow if input.x == 1
            """
        And "engine.eval" runs with "query: data.p.allow\ninput: { x: 1 }"
        Then the "engine.build" capture has ok true, name "default", errorCount 0 and no missing builtins
        And the "engine.eval" capture has defined true, value true, resultCount 1 and a null error
        And the "engine.build" and "engine.eval" captures have exactly the catalog keys, in catalog order
        And engine "default" runs on the default seams with seed 42 and a ScriptedClock fixed at ServiceSeams.DefaultInstant "2026-01-01T00:00:00Z", read 1 time
        And the product RegoEngine of engine "default" holds that ScriptedClock in its BuiltinServices, not NodaTime's SystemClock
        And "engine.eval" with "query: data.p.allow\ninput: { x: 2 }" has defined false
        And the ScriptedClock of engine "default" reports exactly 2 reads
        When "case.end" runs for case "build-eval"
        Then the "case.end" capture reports disposed 1 and leaks "[]"
        And the run holds no live case

    @in-process @gate @ES-2.03
    Scenario: Compile errors are captured as data
        Given an AcceptanceRun with no workspace root and no journal
        And case "compile-error" begun through "case.begin"
        When "compile.check" runs with module "p.rego"
            """
            package p

            allow if undefined_fn(1)
            """
        Then the "compile.check" step returned a capture and threw no exception
        And the "compile.check" capture has ok false and errorCount 1
        And its only error has code "rego_type_error", a message naming "undefined_fn" and row 3
        And the "compile.check" capture has exactly the catalog keys, in catalog order
        And "compile.check" of the same module with "undefined_fn(x) := x" added is ok with no errors
        When "case.end" runs for case "compile-error"
        Then the "case.end" capture reports disposed 0 and leaks "[]"

    @in-process @gate @ES-2.07
    Scenario: Seeded clock seam reaches the product
        Given an AcceptanceRun with no workspace root and no journal
        And case "seeded" begun through "case.begin"
        When "engine.build" runs with module "p.rego" and 'services: { seed: 7, clock: "2024-01-01T00:00:00Z" }'
            """
            package p
            allow if input.x == 1
            """
        Then the "engine.build" capture has ok true, name "default", errorCount 0 and no missing builtins
        And engine "default" runs on seams with seed 7, clock "2024-01-01T00:00:00Z" and a ScriptedClock read 0 times
        And the product RegoEngine of engine "default" holds that ScriptedClock in its BuiltinServices, not NodaTime's SystemClock
        When "engine.eval" runs 2 times with "query: data.p.allow\ninput: { x: 1 }"
        Then every "engine.eval" capture has value true
        And the ScriptedClock of engine "default" reports exactly 2 reads
        And the real clock was read 0 times
        When "case.end" runs for case "seeded"
        Then the "case.end" capture reports disposed 1 and leaks "[]"

    @in-process @gate
    Scenario: Print output stays empty
        Given an AcceptanceRun with no workspace root and no journal
        And case "print" begun through "case.begin"
        When "engine.build" runs with module "p.rego" and "services: { printSink: true }"
            """
            package p
            allow if {
              print("x")
            }
            """
        And "engine.eval" runs with "query: data.p.allow"
        Then the "engine.eval" capture has printOutput "[]" and value true
        And the CapturingPrintSink of engine "default" received no line
        And the value equals that of the same rule without the print call, built as engine "plain"
        And the same "engine.build" with "printStatements: true" fails the step naming "printStatements"
        When "case.end" runs for case "print"
        Then the "case.end" capture reports disposed 2 and leaks "[]"

    @in-process @gate @ES-2.08
    Scenario: Format round-trips
        Given an AcceptanceRun with no workspace root and no journal
        And case "format" begun through "case.begin"
        When "syntax.format" runs with source
            """
            package   p
            allow if {   input.x==1 }
            """
        And "syntax.format" runs again on the first "formatted" output
        Then the first "syntax.format" capture is changed, idempotent, has no errors and starts with "package p\n"
        And the second "formatted" output equals the first, byte for byte, and the second capture is not changed
        And both "syntax.format" captures have exactly the catalog keys, in catalog order
        When "case.end" runs for case "format"
        Then the "case.end" capture reports disposed 0 and leaks "[]"

    @in-process @gate
    Scenario: Disposed engine is released
        Given an AcceptanceRun with no workspace root and no journal
        And case "dispose" begun through "case.begin"
        And engines "gone" and "kept" built through "engine.build" with module "p.rego"
            """
            package p
            allow if input.x == 1
            """
        And "engine.eval" on engine "gone" with "query: data.p.allow\ninput: { x: 1 }" has value true
        When "engine.dispose" runs with "engine: gone"
        Then the "engine.dispose" capture has exactly the catalog keys, in catalog order
        And the "engine.dispose" capture reports disposed true, unreachable true and liveActivities 0
        And the case's resource stack holds exactly "engine kept"
        And "engine.eval" on engine "gone" fails the step naming "no engine named 'gone'"
        When "case.end" runs for case "dispose"
        Then the "case.end" capture reports disposed 1 and leaks "[]"
        And the run holds no live case
