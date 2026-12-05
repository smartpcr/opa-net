@story-harness:PORT-OPA-TO-.NET @phase-runtime-and-facade @stage-public-facade-api @setup-inline @e2e
Feature: Public Facade API
    Stage 4.5 of Phase "Runtime and Facade": the public embedding surface
    RegoEngineBuilder -> RegoEngine -> PreparedQuery -> ResultSet (architecture.md 4.1, sequence S1). A host adds
    modules, builds, prepares a query and evaluates it; compile errors surface as RegoCompileException carrying OPA's
    codes and messages, an explicit capabilities profile the registry cannot fully implement fails fast with
    RegoConfigurationException (C-12), and every evaluation emits the contracted rego.eval span and
    opanet.eval.duration histogram on the "OpaNet.Rego" source and meter (A18, C-26). Everything runs in-process;
    no network, clock or DNS is touched.

    @s1-library-evaluation @in-process @gate
    Scenario: S1 library evaluation
        Given the facade module "authz.rego":
            """
            package authz

            import rego.v2

            allow if input.user.admin or not (input.user.suspended or input.user.locked)
            """
        When the facade engine is built
        And "data.authz.allow" is evaluated through the facade with input '{"user":{"admin":true}}'
        Then the facade ResultSet.Allowed is true
        And the facade ResultSet is not undefined
        And evaluating "data.authz.allow" with input '{"user":{"suspended":true}}' through the facade is undefined and not allowed

    @compile-failure-surface @in-process @gate
    Scenario: compile failure surface
        Given the facade module "x.rego":
            """
            package x

            p if { x > 1 }
            """
        When the facade engine is built
        Then a RegoCompileException is thrown
        And the compile exception carries exactly one error
        And that error has code "rego_unsafe_var_error" and message "var x is unsafe"

    @explicit-full-capabilities-fail-fast @in-process @gate
    Scenario: explicit full capabilities fail fast
        Given the facade module "authz.rego":
            """
            package authz

            import rego.v2

            allow if input.user.admin
            """
        And the facade builder is configured WithCapabilities(Capabilities.Opa_1_23_0)
        When the facade engine is built
        Then a RegoConfigurationException is thrown with code "opanet_missing_builtins"
        And the exception lists exactly the OPA 1.23.0 builtins the default registry does not implement
        And the same module builds with the default capabilities

    @a18-engine-telemetry @in-process @gate
    Scenario: A18 engine telemetry
        Given the facade module "authz.rego":
            """
            package authz

            import rego.v2

            allow if input.user.admin or not (input.user.suspended or input.user.locked)
            """
        And the facade engine is built
        And an ActivityListener and a MeterListener are attached to "OpaNet.Rego"
        When "data.authz.allow" is evaluated through the facade with input '{"user":{"admin":true}}'
        Then exactly one "rego.eval" activity is observed for the evaluation
        And exactly one "opanet.eval.duration" measurement tagged "outcome" = "ok" is observed for the evaluation
