@story-harness:PORT-OPA-TO-.NET @phase-release-hardening @stage-playwright-browser-suite @setup-compose @e2e
Feature: Playwright browser suite (A17)
    Stage 9.1 of Phase "Release Hardening": the designer in real Chromium against the real designer host process
    (architecture.md 9.1, D10). Every scenario stages the QA-owned spec release-hardening/playwright/a17-browser.qa.spec.ts
    under web/designer/e2e/__forge_e2e__/ and runs it with the real web/designer/e2e/playwright.config.ts, whose
    globalSetup either spawns `dotnet artifacts/designer-host/OpaNet.Designer.Host.dll` on 127.0.0.1:0 with a fresh
    temporary workspace root (OPANET_DESIGNER_HOST_URL unset) or targets the host OPANET_DESIGNER_HOST_URL names (the
    compose path). Each test seeds its own workspace `pw-<workerIndex>-<guid>` holding roles.rego, authz.rego and the
    input schema through the host's workspace API. The spec drives Monaco and the canvas with real pointer and keyboard
    input and records what both views show; the Then steps assert on that record.
    Browser scenarios are CI-only and never a required check (D10); their gate-blocking twins are E2E-P6-19, E2E-P7-04,
    E2E-P8-09 (drop), E2E-P7-05 (undo) and E2E-P7-08..10, E2E-P8-16..19 (run panel).

    Background:
        Given the host process and Chromium started by Playwright

    @E2E-P9-04 @A17 @S4 @browser @ci-only
    Scenario: A17 drag-and-drop in a browser
        Given the workspace file "roles.rego" is open in the designer
        When schema field "input.user.role" is dragged onto the body group of rule "allow"
        Then Monaco shows "input.user.role == __slot_<n>__" as the last condition of rule "allow"
        And the Monaco text outside the dropped line is unchanged
        And the canvas shows a new "compare" block at the end of the group
        And the new block's left operand is the reference "input.user.role" and its right operand is empty
        And the conditions that were already in the group are unchanged on the canvas

    @E2E-P9-06 @A17 @browser @ci-only
    Scenario: A17 undo across views
        Given the workspace file "roles.rego" is open in the designer
        And a completed canvas drop of schema field "input.user.role" onto the body group of rule "allow"
        When "Control+z" is pressed in Monaco
        Then the Monaco text returns to the pre-drop state
        And the canvas returns to the pre-drop state

    @E2E-P9-08 @A17 @S6 @browser @ci-only
    Scenario: A17 run panel
        Given the workspace file "authz.rego" is open in the designer
        And the run panel query is "data.authz.allow"
        And the run panel input is:
            """
            {"user":{"admin":true}}
            """
        When Run is clicked
        Then the result shows "true"
        And the first operand of the "or" group in rule "allow" is marked "fired"
        And the "or" group itself is marked "fired"
        And no operand of the "or" group carried a trace mark before Run was clicked
