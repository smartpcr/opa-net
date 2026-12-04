@story-harness:PORT-OPA-TO-.NET @phase-syntax @stage-ast-lowering-and-ast-json @setup-inline @e2e
Feature: AST Lowering and AST JSON
    Stage 2.3 of Phase "Syntax": AstLowerer lowers the lossless tree to the OPA AST and AstJsonWriter writes it as
    `opa parse --format json` 1.23.0 does (A2). A rule holding a syntax error is dropped with one diagnostic while its
    siblings still lower, and `# METADATA` blocks become Annotations with their schema bindings. Every input is in
    memory: the embedded OPA 1.23.0 corpus, the committed goldens/parse.tar.gz (generated off-gate by
    scripts/regen-goldens.ps1) or inline text. Nothing is provisioned.

    @A2 @golden @gate @E2E-P2-10
    Scenario: A2 AST equals OPA
        Given the committed opa parse goldens are not stale
        And every module of the embedded OPA 1.23.0 corpus keyed by its golden name
        When every corpus module is lowered and written with AstJsonWriter
        Then every parse golden has a corpus module
        And at least 2900 corpus modules were compared against their opa parse golden
        And the JSON of every corpus module is semantically equal to its committed opa parse golden
        And every corpus module that opa parse rejects fails to lower or to write

    @partial-lowering @in-process @gate
    Scenario Outline: partial lowering
        Given the Rego module
            """
            package p

            r1 := 1

            <rule2>

            r3 := 3
            """
        When the module is lowered
        Then a module is returned
        And the module contains exactly the rules "r1, r3"
        And exactly one error diagnostic is reported
        And the error diagnostic points into rule 2

        Examples:
            | rule2                  |
            | r2 if { x := }         |
            | r2 if { input.x == }   |
            | r2 := [1, 2,, 3]       |

    @schema-annotations @in-process @gate
    Scenario Outline: schema annotations
        Given the Rego module
            """
            package p

            # METADATA
            <schemas>
            allow if input.admin
            """
        When the module is lowered
        Then no diagnostic is reported
        And the module contains exactly the rules "allow"
        And the rule "allow" has one annotation with scope "rule"
        And that annotation's Schemas contains the path "input" bound to "schema.user"
        And the module's Annotations hold the same annotation

        Examples:
            | schemas                             |
            | # schemas: [{input: schema.user}]   |
            | # schemas:\n#   - input: schema.user |

    @schema-annotations @in-process @gate
    Scenario: schema annotation with an invalid schema reference is a diagnostic, not a binding
        Given the Rego module
            """
            package p

            # METADATA
            # schemas: [{input: user}]
            allow if input.admin
            """
        When the module is lowered
        Then exactly one error diagnostic is reported
        And the error diagnostic message contains "invalid schema reference"
        And the module contains exactly the rules "allow"
        And the rule "allow" has no annotation
