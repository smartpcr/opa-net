@story-harness:PORT-OPA-TO-.NET @phase-syntax @stage-formatter @setup-inline @e2e
Feature: Formatter
    Stage 2.4 of Phase "Syntax": the formatter prints from the lossless tree and matches `opa fmt` 1.23.0 byte for
    byte (C-11), is idempotent, and range formatting (LSP / BlockEditPlanner) never touches bytes outside the range.
    Every input is in memory: the embedded OPA 1.23.0 corpus, the committed goldens/fmt.tar.gz (generated off-gate by
    scripts/regen-goldens.ps1) or inline text. Nothing is provisioned.

    @A7 @golden @gate @E2E-P2-11
    Scenario: A7 fmt parity
        Given the committed opa fmt goldens are not stale
        And every module of the embedded OPA 1.23.0 corpus keyed by its golden name
        When every corpus module that has a golden is formatted at the V1 baseline
        Then every golden has a corpus module
        And the formatted bytes of every corpus module equal its committed opa fmt golden

    @A7 @idempotence @in-process @gate @E2E-P2-12
    Scenario Outline: idempotence
        Given every module of the embedded OPA 1.23.0 corpus keyed by its golden name
        When every corpus module is formatted twice at the <baseline> baseline
        Then the second output equals the first for every corpus module
        And at least 1000 of the formatted modules parse without errors at the <baseline> baseline

        Examples:
            | baseline |
            | V1       |
            | V2       |

    @A14 @range @in-process @gate @E2E-P2-13
    Scenario Outline: range formatting preserves outside bytes
        Given the Rego module
            """
            package p

            r1   :=    1    # rule one

            <rule2>

            # before rule three
            r3   if {   input.z   }
            """
        When FormatRange is applied to a span covering rule 2 only
        Then FormatRange returned at least one change
        And every change lies inside the span
        And the text before the span start is byte-identical to the input
        And the text after the span end is byte-identical to the input
        And the edited module parses without errors
        And rule 2 of the edited module reads "<formatted>"

        Examples:
            | rule2                                     | formatted                                     |
            | r2 if {   input.x  ==  1 ;  input.y  }    | r2 if {\\n\\tinput.x == 1\\n\\tinput.y\\n}         |
            | r2   :=   [ 1,2 ,  3 ]                    | r2 := [1, 2, 3]                               |
            | r2 contains   x   if {  some x in input }  | r2 contains x if some x in input              |

    @A14 @range @in-process @gate @E2E-P2-13
    Scenario: range formatting preserves outside bytes across the corpus
        Given every module of the embedded OPA 1.23.0 corpus keyed by its golden name
        When FormatRange is applied to a span covering rule 2 only of every corpus module that has at least 2 rules
        Then at least 300 corpus modules were range formatted
        And for every such module the text before and after the span is byte-identical to the input
        And for every such module the edited text parses without errors
