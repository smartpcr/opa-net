@story-harness:PORT-OPA-TO-.NET @phase-syntax @stage-source-text-and-lexer @setup-inline @e2e
Feature: Source Text and Lexer
    Stage 2.1 of Phase "Syntax": SourceText owns the line map and is the only place that converts between
    UTF-16 offsets, LSP positions (0-based line, UTF-16 character) and OPA locations (1-based row, code-point column,
    0-based byte offset). The lexer is lossless (every byte lands in a token or its trivia) and picks its keyword
    set from the Rego baseline, upgraded by `import rego.v2`. Every input is in memory; nothing is provisioned.

    @A1 @in-process @gate
    Scenario Outline: lexer is lossless
        Given every module in the embedded conformance corpus
        When every module is lexed at <baseline>
        Then concatenating every token's leading trivia, text and trailing trivia reproduces the module bytes exactly
        And every token's full span starts where the previous token's full span ended
        And every token stream ends with an end-of-file token

        Examples:
            | baseline |
            | V2       |
            | V1       |

    # Byte notation: {LF} {CR} {TAB} and {U+XXXX} (one Unicode scalar, UTF-8 encoded); everything else is literal.
    @A1 @in-process @gate
    Scenario Outline: lexer is lossless on edge-case bytes
        Given the module "<module>"
        When every module is lexed at V2
        Then concatenating every token's leading trivia, text and trailing trivia reproduces the module bytes exactly
        And every token's full span starts where the previous token's full span ended
        And every token stream ends with an end-of-file token

        Examples:
            | case                    | module                                                               |
            | byte-order mark         | {U+FEFF}package p{LF}                                                |
            | CRLF line endings       | package p{CR}{LF}{CR}{LF}allow if {{CR}{LF}{TAB}true{CR}{LF}}{CR}{LF} |
            | lone carriage return    | package p{CR}q := 1                                                  |
            | comments, no final LF   | # c1{LF}package p # c2{LF}# trailing                                 |
            | multi-byte and astral   | package p{LF}x := "{U+00E9}{U+1F600}" # {U+4E2D}{LF}                 |
            | raw string over lines   | package p{LF}r := `a{LF}{U+00E9}{LF}b`{LF}                           |
            | unterminated string     | package p{LF}s := "abc{LF}                                           |
            | illegal characters      | package p{LF}{U+0001} ~ ${LF}                                        |
            | empty module            |                                                                      |

    @A13 @in-process @gate @E2E-P2-09
    Scenario: code-point vs UTF-16 columns
        Given the line "x := \"\u00e9\" + y" where "\u00e9" denotes one U+00E9 character
        And the line is 12 UTF-16 code units and 13 UTF-8 bytes long
        And LSP position 0:11 addresses "y"
        When LSP position 0:11 is converted to an OPA Location
        Then the location is row 1, code-point column 12, byte offset 12
        When the location is converted back to an LSP position
        Then the LSP position is 0:11

    @A3 @in-process @gate
    Scenario Outline: keyword set per baseline
        Given the text "and := 1"
        When the text is lexed at <baseline>
        Then the token "and" is a <kind> token
        And the token kinds are <kind>, ColonEqualsToken, NumberToken, EndOfFileToken
        And the lexer reports no diagnostics

        Examples:
            | baseline | kind            |
            | V2       | AndKeyword      |
            | V1       | IdentifierToken |

    @A3 @in-process @gate
    Scenario: import rego.v2 upgrades a V1 module's keyword set
        Given the text
            """
            import rego.v2
            and := 1
            """
        When the text is lexed at V1
        Then the token "and" is a AndKeyword token
        And the lexer reports no diagnostics
