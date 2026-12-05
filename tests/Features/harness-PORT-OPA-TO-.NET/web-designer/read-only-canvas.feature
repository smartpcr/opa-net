@story-harness:PORT-OPA-TO-.NET @phase-web-designer @stage-read-only-canvas @setup-inline @e2e
Feature: Read-only canvas
    Stage 8.2 of Phase "Web Designer": the designer renders the `rego/blockModel` projection (a ModuleModel) as a
    read-only block canvas. Every rule and condition gets a DOM node carrying its data-block-id; fresh, modelled
    blocks carry the drag-handle and drop-target markers; stale rules, `code` rules and `code` conditions never do;
    staleScope "module" locks the whole canvas behind a banner; a Monaco cursor move selects the innermost fresh block
    under it, never a `code` block or a block of a stale rule; clicking a fresh block selects its range in Monaco; and
    "Edit in text editor" on a `code` card selects and focuses its range in Monaco.
    The scenarios run QA-owned Vitest + jsdom specs (web-designer/vitest/*.e2e.test.tsx) against the real
    web/designer modules. The fixture is the QA-owned roles.rego module (web-designer/vitest/roles-fixture.ts):
    every range is located in its source text by snippet. Its block ids are:
      rules       r-allow (boolean), r-audit (set), r-max-age (value), r-owners (object), r-is-admin (function),
                  r-default (default), r-labels (code)
      in r-allow  b-allow-all (all) > b-allow-role (compare), b-allow-any (any) > b-allow-action (compare),
                  b-allow-none (none) > b-allow-path (call), b-allow-some (iterate some),
                  b-allow-every (iterate every) > b-allow-every-all (all) > b-allow-tag (compare, empty slot),
                  b-allow-y (assign, code operand), b-allow-with (code condition)
    Each spec records what it observed to a JSON file that these steps assert. node_modules is restored with
    `npm ci` from the committed package-lock.json when it is absent (pre-test bootstrap).

    @E2E-P8-05 @web-designer @in-process @gate
    Scenario: renders every kind
        Given the designer node_modules restored by npm ci
        And the roles.rego fixture model with staleScope "none" and no stale rules
        And the canvas is wired to a mocked Monaco editor over roles.rego
        When the canvas is rendered in jsdom and "Edit in text editor" is clicked on each code card in turn
        Then the fixture holds the rule kinds "boolean, value, set, object, function, default, code"
        And the fixture holds the condition kinds "all, any, none, compare, call, iterate, assign, code"
        And the fixture holds the operand kinds "ref, literal, call, template, empty, code"
        And every rule and condition block has exactly one DOM node with its data-block-id and data-block-kind
        And every operand kind of the fixture is rendered
        And the empty slot is rendered as "empty slot: string"
        And the code rule "r-labels" card shows exactly the text:
            """
            labels[k] := v if {
              some k, v in input.labels
              v = data.allowed[k]
            }
            """
        And the code condition "b-allow-with" card shows exactly the text "x = input.y with input as {"y": 1}"
        And every code card's only action is "Edit in text editor"
        And each "Edit in text editor" click set Monaco's selection to exactly that card's range, revealed it once and focused Monaco
        And no "Edit in text editor" click selected a canvas block
        And no read-only banner is shown

    @E2E-P8-06 @web-designer @in-process @gate
    Scenario: stale rendering
        Given the designer node_modules restored by npm ci
        And the roles.rego fixture model with staleScope "rules" and the stale rule "r-audit"
        When the canvas is rendered in jsdom
        Then rule "r-audit" is greyed with the badge "stale -- fix syntax errors"
        And rule "r-audit" and every block inside it have no drag handle and no drop target
        And rule "r-audit" and every block inside it are aria-readonly
        And no rule other than "r-audit" shows a stale badge
        And the rules "r-allow, r-max-age, r-owners, r-is-admin, r-default" each have their own drag handle
        And the rules "r-allow, r-max-age, r-owners, r-is-admin" each expose a drop target for their top group
        And the code rule "r-labels" has no drag handle and no drop target
        And no read-only banner is shown

    @E2E-P8-07 @web-designer @in-process @gate
    Scenario: module read-only
        Given the designer node_modules restored by npm ci
        And the roles.rego fixture model with staleScope "module" and no stale rules
        When the canvas is rendered in jsdom
        Then exactly one read-only banner is shown with the text "Read-only: the package or imports have syntax errors. Fix them in the text editor to edit blocks again."
        And the canvas is marked aria-readonly
        And no element in the canvas has a drag handle
        And no element in the canvas is a drop target or draggable
        And every rule shows the badge "stale -- fix syntax errors"
        And every block still has its DOM node

    @E2E-P8-08 @web-designer @in-process @gate
    Scenario: selection syncs both ways, but not through code or stale rules
        Given the designer node_modules restored by npm ci
        And the roles.rego fixture model with staleScope "none" and no stale rules
        And the canvas is wired to a mocked Monaco editor over roles.rego
        When the Monaco cursor moves, in turn, into:
            | text                      |
            | input.user.role           |
            | some k, v in input.labels |
            | t != __slot_1__           |
            | x = input.y with input as |
        And the canvas block "b-allow-any" is clicked
        And the model refreshes with staleScope "rules" and the stale rule "r-audit"
        And the Monaco cursor moves, in turn, into:
            | text           |
            | msg := "audit" |
        Then no canvas block was selected before the first move
        And after each move the cursor lies in the rule and the canvas selection is:
            | text                      | rule     | selected     |
            | input.user.role           | r-allow  | b-allow-role |
            | some k, v in input.labels | r-labels |              |
            | t != __slot_1__           | r-allow  | b-allow-tag  |
            | x = input.y with input as | r-allow  | b-allow-all  |
            | msg := "audit"            | r-audit  |              |
        And neither the code rule "r-labels" nor the code condition "b-allow-with" was ever selected
        And the cursor moves never made the canvas move or focus Monaco
        And the click selected only "b-allow-any" and set Monaco's selection to exactly its range, once
        And the click revealed that range in Monaco once without focusing it
        And the click left Monaco's cursor at the start of "b-allow-any", inside "b-allow-action" too, without selecting "b-allow-action"
        And the refresh made only "r-audit" stale and kept the clicked "b-allow-any" selected without touching Monaco
        And the move into the stale rule "r-audit" landed inside its block "b-audit-msg" and cleared the selection
