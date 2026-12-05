@story-harness:PORT-OPA-TO-.NET @phase-language-server @stage-lsp-session-and-diagnostics @setup-inline @e2e
Feature: LSP Session and Diagnostics
    Stage 6.1 of Phase "Language Server": a LanguageServerSession speaks LSP over any JSON-RPC transport. Syntax
    diagnostics are published right after every reparse; compile diagnostics are published after a 250 ms debounce.
    Every scenario runs in-process: the client and the session talk over two in-memory System.IO.Pipelines pipes
    with header-delimited framing (no socket), and the debounce is driven by a fake IDebounceScheduler, so no real
    clock is involved. Compilations target a supported capabilities profile built with Capabilities.CreateSupported.
    "The compiler has run N times" counts the session's opanet.lsp.diagnostics.lag measurements: one per published
    compile.

    @immediate-syntax-diagnostics @in-process @gate
    Scenario: immediate syntax diagnostics
        Given an initialized language server session over an in-memory pipe with a fake debounce scheduler
        And the document "file:///workspace/e2e/policy.rego" is open at version 1 with the text:
            """
            package e2e

            allow if true
            """
        When a didChange for version 2 replaces line 3 with "allow if {"
        Then a publishDiagnostics for "file:///workspace/e2e/policy.rego" version 2 arrives before the debounce clock is advanced
        And that publish holds exactly 1 diagnostic with code "rego_parse_error"
        And the compiler has run 0 times and 1 compile is pending on the debounce scheduler

    @debounce-coalesces @in-process @gate
    Scenario: debounce coalesces
        Given an initialized language server session over an in-memory pipe with a fake debounce scheduler
        And the document "file:///workspace/e2e/policy.rego" is open at version 1 with the text:
            """
            package e2e

            allow if true
            """
        When a didChange for version 2 replaces the whole text with:
            """
            package e2e

            allow if input.x == first_unsafe
            """
        And a didChange for version 3 replaces the whole text with:
            """
            package e2e

            allow if input.x == second_unsafe
            """
        And the syntax diagnostics for versions 2 and 3 have been published
        And the fake debounce scheduler is advanced by 249 ms
        Then the compiler has run 0 times
        When the fake debounce scheduler is advanced by 2 ms
        Then the compiler has run 1 time
        And the next publishDiagnostics for "file:///workspace/e2e/policy.rego" is for version 3
        And that publish holds exactly 1 diagnostic with code "rego_unsafe_var_error" and message "var second_unsafe is unsafe"
        And no publish mentions "first_unsafe"
        And no further publishDiagnostics arrives and nothing is pending on the debounce scheduler

    @empty-slot-relabel @in-process @gate
    Scenario: empty-slot relabel
        Given an initialized language server session over an in-memory pipe with a fake debounce scheduler
        And the document "file:///workspace/e2e/slot.rego" is open at version 1 with the text:
            """
            package e2e

            allow if input.user.role == __slot_3__
            """
        When the fake debounce scheduler is advanced by 250 ms
        Then the compiler has run 1 time
        And the next publishDiagnostics for "file:///workspace/e2e/slot.rego" is for version 1
        And that publish holds exactly 1 diagnostic with code "rego_unsafe_var_error" and message "Empty slot: choose a value"
        And that diagnostic's range covers exactly the text "__slot_3__"

    @a13-diagnostics-snapshot @golden @gate
    Scenario: A13 diagnostics snapshot
        Given a language server session initialized on the embedded fixture workspace "broken-and-valid"
        When every ".rego" file of the fixture workspace is opened
        And the fake debounce scheduler is drained
        Then the compiler has run 1 time
        And the latest publishDiagnostics per document equal the committed snapshot "diagnostics/broken-and-valid.json"
        And the server logged no compile failure
