@story-harness:IMPLEMENT-E2E-USING- @phase-network-host-telemetry-and-store-actions-h4 @stage-opa-port-gate-step-bindings @setup-compose @e2e
Feature: network_host_telemetry_and_store_actions_h4_opa_port_gate_step_bindings
    OPA Port Gate Step Bindings, Stage 5.8 of Phase "Network Host Telemetry and Store Actions H4" (story
    harness:IMPLEMENT-E2E-USING-, D-41 (c), (d), (e), D-45 (b)). Stage 5.8 bound the last undefined steps of three @gate
    scenarios of the OPA-port story (harness-PORT-OPA-TO-.NET): the compile-diagnostics step of "completion on broken file",
    the six NotReadyTarget steps of "M0 NotReadyTarget reports zero passing without failing the gate" and the
    "... raises a ..." step of "schema $ref". Each of those scenarios runs here as a nested run of this project: --no-build
    in this configuration, -p:OpaNetRunE2E=true on the command line (never as an environment variable), a --filter on the
    one generated test and its own results folder (a TempDirFixture under OPANET_E2E_FS_ROOT when set, else the OS temp
    directory). Its TRX result must be Passed, its Reqnroll trace must name every step of the scenario, read from the
    checkout's .feature, in order and each "-> done", and the evidence the scenario logs (the completion labels, the
    conformance.* metric lines, the type and the rego_type_error) is checked again from that trace.
    Gate provisioning: no docker, no opa binary, no network and no secret. The language server talks over an in-memory
    pipe, the corpus and the schema are embedded resources. The full-run TRX (service:vstest-trx) is
    .forge/e2e-full/e2e-full.trx, written only by the stage's local full run (D-41 (e)), which keeps the previous file in
    place; the stage agent writes the time just before that run to .forge/e2e-full/recorded-start.txt (D-45 (b)). A reader
    in a later run requires the TRX's TestRun/Times/@start at or after that time. Inside the full run itself, whose results
    folder is .forge/e2e-full, the file is still the previous full run's (vstest overwrites it when the run ends), so its
    start must precede the recorded time, and the agent's post-run read covers the new file. The reader always leaves its
    own result out of the every-result check (D-45 (b)) and counts each UnitTestResult outcome, never the Counters
    notExecuted attribute (D-41 (c)). A hosted leg (GitHub Actions or Azure Pipelines), which has no .forge folder, reports
    that one scenario Inconclusive, never Passed; verify-gate-legs.ps1 checks the leg's own TRX after the run. Anywhere
    else a missing file fails the scenario. Nothing else skips.

    @in-process @gate
    Scenario: Completion on a broken file runs to its end
        Given the IntelliSense feature's "completion on broken file" with the new compile-diagnostics binding "the compile debounce elapses and the compile publishDiagnostics for the document has arrived"
        When it runs in "OpaNet.E2E.Tests" with "-p:OpaNetRunE2E=true"
        Then it is "Passed"
        And its trace names every step of the scenario in order, each "-> done", and no step is undefined
        And the trace shows a compile publishDiagnostics for "file:///workspace/e2e/broken.rego" before the completion request
        And the completion items it lists include "broken, allow, count, concat, input, data"
        And no completion item it lists is labelled "x"

    @in-process @gate
    Scenario: NotReadyTarget reports zero passing without failing the gate
        Given the conformance-runner feature's "M0 NotReadyTarget reports zero passing without failing the gate" with the new conformance-runner bindings over the embedded corpus
        When it runs in "OpaNet.E2E.Tests" with "-p:OpaNetRunE2E=true"
        Then it is "Passed"
        And its trace names every step of the scenario in order, each "-> done", and no step is undefined
        And its log holds the whole lines "conformance.pass_count=0, conformance.fail_count=0, conformance.unsupported_count=0"
        And its logged "conformance.case_count" is positive and equals the sum of "conformance.inconclusive_count, conformance.excluded_count, conformance.skipped_count"
        And every case that is not excluded or skipped is Inconclusive "engine_not_ready", the reason of NotReadyTarget

    @in-process @gate
    Scenario: A schema $ref types a rule and rejects a mismatched comparison
        Given the type-checker feature's "schema $ref" with the new schema binding over the embedded schema "user-ref.schema.json"
        When it runs in "OpaNet.E2E.Tests" with "-p:OpaNetRunE2E=true"
        Then it is "Passed"
        And its trace names every step of the scenario in order, each "-> done", and no step is undefined
        And the embedded schema's input type is "object<user: object<age: number, name: string>>"
        And its log holds "type(data.authz.p)=string"
        And its log holds a "rego_type_error" whose message contains "match error"

    @service:vstest-trx @gate
    Scenario: No gate scenario of the E2E suite is left unbound
        Given ".forge/e2e-full/e2e-full.trx", the TRX of the stage's local full run of "OpaNet.E2E.Tests" with "-p:OpaNetRunE2E=true"
        And its "TestRun/Times/@start" is at or after the time recorded in ".forge/e2e-full/recorded-start.txt" just before that run
        When the stage agent reads each UnitTestResult
        Then the TRX holds a result for every test class of "OpaNet.E2E.Tests"
        And every outcome other than this scenario's own is "Passed"
        And no result message contains "No matching step definition"
        And each of these scenarios has exactly one result, "Passed"
            | scenario                                                        |
            | completion on broken file                                       |
            | M0 NotReadyTarget reports zero passing without failing the gate |
            | schema $ref                                                     |
