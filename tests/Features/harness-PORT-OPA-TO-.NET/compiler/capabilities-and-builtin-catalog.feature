@story-harness:PORT-OPA-TO-.NET @phase-compiler @stage-capabilities-and-builtin-catalog @setup-inline @e2e
Feature: Capabilities and Builtin Catalog
    Stage 3.1 of Phase "Compiler": the pinned OPA 1.23.0 capabilities profile is loaded from the capabilities.json
    embedded in OpaNet.Compiler, the BuiltinCatalog resolves builtin declarations by name, the supported profile is the
    intersection of the pinned builtins with the implemented names (D12, C-12), and missing builtins are reported as a
    sorted list. Everything is in-process; the vendored testdata/opa-1.23.0/capabilities.json is the oracle.

    @pinned @in-process @gate
    Scenario: pinned instance
        Given the pinned capabilities profile Capabilities.Opa_1_23_0
        When the profile is inspected
        Then it has 207 builtins
        And its builtin names equal the names in the vendored OPA 1.23.0 capabilities.json
        And it has exactly these features
            | feature          |
            | keywords_in_refs |
            | rego_v1          |
            | rego_v2          |
            | rego_v2_import   |
            | template_strings |
        And BuiltinCatalog.Opa_1_23_0 resolves "count" to exactly one argument
        And that argument accepts any of string, array, set and object
        And the result type of "count" is number
        And the catalog does not resolve "Count" or "not_a_builtin"

    @supported @in-process @gate
    Scenario: supported profile is an intersection
        Given the implemented builtin names
            | name          |
            | count         |
            | plus          |
            | not_a_builtin |
        When CreateSupported runs
        Then the supported profile contains exactly these builtins
            | name  |
            | count |
            | plus  |
        And the supported profile has all five OPA 1.23.0 features
        And the supported builtin "count" is the same descriptor as in the pinned catalog
        And the supported catalog does not resolve "not_a_builtin"

    @missing @in-process @gate
    Scenario: missing builtins are reported
        Given the pinned capabilities profile Capabilities.Opa_1_23_0
        And the registry builtin names
            | name  |
            | count |
        When FindMissingBuiltins runs
        Then it returns 206 names
        And the names are sorted ordinally without duplicates
        And the names include "crypto.sha256"
        And the names exclude "count"
        And the names equal every pinned builtin name except "count"
