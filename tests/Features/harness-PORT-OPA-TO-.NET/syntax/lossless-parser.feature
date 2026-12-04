@story-harness:PORT-OPA-TO-.NET @phase-syntax @stage-lossless-parser @setup-inline @e2e
Feature: Lossless Parser
    Stage 2.2 of Phase "Syntax": the recursive-descent parser builds a lossless green/red tree over the lexer's
    tokens and trivia, follows the V2 operator precedence (or < and < not), never throws on broken input (it
    recovers with ErrorNode and reports rego_parse_error with OPA's message text), bounds its nesting depth, and
    reuses unchanged rule GreenNodes on an incremental reparse. Every input is in memory (embedded OPA 1.23.0
    corpus or inline text); nothing is provisioned. Upstream message texts were confirmed with `opa parse` 1.23.0.

    @A1 @in-process @gate
    Scenario: A1 lossless round trip
        Given every module of the embedded OPA 1.23.0 corpus
        When every corpus module is parsed at its V1 baseline
        Then printing every tree back from its tokens and trivia reproduces the module bytes exactly
        And every corpus module of a case that expects no parse error parses without diagnostics

    @A1 @in-process @gate
    Scenario: A1 lossless round trip through error recovery
        Given every module of the embedded OPA 1.23.0 corpus
        When every corpus module is parsed at the V2 baseline
        Then printing every tree back from its tokens and trivia reproduces the module bytes exactly

    @A2 @in-process @gate
    Scenario: v2 precedence
        Given the Rego source "allow if input.a or not input.b and input.c"
        When the Rego source is parsed at V2
        Then the parse reports no diagnostics
        And the root body expression is an "or" expression with left operand "input.a"
        And the right operand of the "or" is an "and" expression with right operand "input.c"
        And the left operand of the "and" is a negated expression of "input.b"

    @A4 @in-process @gate
    Scenario: broken input yields tree
        Given the Rego source "allow if {"
        When the Rego source is parsed at V2
        Then no exception was thrown by the parser
        And the tree contains an ErrorNode
        And exactly one "rego_parse_error" diagnostic is reported
        And the diagnostic message is "unexpected eof token"
        And the diagnostic is located on line 1
        And the tree prints back the Rego source exactly

    @A3 @in-process @gate
    Scenario Outline: reserved words at V2
        Given the Rego source
            """
            package p
            import rego.v2
            or := 1
            """
        When the Rego source is parsed at <baseline>
        Then exactly one "rego_parse_error" diagnostic is reported
        And the diagnostic message is "or keyword cannot be used for rule name"
        And the diagnostic is located at row 3, column 1
        And the tree prints back the Rego source exactly

        Examples:
            | baseline |
            | V1       |
            | V2       |

    @A5 @in-process @gate
    Scenario Outline: nesting limit
        Given a module whose <position> is an expression nested 1001 levels deep in parentheses
        When the Rego source is parsed at V2 on a thread with a 1 MiB stack
        Then the parse completed on that thread without overflowing the stack
        And exactly one "rego_parse_error" diagnostic is reported
        And the diagnostic message is "max parsing recursion depth exceeded"
        And the tree prints back the Rego source exactly

        Examples:
            | position   |
            | rule value |
            | rule body  |

    @A6 @in-process @gate
    Scenario Outline: incremental reuse
        Given the Rego source
            """
            package p

            r1 := 1

            r2 if input.x

            r3 := "old"
            """
        And the Rego source is parsed at V2
        When only rule 3's text "<before>" is replaced with "<after>" and the tree is reparsed
        Then the reparsed tree prints back the edited source exactly
        And the reparsed tree reports no diagnostics
        And the reparsed tree has 3 rules
        And rules 1 and 2 of the reparsed tree are the same GreenNode instances as before
        And rule 3 of the reparsed tree is a new GreenNode containing "<after>"

        Examples:
            | before | after                     |
            | "old"  | [1, 2]                    |
            | "old"  | "new" if { input.y > 1 }  |
