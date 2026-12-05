@story-harness:PORT-OPA-TO-.NET @phase-web-designer @stage-run-panel-and-trace-overlay @setup-inline @e2e
Feature: Run panel and trace overlay
    Stage 8.4 of Phase "Web Designer" (S6): the run panel sends the unsaved buffers, the query and the input JSON to
    `POST /api/v1/eval` with `trace: "full"`; the trace overlay maps each `TraceEvent.location` onto the current
    `ModuleModel` ranges and marks fresh, modelled blocks fired / failed / not-reached; stale rules and `code` rules
    never carry an overlay state; a `422 { errors }` lands in the Problems panel and no result is shown.
    The scenarios run the QA-owned Vitest + jsdom spec web-designer/vitest/run-overlay.e2e.test.tsx, which renders
    App.tsx's run wiring through the production useRunWiring hook that App.tsx itself calls (WorkspaceStore,
    RunController + EvalApi over a mocked fetch, active document, useRunView, editor version, Run action) feeding
    ProblemsPanel, RunPanel and BlockCanvas the way App.tsx does (the document version is read through the real
    EditorBridge) and types the query and input
    and clicks Run like a user. The fixture is the QA-owned authz.rego module (web-designer/vitest/authz-run-fixture.ts),
    whose ranges are located by snippet; trace locations carry the exact source text of the block they name:
      r1 allow (boolean) > b2 (all) > b3 `input.method == "GET"`, b4 `input.user.role == "admin"`,
                                      b5 `input.user.active == true` (compare)
      r6 audit (set)     > b7 (all) > b8 `msg := input.user.name` (assign)
      r9 labels (code)
    No host is contacted; node_modules is restored with `npm ci` from the committed package-lock.json when absent.

    Background:
        Given the designer node_modules restored by npm ci
        And the run query "data.authz.allow" with the input JSON "{"user": {"role": "guest", "active": true}}"

    @E2E-P8-17 @web-designer @in-process @gate
    Scenario: trace overlay mapping
        Given the authz.rego run fixture open in the designer with an unsaved buffer and no stale rules
        And a mocked eval response 200 with no results and the trace:
            | op    | at |
            | enter | r1 |
            | exit  | b3 |
            | fail  | b4 |
        When Run is clicked once per mocked eval response
        Then exactly one eval request was sent, carrying the unsaved buffer of "policies/authz.rego", the query, the input and trace "full"
        And every trace event of run 1 is located at its block's exact source text in "policies/authz.rego"
        And after run 1 the run panel shows the outcome "result" with the result "No results (undefined)."
        And after run 1 the canvas shows the trace states:
            | block | state       |
            | r1    | failed      |
            | b2    | failed      |
            | b3    | fired       |
            | b4    | failed      |
            | b5    | not-reached |
            | r6    | not-reached |
            | b7    | not-reached |
            | b8    | not-reached |
        And after run 1 the code rule "r9" shows no trace state
        And after run 1 no overlay notice is shown and the Problems panel is empty

    @E2E-P8-18 @web-designer @in-process @gate
    Scenario: no overlay on stale rules
        Given the authz.rego run fixture open in the designer with an unsaved buffer and the stale rule "r6"
        And a mocked eval response 200 with no results and the trace:
            | op    | at |
            | exit  | b3 |
            | enter | r6 |
            | eval  | b8 |
            | exit  | b8 |
            | exit  | r6 |
            | exit  | r9 |
        When Run is clicked once per mocked eval response
        Then the run 1 trace events at "r6, b8" lie inside the stale rule "r6" and no other rule
        And after run 1 the stale rule "r6" is badged stale and it and every block inside it show no trace state
        And after run 1 the code rule "r9" shows no trace state
        And after run 1 the canvas shows the trace states:
            | block | state       |
            | b3    | fired       |
            | b4    | not-reached |
            | b5    | not-reached |
        And after run 1 no overlay notice is shown and the Problems panel is empty

    @E2E-P8-19 @web-designer @in-process @gate
    Scenario: compile errors to problems
        Given the authz.rego run fixture open in the designer with an unsaved buffer and no stale rules
        And a mocked eval response 200 with the result "true" and the trace:
            | op   | at |
            | exit | b3 |
        And a mocked eval response 422 with the single error "rego_unsafe_var_error" "var x is unsafe" at "policies/authz.rego" row 4 col 3 text "input"
        When Run is clicked once per mocked eval response
        Then after run 1 the run panel shows the outcome "result" with the result "true"
        And after run 1 the canvas shows the trace states:
            | block | state |
            | b3    | fired |
        And exactly 2 eval requests were sent
        And after run 2 the Problems panel lists exactly one problem, from the run: "rego_unsafe_var_error" "var x is unsafe" at "policies/authz.rego:4:3"
        And after run 2 no result is shown
        And after run 2 the run panel shows the outcome "compileErrors" with the alert "The policy did not compile; see the Problems panel. (1 error)"
        And after run 2 no block shows a trace state and no overlay notice is shown
