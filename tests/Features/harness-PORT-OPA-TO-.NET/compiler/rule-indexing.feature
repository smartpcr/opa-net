@story-harness:PORT-OPA-TO-.NET @phase-compiler @stage-rule-indexing @setup-inline @e2e
Feature: Rule Indexing
    Stage 3.5 of Phase "Compiler": BuildRuleIndices attaches a RuleIndex to every ruleset in the rule tree, so a
    lookup against an input returns only the rules that may match it. Equality on an input ref is indexed by value,
    and at V2 each alternative of an `or` operand is indexed under its own value. Everything runs in-process through
    CompilerPipeline.CreateDefault on the pinned Capabilities.Opa_1_23_0 profile; modules are parsed at the V1
    baseline and `import rego.v2` raises a module to V2.

    @equality-indexing @in-process @gate
    Scenario: equality indexing
        Given 100 rules "allow if input.method == <M_i>" in package "p" with distinct methods, rule 37 using "GET"
        When the rule-indexing module is compiled
        And the index of "data.p.allow" is queried with input.method = "GET"
        Then the rule-indexing compilation raises no error and ran stage "BuildRuleIndices"
        And the ruleset "data.p.allow" holds 100 rules and the index returns all of them when indexing is bypassed
        And exactly 1 candidate is returned and it is rule 37
        And the candidate body compares input.method with "GET"
        And querying the index with input.method = "M5" returns only rule 5
        And querying the index with input.method = "PUT" returns no candidate

    @or-operand-indexing @in-process @gate
    Scenario: or-operand indexing
        Given a V2 module in package "p" with the rules:
            | rule                                                    |
            | allow if input.method == "GET" or input.method == "HEAD" |
            | allow if input.method == "POST"                         |
        When the rule-indexing module is compiled
        And the index of "data.p.allow" is queried with input.method = "HEAD"
        Then the rule-indexing compilation raises no error and ran stage "BuildRuleIndices"
        And the rule-indexing module has Rego version "V2"
        And exactly 1 candidate is returned and it is rule 0
        And querying the index with input.method = "GET" returns only rule 0
        And querying the index with input.method = "POST" returns only rule 1
        And querying the index with input.method = "PUT" returns no candidate
