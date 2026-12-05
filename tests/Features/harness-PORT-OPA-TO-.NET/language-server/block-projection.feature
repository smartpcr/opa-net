@story-harness:PORT-OPA-TO-.NET @phase-language-server @stage-block-projection @setup-inline @e2e
Feature: Block Projection
    Stage 6.3 of Phase "Language Server": the BlockProjector projects a document's lossless tree onto the canvas
    ModuleModel (architecture.md 3.6.1) with stable block ids (3.6.2) and per-rule stale projection (3.6.3), served by
    the rego/blockModel request (4.4.2). The C# wire records generate web/designer/src/lsp/protocol.ts (C-55).
    Session scenarios run in-process: the client and the LanguageServerSession talk over two in-memory
    System.IO.Pipelines pipes (no socket) with a manual IDebounceScheduler (no real clock), and every assertion reads
    the rego/blockModel response as wire JSON. Edits are incremental textDocument/didChange events.

    @corpus-projects @in-process @gate
    Scenario: every corpus module projects
        Given every module of the embedded v2 conformance corpus
        When each corpus module is projected onto blocks as Rego v2
        Then no corpus module projection throws
        And every code block and code rule text equals the source slice at its range

    @v2-condition-tree @in-process @gate
    Scenario: v2 condition tree
        Given a block-model session over an in-memory pipe
        And the block document "file:///workspace/blocks/tree.rego" is open with the text:
            """
            package p

            allow if input.a == 1 or (input.b == 2 and not { input.c == 3 })
            """
        When the block model is requested
        Then the body of rule "allow" is an "all" group with explicitBody false and exactly 1 child
        And that child is an "any" group whose children are a "compare" with op "==" and an "all" group
        And that "all" group's children are a "compare" and a "none" group with explicitBody true
        And that "none" group has exactly one child, a "compare"

    @bare-ref-code @in-process @gate
    Scenario: bare reference falls back to code
        Given a block-model session over an in-memory pipe
        And the block document "file:///workspace/blocks/bare.rego" is open with the text:
            """
            package p

            allow if input.a
            """
        When the block model is requested
        Then the body of rule "allow" is an "all" group with explicitBody false and exactly 1 child
        And that child is a "code" block whose text is "input.a"

    @per-rule-stale @in-process @gate
    Scenario: per-rule stale
        Given a block-model session over an in-memory pipe
        And the block document "file:///workspace/blocks/stale.rego" is open with the text:
            """
            package p

            allow if input.a == 1

            deny if input.b == 2
            """
        And the block model is requested
        And the block model has stale scope "none"
        When "deny if input.b == 2" is edited to "deny if input.b ==" at version 2
        And the block model is requested
        Then the block model has stale scope "rules"
        And the stale rule ids are exactly the version 1 id of rule "deny"
        And rule "deny" is read-only and equals its version 1 projection apart from readOnly
        And rule "allow" is fresh: not read-only, not stale, with one "compare" condition

    @module-stale @in-process @gate
    Scenario: module stale
        Given a block-model session over an in-memory pipe
        And the block document "file:///workspace/blocks/header.rego" is open with the text:
            """
            package

            allow if input.a == 1

            deny if input.b == 2
            """
        When the block model is requested
        Then the block model has stale scope "module"
        And the block model has at least one rule and every rule id is in the stale rule ids
        And every rule in the block model is read-only

    @id-stability @in-process @gate
    Scenario: id stability
        Given a block-model session over an in-memory pipe
        And the block document "file:///workspace/blocks/ids.rego" is open with the text:
            """
            package p

            allow if {
            	input.a == 1
            	not input.b
            }

            deny if input.c == 2
            """
        And the block model is requested
        When "input.c == 2" is edited to "input.c == 3 or input.d" at version 2
        And the block model is requested
        Then the block model has stale scope "none"
        And rule "deny" now contains "input.d"
        And every block id of rule "allow" is unchanged since version 1

    @protocol-current @golden @gate
    Scenario: generated protocol is current
        Given the C# wire records of the language server
        When ProtocolGen generates protocol.ts in memory
        Then the output equals the committed "web/designer/src/lsp/protocol.ts" embedded as "lsp/Generated/protocol.ts"
