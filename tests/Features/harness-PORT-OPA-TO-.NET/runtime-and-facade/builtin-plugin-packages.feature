@story-harness:PORT-OPA-TO-.NET @phase-runtime-and-facade @stage-builtin-plugin-packages @setup-inline @e2e
Feature: Builtin Plugin Packages
    Stage 4.4 of Phase "Runtime and Facade": the crypto, net, GraphQL and JSON Schema builtins live in four plug-in
    packages (OpaNet.Builtins.Crypto, .Net, .GraphQL, .JsonSchema) that depend on OpaNet.Runtime, never the reverse.
    In this story the AddXxxBuiltins extensions register nothing, so the supported capabilities profile is unchanged.
    Everything runs in-process; the Net plug-in gets an injected HttpMessageHandler and IDnsResolver that fail the
    scenario if touched, so no network or DNS is used.

    @plugins-add-nothing @in-process @gate
    Scenario: plug-ins add nothing yet
        Given a builtin registry built from the default builtins only
        And a builtin registry built from the default builtins plus all four AddXxxBuiltins calls
        When Capabilities.CreateSupported is computed for both registries
        Then both registries expose the same builtin names
        And the two supported profiles are equal
        And the supported profile is not empty
        And the injected network seams were never touched

    @plugins-add-nothing @in-process @gate
    Scenario: plug-ins on an empty builder add nothing
        Given a builtin registry built from an empty builder plus all four AddXxxBuiltins calls
        Then the plug-in registry has no builtins
        And its supported profile equals the profile of the empty registry

    @runtime-independent @in-process @gate
    Scenario: runtime does not depend on plug-ins
        Given the built OpaNet.Runtime assembly
        When its referenced assemblies are listed
        Then none of these plug-in assemblies appears:
            | assembly                   |
            | OpaNet.Builtins.Crypto     |
            | OpaNet.Builtins.Net        |
            | OpaNet.Builtins.GraphQL    |
            | OpaNet.Builtins.JsonSchema |
        And each of those plug-in assemblies references OpaNet.Runtime as its only engine assembly
