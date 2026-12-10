@story-harness:IMPLEMENT-E2E-USING- @phase-network-host-telemetry-and-store-actions-h4 @stage-telemetry-concurrency-and-store-drivers @setup-compose @e2e
Feature: network_host_telemetry_and_store_actions_h4_telemetry_concurrency_and_store_drivers
    Telemetry Concurrency and Store Drivers, Stage 5.5 of Phase "Network Host Telemetry and Store Actions H4" (story
    harness:IMPLEMENT-E2E-USING-). telemetry.listen and telemetry.collect keep only the spans of traces the case started
    (AD-12, R-13), or run an OTLP/HTTP receiver on a LoopbackHttpFixture; store.create, store.transact and store.contend
    drive the product's InMemoryStore and capture every product exception as data; engine.evalMany runs prepared
    queries concurrently with seeded cancellation; Evaluator runs each caller's work on its own pooled stack worker
    (D-24). Gate provisioning: no docker and no service. The built OpaNet.Acceptance binding and its Smartpcr.BddSuite
    runtime are loaded from OpaNet.Acceptance.UnitTest's output folder and the real case.*, telemetry.*, store.* and
    engine.* handlers run in-process; the OTLP receiver is Kestrel inside the test process on 127.0.0.1:0, fed by a real
    OpenTelemetry OTLP/HTTP exporter. The repo-tree scenario reads git's own merge of origin/main and HEAD; the build
    scenario checks that merged head out into a fresh --shared clone, as actions/checkout gives build-and-test a fresh
    tree, and runs build.yml's "dotnet restore OpaNet.sln" and "dotnet build OpaNet.sln --no-restore" there in this run's
    configuration, so it never writes over an assembly this run has loaded. The restore and build are offline (D-27 (d)):
    a NuGet.config outside the clone, passed as RestoreConfigFile, names this run's global packages folder as the only
    source, with NuGetAudit off. It checks every project.assets.json in the clone lists only that folder, the clone built
    the merge-tree's tree, every output carries the clone's commit and no output of this checkout changed, then runs the
    test projects on the clone's outputs as child dotnet test processes with the TRX logger. Those TRX are the scenario's
    evidence on whichever host runs it; it reads no hosted run (D-27 (a)), and the PR creator records the hosted legs in
    the PR body (D-27 (b)). Nothing skips.

    @in-process @gate
    Scenario: Telemetry ignores other cases' spans
        Given an AcceptanceRun with the cases "tel-a" and "tel-b" begun through "case.begin"
        And each case runs "telemetry.listen" and "engine.build" over the module "package p\nv := input.n\n"
        When both cases concurrently run "engine.eval" of "data.p.v" 3 times, case "tel-a" with n 0 and case "tel-b" with n 1
        And "telemetry.collect" runs in case "tel-a"
        Then the capture holds at least one span, including "rego.compile"
        And every returned span has a TraceId started by case "tel-a" and none started by case "tel-b"
        And "telemetry.collect" of span "rego.eval" in case "tel-a" returns 3 spans, all in traces case "tel-a" started
        And "telemetry.collect" in case "tel-b" returns only spans of traces case "tel-b" started
        And "case.end" ends every case with no leaks

    @service-loopback-http @gate
    Scenario: OTLP export reaches the receiver
        Given an AcceptanceRun with the case "otlp" begun through "case.begin"
        And "telemetry.listen" with otlp "http" captures a receiver endpoint on "http://127.0.0.1:" with a non-zero port
        And an engine built by "engine.build" over the module "package p\nv := input.n\n"
        And an OpenTelemetry OTLP/HTTP exporter of the case's "OpaNet.Rego" spans, configured to the receiver route "/v1/traces"
        When "engine.eval" of "data.p.v" with n 7 returns 7 and the exporter is flushed
        And "telemetry.collect" runs on the receiver
        Then the receiver journal holds exactly one "POST" "/v1/traces" with a non-empty body, matched by the route
        And the capture reports 1 request and the one decoded span "rego.eval" in a trace the case started
        And "case.end" ends every case with no leaks
        And the receiver is disposed

    @in-process @gate @ES-5.12
    Scenario: Writers on one path take turns and both commit
        Given an AcceptanceRun with the case "contend" begun through "case.begin"
        And "store.create" with data '{"counter": 0}'
        When "store.contend" runs on "/counter" with writers 2 and incrementsPerWriter 50
        Then the capture has writersCompleted 2, maxOpenWriters 1, exceptions 0 and final 100
        And the capture has exactly the catalog keys of "store.contend"
        And a new read transaction sees "/counter" at 100
        And no capture of the case carries an invented conflict
        And "case.end" ends every case with no leaks

    @in-process @gate
    Scenario: A StoreException is captured as data with its code
        Given an AcceptanceRun with the case "store-error" begun through "case.begin"
        And "store.create" with data '{"a": 1}'
        And "store.transact" op "beginWrite" opens the write transaction "W"
        When "store.transact" op "write" writes 2 to "/a/b" in "W"
        Then the step passes with ok false
        And the captured error has type "StoreException", code "storage_not_found_error" and a non-empty message
        And "case.end" ends every case with no leaks

    @in-process @gate
    Scenario: Concurrent evaluations each return their own result
        Given one Evaluator over the module "package x\n\np := input.n\n" and the query "data.x.p"
        When 4000 evaluations with distinct n run at parallelism 16
        Then every result equals its own n
        And more than one evaluation was in flight at once

    @in-process @gate
    Scenario: evalMany is deterministic under a seed
        Given an "engine.evalMany" step of 200 evaluations of "data.p.v" from engine "e1" swapping to "e2" with seed 3 and cancelRatio 0.25
        When it runs twice, each run in a new case that builds "e1" returning "r1" and "e2" returning "r2"
        Then each run reports total 200, swapAt 100, seed 3, mismatches 0 and errors 0, and saw both versions
        And each run's cancelPoints are non-empty, one per cancelled evaluation, and ok plus cancelled is 200
        And both runs return the same result multiset and the same cancellation points

    @service-repo-tree @gate
    Scenario: The Stage 5.5 head merges into main without conflict and keeps both sides
        Given the checked-out HEAD and "origin/main" resolved by git
        When "git merge-tree --write-tree origin/main HEAD" runs and the merged files are read from its tree
        Then the merge-tree exits 0 and reports no conflicted file
        And no merged file has a "<<<<<<<" or ">>>>>>>" line
        And the merged "tests/bdd/README.md" has the block openings "KeyMaterialDriver, StoreDriver, EngineDriver.EvalMany, TelemetryDriver" exactly once each, in that order, before the paragraph starting "Smartpcr.BddSuite 0.8.1 sets `request.Ref`"
        And the merged "IProductHost" declares "RunCli, PackBundle, WriteBundleFiles, ReadBundle, CreateStore"
        And the merged "OpaNetActions.Implemented" contains every entry of origin/main's set plus "telemetry.listen, telemetry.collect, engine.evalMany, store.create, store.transact, store.contend"
        And the built binding's "OpaNetActions.Implemented" contains those six Stage 5.5 actions

    @service-vstest-trx @gate
    Scenario: The merged head builds and every contract implementer compiles
        Given the checked-out HEAD and "origin/main" resolved by git
        And "git merge-tree --write-tree origin/main HEAD" reports no conflicted file
        When this host's leg of "build-and-test" checks the merged head out into a fresh clone and runs "dotnet restore OpaNet.sln" and then "dotnet build OpaNet.sln --no-restore" there in its configuration, offline with this run's global packages folder as the only source and NuGetAudit off
        Then the solution build exits 0 and its summary reports 0 errors
        And every obj/project.assets.json in the clone, "OpaNet.Acceptance.ProductBridge"'s included, lists only the global packages folder under project.restore.sources
        And the clone's commit has the merge-tree's tree, every output is inside the clone and no output of this checkout changed
        And the build wrote an output for every project "dotnet sln OpaNet.sln list" names, each stamped with the clone's commit
        And "ProductBridgeHost", "ThrowingProduct" and "RecordingProduct", loaded from the clone's outputs, each implement every IProductHost member, including "CreateStore, RunCli, PackBundle, WriteBundleFiles, ReadBundle"
        When the gate's dotnet test runs "OpaNet.Acceptance.UnitTest, OpaNet.Runtime.Tests, OpaNet.Acceptance.MsTest" on the clone's outputs with the TRX logger into a fresh results directory
        Then every run exits 0 and its TRX reports 0 failed out of at least 1 executed
        And every TRX tested the solution build's own output of its project
        And the TRX of "OpaNet.Runtime.Tests" reports "ConcurrentEvaluations_EachReturnTheirOwnResult, Evaluate_OnAReusedStackWorker_RunsUnderEachCallersExecutionContext" Passed
        And the TRX of "OpaNet.Acceptance.UnitTest" reports "Collect_TwoCasesEvaluatingConcurrently_EachSeesOnlyTheTracesItStarted, Listen_OtlpHttp_ARealEvaluationExportsExactlyOnePostWithItsSpan, Contend_TwoWritersOnTheSamePath_SerializeAndBothCommit, Transact_StoreException_IsCapturedAsDataWithItsCode, EvalMany_SeedThreeSwapAtHundred_TwoRunsReturnTheSameMultisetAndCancellationPoints" Passed
                And the evidence is those TRX alone: no command of the scenario ran "gh" or "git fetch", and every dotnet restore and build it ran named the offline NuGet.config