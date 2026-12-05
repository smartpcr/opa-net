@story-harness:PORT-OPA-TO-.NET @phase-compiler @stage-rego-v2-compiler-semantics @setup-inline @e2e
Feature: Rego V2 Compiler Semantics
    Stage 3.4 of Phase "Compiler": the v2 `not` rewrite (RewriteNegationV2) applies per module, by each module's own
    Rego version, inside one compilation (C-6); variables bound inside an `and`/`or` operand never bind outward (C-4);
    and every `import rego.v2` corpus case asserting a compile error matches OPA. Everything runs in-process through
    CompilerPipeline.CreateDefault on the pinned Capabilities.Opa_1_23_0 profile; modules are parsed at the V1 baseline
    and `import rego.v2` raises a module to V2. The corpus and exclusions.json are embedded in OpaNet.Conformance.

    @negation @A3 @S2 @in-process @gate
    Scenario: per-module negation rewrite
        Given module "a.rego" in package "a" with "import rego.v2" and the rule "deny if not count(input.user.roles) > 0"
        And module "b.rego" in package "b" with the rule "deny if not count(input.user.roles) > 0"
        When the v2 semantics modules are compiled together
        Then module "a.rego" has Rego version "V2" and module "b.rego" has Rego version "V1"
        And the v2 semantics compilation raises no error
        And stage "RewriteNegationV2" ran during the v2 semantics compilation
        And the "deny" body of module "a.rego" is a single implicit-body not wrapper around the non-negated comparison
        And the "deny" body of module "b.rego" has no not wrapper and keeps exactly 1 negated expression

    # The plan's literal input `p if { x := 1 or true; x > 0 }` is the first example. OPA 1.23.0 rejects a `:=` placed
    # directly in an implicit operand in RewriteLocalVars, before the safety check runs. Its outcome is therefore
    # rego_compile_error, as documented upstream (docs/docs/policy-reference/keywords/logical.md at tag v1.23.0, table
    # "Explicit bodies": `x := 1 or input.b` -> rego_compile_error "cannot assign vars inside implicit or operand").
    # rego_unsafe_var_error for `x` is raised for every form that does reach the safety check: an `=` unification
    # or a braced `:=` in an operand, used outside it. The remaining rows are that upstream table, verbatim.
    @no-outward-binding @A3 @in-process @gate
    Scenario Outline: no outward binding
        Given a V2 module "m.rego" with the rule "<rule>"
        When the v2 semantics modules are compiled together
        Then the v2 semantics outcome is "<code>" with message "<message>" at "m.rego" row 3

        Examples: plan acceptance input and its outward-use variants
            | rule                                    | code                  | message                                         |
            | p if { x := 1 or true; x > 0 }          | rego_compile_error    | cannot assign vars inside implicit or operand  |
            | p if { x = 1 or true; x > 0 }           | rego_unsafe_var_error | var x is unsafe                                 |
            | p if { { x := 1 } or true; x > 0 }      | rego_unsafe_var_error | var x is unsafe                                 |
            | p if { x := 1 and true; x > 0 }         | rego_compile_error    | cannot assign vars inside implicit and operand |
            | p if { true and { x := 1; x > 0 }; x > 0 } | rego_unsafe_var_error | var x is unsafe                              |
            | p if { x := input.n; x > 1 } or input.force | none              |                                                 |

        Examples: upstream OPA 1.23.0 logical.md explicit-bodies table
            | rule                              | code                  | message                                        |
            | p if { x := 1 or input.b }        | rego_compile_error    | cannot assign vars inside implicit or operand |
            | p if { x = 1 or input.b }         | rego_unsafe_var_error | var x is unsafe                                |
            | p if { {x := 1} or input.b }      | none                  |                                                |
            | p if { {x := 1} and x == 1 }      | rego_unsafe_var_error | var x is unsafe                                |

    @corpus @A3 @in-process @gate
    Scenario: v2 compile cases
        Given every discovered "import rego.v2" corpus case asserting a compile error
        When each v2 case is compiled through the default CompilerPipeline
        Then each v2 case matches want_error_code and want_error and none is excluded
        And every corpus module importing rego.v2 is compiled at Rego version V2
        And every other v2 corpus case compiles without a compile error
        And the v2 classifier is not vacuous on these control cases
            | module                                                       | want_error_code       | want_error                                    | outcome         |
            | package x\nimport rego.v2\np if { { x := 1 } or true; x > 0 }\n | rego_unsafe_var_error | var x is unsafe                               | error_text_pass |
            | package x\nimport rego.v2\np if { x := 1 or true; x > 0 }\n     | rego_compile_error    | cannot assign vars inside implicit or operand | error_text_pass |
            | package x\nimport rego.v2\np if { x := 1 or true; x > 0 }\n     | rego_compile_error    |                                               | code_pass       |
            | package x\nimport rego.v2\np if { { x := 1 } or true; x > 0 }\n | rego_unsafe_var_error | var y is unsafe                               | fail            |
            | package x\nimport rego.v2\np if { { x := 1 } or true; x > 0 }\n | rego_compile_error    |                                               | fail            |
            | package x\nimport rego.v2\np if { x := input.n; x > 1 } or input.force\n | rego_compile_error |                                     | fail            |
