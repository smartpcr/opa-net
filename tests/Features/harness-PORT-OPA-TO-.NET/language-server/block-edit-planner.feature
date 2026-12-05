@story-harness:PORT-OPA-TO-.NET @phase-language-server @stage-block-edit-planner @setup-inline @e2e
Feature: Block Edit Planner
    Stage 6.4 of Phase "Language Server": the BlockEditPlanner plans rego/applyBlockEdit (architecture.md 3.6.3,
    4.4.2; tech-spec 7.2). It resolves the block ids of the last projection, validates the edit in the fixed order of
    tech-spec 7.2.4 (stale_model, addressing, unknown_block, stale_target, unmodelled_target, op checks, post-check)
    and returns minimal TextEdits on the lossless tree without changing the server's document.
    Session scenarios run in-process: the client and the LanguageServerSession talk over two in-memory
    System.IO.Pipelines pipes (no socket) with a manual IDebounceScheduler (no real clock). Block paths name a block by
    rule name then 1-based child indices, so "allow" is the body group of rule allow and "allow/2" its second child;
    each path is bound to the spec's id alias (b12, b20, c31, ...) from the rego/blockModel wire JSON.
    The corpus and seed scenarios drive the planner in-process over the embedded v2 conformance corpus and the
    committed seed list (the same seeds as BlockRoundTripProperties).

    @A14 @corpus-noop @in-process @gate
    Scenario: no-op edit
        Given every module of the embedded v2 conformance corpus for block edits
        When setOperator with its current operator is planned for every compare block of every corpus module
        Then every no-op setOperator is applied and leaves the module text byte-identical
        And at least one corpus compare block was exercised

    @A14 @seeded-roundtrip @in-process @gate
    Scenario: random edit round trip
        Given the committed block edit seeds 11, 23, 42, 97, 314, 2718, 4096, 65537
        When 40 random valid block edits per seed are planned, applied and the module re-projected
        Then every random edit is applied
        And every re-projected ModuleModel differs from the original by exactly that edit
        And the bytes before and after every edited range are identical

    @S4 @A14 @schema-field-drop @in-process @gate
    Scenario: S4 schema field drop
        Given a block-edit session over an in-memory pipe
        And the edit document "file:///workspace/edits/roles.rego" is open at version 7 with the text:
            """
            package roles

            import rego.v2

            allow if {
                input.user.role == "admin"
                input.method == "GET" or input.method == "HEAD"
            }

            audit if not { input.user.internal }
            """
        And the block model of the edit document is fetched
        And the block at "allow" is the "all" group known as "b12"
        When the block edit "insert" is sent at version 7 with parent "b12", index 2 and payload:
            """
            { "kind": "compare", "op": "==", "left": { "kind": "ref", "text": "input.user.role" }, "right": { "kind": "empty" } }
            """
        Then the block edit is applied at version 7 with exactly 1 text edit
        And that text edit inserts text matching "input\.user\.role == __slot_\d+__"
        And the bytes before and after the edited range are unchanged
        When the applied text edits are sent as didChange at version 8
        And the block model of the edit document is fetched
        Then the block model of the edit document is at version 8 with no stale rules
        And the group "b12" now has 3 children
        And the block at "allow/3" is a "compare" whose left operand is "input.user.role" and right operand kind is "empty"

    @S5 @A14 @scope-binding @in-process @gate
    Scenario: S5 scope rejection
        Given a block-edit session over an in-memory pipe
        And the edit document "file:///workspace/edits/scope.rego" is open at version 1 with the text:
            """
            package roles

            import rego.v2

            allow if {
                input.user.role == "admin"
                input.method == "GET" or input.method == "HEAD"
            }
            """
        And the block model of the edit document is fetched
        And the block at "allow/2" is the "any" group known as "b20"
        And the group "b20" is not an explicit body
        When the block edit "insert" is sent at version 1 with parent "b20", index 1 and payload:
            """
            { "kind": "iterate", "form": "some", "vars": ["x"], "domain": { "kind": "ref", "text": "input.items" } }
            """
        Then the block edit is rejected with code "scope_binding_in_operand", a non-empty reason and no edits
        And the server still holds the edit document at version 1 with its text unchanged

    @S3 @A14 @stale-target @stale-model @in-process @gate
    Scenario: stale target and stale model
        Given a block-edit session over an in-memory pipe
        And the edit document "file:///workspace/edits/stale.rego" is open at version 1 with the text:
            """
            package roles

            import rego.v2

            allow if {
                input.user.role == "admin"
                input.method == "GET" or input.method == "HEAD"
            }

            review if {
                input.user.role == "auditor"
                input.method == "GET" or input.method == "POST"
            }
            """
        And the block model of the edit document is fetched
        And the block at "allow" is the "all" group known as "g1"
        And the block at "allow/1" is the "compare" block known as "c11"
        And the block at "review" is the "all" group known as "g3"
        And the block at "review/2/1" is the "compare" block known as "c33"
        And the text 'input.method == "GET" or input.method == "POST"' is edited to 'input.method == "GET" or input.method == "POST" ==' at version 2
        And the block model of the edit document is fetched
        And the stale rule ids of the edit document are exactly the version 1 id of rule "review"
        When the block edit "move" is sent at version 2 with target "c33", parent "g1" and index 0
        Then the block edit is rejected with code "stale_target", a non-empty reason and no edits
        And the rejection reason names the block "c33"
        When the block edit "setOperator" is sent at version 2 with target "c11" and payload:
            """
            { "op": "!=" }
            """
        Then the block edit is applied at version 2 with exactly 1 text edit
        And the bytes before and after the edited range are unchanged
        And applying the text edits turns 'input.user.role == "admin"' into 'input.user.role != "admin"' and changes nothing else
        Given the text 'package roles' is edited to 'pack roles' at version 3
        And the block model of the edit document is fetched
        And the block model of the edit document has stale scope "module"
        When the block edit "insertRule" is sent at version 3 with payload:
            """
            { "kind": "boolean", "name": "deny" }
            """
        Then the block edit is rejected with code "stale_model", a non-empty reason and no edits

    @C-53 @A14 @would-break-syntax @in-process @gate
    Scenario: would-break-syntax post-check
        Given a block-edit session over an in-memory pipe
        And the edit document "file:///workspace/edits/break.rego" is open at version 1 with the text:
            """
            package p

            ok if {
                some x in input.xs
                x.a == 1
            }
            """
        And the block model of the edit document is fetched
        And the block at "ok/1" is the "iterate" block known as "i1"
        And the operand text "x in y" parses on its own as a Rego v2 term
        When the block edit "setOperand" is sent at version 1 with target "i1" and payload:
            """
            { "slot": "domain", "operand": { "kind": "ref", "text": "x in y" } }
            """
        Then the block edit is rejected with code "would_break_syntax", a non-empty reason and no edits
        And the server still holds the edit document at version 1 with its text unchanged
        When the block edit "setOperand" is sent at version 1 with target "i1" and payload:
            """
            { "slot": "domain", "operand": { "kind": "ref", "text": "input.ys" } }
            """
        Then the block edit is applied at version 1 with exactly 1 text edit
        And applying the text edits turns 'some x in input.xs' into 'some x in input.ys' and changes nothing else

    @A14 @unmodelled-target @in-process @gate
    Scenario: unmodelled target
        Given a block-edit session over an in-memory pipe
        And the edit document "file:///workspace/edits/code.rego" is open at version 1 with the text:
            """
            package p

            allow if {
                input.a
                input.b == 1
            }
            """
        And the block model of the edit document is fetched
        And the block at "allow/1" is the "code" block known as "k1"
        When the block edit "setOperand" is sent at version 1 with target "k1" and payload:
            """
            { "slot": "left", "operand": { "kind": "ref", "text": "input.x" } }
            """
        Then the block edit is rejected with code "unmodelled_target", a non-empty reason and no edits
        And the server still holds the edit document at version 1 with its text unchanged
