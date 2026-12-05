@story-harness:PORT-OPA-TO-.NET @phase-language-server @stage-intellisense-features @setup-inline @e2e
Feature: IntelliSense Features
    Stage 6.2 of Phase "Language Server": the LanguageServerSession answers textDocument/completion, hover,
    signatureHelp, formatting, rangeFormatting and documentSymbol from the last good analysis, so a broken rule never
    blanks out IntelliSense for the rest of the file. Builtin completion is filtered by the session's capabilities
    profile; input completion follows the workspace schema.
    Every scenario runs in-process: the client and the session talk over two in-memory System.IO.Pipelines pipes with
    header-delimited framing (no socket), and the 250 ms compile debounce runs on a fake IDebounceScheduler, so no
    real clock is involved. "{cursor}" in a document marks the completion position and is removed before didOpen.

    @completion-supported-profile @in-process @gate
    Scenario: completion honours supported profile
        Given an IntelliSense session over an in-memory pipe with the supported profile that has no "crypto." builtins
        And the IntelliSense document "file:///workspace/e2e/profile.rego" is open with the text:
            """
            package e2e

            x := cry

            y := co
            """
        When completion is requested right after "x := cry"
        Then no completion item has a label starting with "crypto."
        When completion is requested right after "y := co"
        Then the completion items include "count" and "concat"
        And every completion item has a label starting with "co"
        And the completion item "count" is a function whose edit replaces exactly the text "co"
        And with the full OPA 1.23.0 profile the same request after "x := cry" offers "crypto.sha256"

    @schema-completion @in-process @gate
    Scenario: schema completion
        Given an IntelliSense session initialized on the embedded fixture workspace "intellisense"
        And the workspace schema tree declares "input.user.role" of type "string"
        And the IntelliSense document "file:///workspace/intellisense/policy.rego" is open with the text:
            """
            package e2e

            a if input.us

            b if input.user.
            """
        When completion is requested right after "input.us"
        Then the only field offered is "user" and its edit replaces exactly the text "us"
        When completion is requested right after "input.user."
        Then the field "role" is offered with detail "string"
        And the fields offered are exactly "role, teams"

    @completion-on-broken-file @in-process @gate
    Scenario: completion on broken file
        Given an IntelliSense session over an in-memory pipe with the supported profile that has no "crypto." builtins
        And the IntelliSense document "file:///workspace/e2e/broken.rego" is open with the text:
            """
            package e2e

            broken if {
                x :=
            }

            allow if {
                count(input.x) > 0
                {cursor}
            }
            """
        And its syntax diagnostics report an error inside rule 1 only
        And the compile debounce elapses and the compile publishDiagnostics for the document has arrived
        When completion is requested at the cursor inside rule 2
        Then the completion items include "broken" and "allow"
        And the completion items include "count" and "concat"
        And the completion items include "input" and "data"
        And no completion item is labelled "x"

    @a13-feature-snapshots @golden @gate
    Scenario: A13 feature snapshots
        Given an IntelliSense session initialized on the embedded fixture workspace "features"
        And every ".rego" file of the IntelliSense fixture workspace is open
        When "textDocument/completion" is requested at the fixture positions:
            | file        | at                          |
            | valid.rego  | after 'count(input.user.'   |
            | valid.rego  | after 'teams := conc'       |
            | broken.rego | after '> lim'               |
        Then the responses equal the committed snapshot "features/completion.json"
        When "textDocument/hover" is requested at the fixture positions:
            | file        | at                          |
            | valid.rego  | after 'allow'               |
            | valid.rego  | after 'input.user.ro'       |
            | valid.rego  | after 'cou'                 |
            | valid.rego  | after '> add_u'             |
            | broken.rego | after '> lim'               |
            | broken.rego | after 'deny if {\n\tx'      |
        Then the responses equal the committed snapshot "features/hover.json"
        When "textDocument/signatureHelp" is requested at the fixture positions:
            | file        | at                          |
            | valid.rego  | after 'add_up(1, '          |
            | valid.rego  | after 'concat(",",'         |
            | broken.rego | after 'count(input.user.te' |
            | broken.rego | after 'limit  :=  3'        |
        Then the responses equal the committed snapshot "features/signatureHelp.json"
        When "textDocument/formatting" is requested for the fixture documents:
            | file        |
            | valid.rego  |
            | broken.rego |
        And "textDocument/rangeFormatting" is requested for the fixture lines:
            | file        | line |
            | valid.rego  | 12   |
            | broken.rego | 6    |
        Then the responses equal the committed snapshot "features/formatting.json"
        When "textDocument/documentSymbol" is requested for the fixture documents:
            | file        |
            | valid.rego  |
            | broken.rego |
        Then the responses equal the committed snapshot "features/documentSymbol.json"
        And the IntelliSense server logged no compile failure
