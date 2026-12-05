@story-harness:PORT-OPA-TO-.NET @phase-compiler @stage-type-checker-and-schemas @setup-inline @e2e
Feature: Type Checker and Schemas
    Stage 3.3 of Phase "Compiler": the CheckTypes stage types rules, refs and builtin calls against the active
    capabilities profile and, when a SchemaSet is supplied, types input from a JSON schema (local $refs resolved).
    Everything is in-process; schema fixtures are embedded resources and OPA 1.23.0's messages are the oracle.

    @capabilities @in-process @gate
    Scenario: builtin outside profile
        Given a capabilities profile that excludes "crypto.sha256"
        And a module "authz.rego" with the rule "p := crypto.sha256(\"a\")"
        When the module is compiled with that profile
        Then exactly one "rego_type_error" is raised at row 3
        And its message is "undefined function crypto.sha256"
        And the same module compiles without error under the pinned OPA 1.23.0 profile

    @schema @in-process @gate
    Scenario: schema typing
        Given the embedded schema "user-age.schema.json" as the input schema
        And a module "authz.rego" with the rule "p if input.user.age == \"x\""
        When the module is compiled with that schema
        Then exactly one "rego_type_error" is raised at row 3
        And its message is "match error"
        And its details are
            | detail         |
            | left  : number |
            | right : string |
        And the same module compiles without error when no schema is supplied

    @schema @ref @in-process @gate
    Scenario: schema $ref
        Given the embedded schema "user-ref.schema.json" whose "user" property is a $ref to "#/definitions/user"
        When it is added to a SchemaSet as the input schema
        Then the input schema type is "object<user: object<age: number, name: string>>"
        And a module "authz.rego" with the rule "p := input.user.name" compiled with that schema types "data.authz.p" as string
        And a module "authz.rego" with the rule "p if input.user.name == 1" compiled with that schema raises a "match error"
