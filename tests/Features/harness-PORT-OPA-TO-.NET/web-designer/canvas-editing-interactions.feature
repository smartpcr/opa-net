@story-harness:PORT-OPA-TO-.NET @phase-web-designer @stage-canvas-editing-interactions @setup-inline @e2e
Feature: Canvas editing interactions
    Stage 8.3 of Phase "Web Designer": every canvas gesture (palette drop, schema-field drop onto a slot or a group,
    block move, rule drop onto a slot, inspector group-kind change) becomes exactly one `rego/applyBlockEdit` request
    addressed as tech-spec 7.2.1 lists; only one edit is in flight at a time and the canvas shows a busy state while it
    waits; an `applied` reply lands as one Monaco undo stop; a reply for a version the editor has moved past is never
    applied, the client refetches `rego/blockModel` and retries once (as it does for a JSON-RPC `-32801`
    ContentModified error), and a second stale reply drops the gesture with
    "Document changed -- drop again"; a `rejected` reply is shown on the drop target and never retried.
    The scenarios run the QA-owned Vitest + jsdom spec web-designer/vitest/canvas-editing.e2e.test.tsx against the
    real web/designer modules: LspConnection, useBlockModel, useBlockEdits, EditorBridge, CanvasDndProvider (its
    headless driver plays each drag), Palette, SchemaTree, BlockCanvas and Inspector, wired as App.tsx wires them.
    The LSP socket is a mocked server (web-designer/vitest/editing-wiring.tsx) that answers `rego/blockModel` with the
    QA roles.rego ModuleModel (web-designer/vitest/roles-fixture.ts) at the editor's synced version and holds every
    `rego/applyBlockEdit` until a step replies; the Monaco text model is a mock with Monaco's undo-stop grouping.
    Fixture block ids: r-allow > b-allow-all (all, explicit) > b-allow-role (compare), b-allow-any (any, not
    explicit) > b-allow-action, ..., b-allow-every > b-allow-every-all > b-allow-tag (compare, empty right slot);
    rules r-audit (set), r-max-age, r-owners, r-is-admin, r-default, r-labels.

    Background:
        Given the designer node_modules restored by npm ci

    @E2E-P8-09 @web-designer @in-process @gate
    Scenario Outline: interaction mapping -- <case> sends exactly one rego/applyBlockEdit
        Given the roles.rego model rendered on the canvas over a mocked LSP connection with the editor at version 7
        When the user <gesture>
        Then exactly one "rego/applyBlockEdit" request is sent
        And request 1 addresses roles.rego at version 7
        And request 1 carries op "<op>", parent "<parent>", target "<target>" and index "<index>"
        And request 1 has the payload <payload>
        And request 1 was sent after the editor's version 7 reached the server
        And the editor text and version are unchanged

        Examples:
            | case                         | gesture                                                                    | op           | parent      | target       | index  | payload                                                                                              |
            | 1. palette compare to group  | drops the palette "compare" block before the block "b-allow-any"            | insert       | b-allow-all | (none)       | 1      | {"kind":"compare","op":"==","left":{"kind":"empty"},"right":{"kind":"empty"}}                        |
            | 2. schema field to empty slot | drops the schema field "input.user.role" on the "right" slot of "b-allow-tag" | setOperand   | (none)      | b-allow-tag  | (none) | {"slot":"right","operand":{"kind":"ref","text":"input.user.role"}}                                  |
            | 3. schema field to group     | drops the schema field "input.user.role" at the end of the group "b-allow-any" | insert       | b-allow-any | (none)       | (none) | {"kind":"compare","op":"==","left":{"kind":"ref","text":"input.user.role"},"right":{"kind":"empty"}} |
            | 4. move compare to group     | drops the block "b-allow-role" at the end of the group "b-allow-any"        | move         | b-allow-any | b-allow-role | 1      | {}                                                                                                   |
            | 5. rule audit to slot        | drops the rule "r-audit" on the "right" slot of "b-allow-tag"               | setOperand   | (none)      | b-allow-tag  | (none) | {"slot":"right","operand":{"kind":"ref","text":"audit"}}                                            |
            | 6. inspector Any of to All of | sets the kind of the group "b-allow-any" to "all" in the inspector          | setGroupKind | (none)      | b-allow-any  | (none) | {"kind":"all","explicitBody":false}                                                                  |

    @E2E-P8-11 @web-designer @in-process @gate
    Scenario: stale reply discarded -- refetch, retry once, then drop the gesture
        Given the roles.rego model rendered on the canvas over a mocked LSP connection with the editor at version 7
        When the user drops the palette "compare" block before the block "b-allow-any"
        And the user types " " after "package roles"
        And the server replies to request 1 with applied edits for version 7:
            | replace       | with          |
            | max_age := 18 | max_age := 21 |
        Then the editor is at version 8 and the reply edits were not applied
        And "rego/blockModel" was refetched once, between request 1 and request 2
        And request 2 repeats request 1 at version 8
        When the user types "#" after "package roles "
        And the server replies to request 2 with applied edits for version 8:
            | replace       | with          |
            | max_age := 18 | max_age := 21 |
        Then the editor is at version 9 and the reply edits were not applied
        And exactly two "rego/applyBlockEdit" requests are sent
        And the block "b-allow-all" shows the feedback "Document changed -- drop again"
        And the canvas is not busy

    @E2E-P8-12 @web-designer @in-process @gate
    Scenario: ContentModified -- -32801 refetches and retries once, then drops the gesture
        Given the roles.rego model rendered on the canvas over a mocked LSP connection with the editor at version 7
        When the user drops the palette "compare" block before the block "b-allow-any"
        And the server answers request 1 with JSON-RPC error -32801 "content modified"
        Then "rego/blockModel" was refetched once, between request 1 and request 2
        And request 2 repeats request 1 at version 7
        And the canvas shows the busy state
        When the server answers request 2 with JSON-RPC error -32801 "content modified"
        Then exactly two "rego/applyBlockEdit" requests are sent
        And the block "b-allow-all" shows the feedback "Document changed -- drop again"
        And the editor text and version are unchanged
        And the canvas is not busy

    @E2E-P8-13 @web-designer @in-process @gate
    Scenario: one edit in flight -- a second drop sends nothing and the canvas is busy
        Given the roles.rego model rendered on the canvas over a mocked LSP connection with the editor at version 7
        When the user drops the palette "compare" block before the block "b-allow-any"
        And the user drops the schema field "input.user.role" on the "right" slot of "b-allow-tag"
        Then exactly one "rego/applyBlockEdit" request is sent
        And request 1 carries op "insert", parent "b-allow-all", target "(none)" and index "1"
        And the canvas shows the busy state
        And no block shows feedback
        And "rego/blockModel" was not refetched
        When the server replies to request 1 with applied edits for version 7:
            | replace       | with          |
            | max_age := 18 | max_age := 21 |
        Then the canvas is not busy
        And the editor text equals the pre-reply text with the reply edits applied
        And exactly one "rego/applyBlockEdit" request is sent

    @E2E-P8-10 @web-designer @in-process @gate
    Scenario: one undo stop -- three TextEdits are reverted by a single Monaco undo
        Given the roles.rego model rendered on the canvas over a mocked LSP connection with the editor at version 6
        When the user types " " after "package roles"
        And the user drops the palette "compare" block before the block "b-allow-any"
        And the server replies to request 1 with applied edits for version 7:
            | replace                    | with                                                |
            | input.user.role == "admin" | input.user.role == "admin"\n  __slot_2__ == __slot_3__ |
            | max_age := 18              | max_age := 21                                       |
            | default allow := false     | # fallback\ndefault allow := false                  |
        Then the editor text equals the pre-reply text with the reply edits applied
        When Monaco undo is invoked once
        Then the editor text equals the pre-reply text
        When Monaco redo is invoked once
        Then the editor text equals the pre-reply text with the reply edits applied

    @E2E-P8-14 @web-designer @in-process @gate
    Scenario: rejection shown not retried -- scope_binding_in_operand
        Given the roles.rego model rendered on the canvas over a mocked LSP connection with the editor at version 7
        When the palette "some" block hovers over the end of the group "b-allow-any"
        Then the group "b-allow-any" shows the "blocked" drop verdict "Variables bound inside an 'or' operand are not visible outside it; wrap the operand in { } first."
        When the drop is released
        Then exactly one "rego/applyBlockEdit" request is sent
        And request 1 carries op "insert", parent "b-allow-any", target "(none)" and index "(none)"
        And request 1 has the payload {"kind":"iterate","form":"some","vars":["x"],"domain":{"kind":"empty"}}
        When the server rejects request 1 at version 7 with code "scope_binding_in_operand" and reason "Variables bound inside an 'or' operand are not visible outside it; wrap the operand in { } first."
        And 500 ms pass
        Then the block "b-allow-any" shows the "scope_binding_in_operand" feedback "Variables bound inside an 'or' operand are not visible outside it; wrap the operand in { } first."
        And the editor text and version are unchanged
        And exactly one "rego/applyBlockEdit" request is sent
        And the canvas is not busy
