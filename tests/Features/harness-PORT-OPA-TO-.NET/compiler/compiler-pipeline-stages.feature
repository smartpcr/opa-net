@story-harness:PORT-OPA-TO-.NET @phase-compiler @stage-compiler-pipeline-stages @setup-inline @e2e
Feature: Compiler Pipeline Stages
    Stage 3.2 of Phase "Compiler": CompilerPipeline runs OPA's compiler stages, named and ordered as compile.go at
    commit 7c0ba9d (v1.23.0), raises OPA's error codes and messages verbatim, accounts for every compile-time corpus
    case, and honours StopAfter. Everything is in-process against the pinned Capabilities.Opa_1_23_0 profile; the
    corpus and exclusions.json are the resources embedded in OpaNet.Conformance.

    @stage-order @A4 @in-process @gate
    Scenario: stage order
        Given the constructed default CompilerPipeline
        When its stage names are listed
        Then apart from RewriteNegationV2 they equal the committed upstream list in order
            | stage                      |
            | ResolveRefs                |
            | CheckUnusedImports         |
            | InitLocalVarGen            |
            | RewriteRuleHeadRefs        |
            | CheckKeywordOverrides      |
            | CheckDuplicateImports      |
            | RemoveImports              |
            | SetModuleTree              |
            | SetRuleTree                |
            | RewriteLocalVars           |
            | RewriteTemplateStrings     |
            | CheckVoidCalls             |
            | RewritePrintCalls          |
            | RewriteExprTerms           |
            | ParseMetadataBlocks        |
            | SetAnnotationSet           |
            | RewriteRegoMetadataCalls   |
            | SetGraph                   |
            | RewriteComprehensionTerms  |
            | RewriteRefsInHead          |
            | RewriteWithValues          |
            | CheckRuleConflicts         |
            | CheckUndefinedFuncs        |
            | CheckSafetyRuleHeads       |
            | CheckSafetyRuleBodies      |
            | RewriteEquals              |
            | RewriteDynamicTerms        |
            | RewriteTestRulesForTracing |
            | CheckRecursion             |
            | CheckTypes                 |
            | CheckUnsafeBuiltins        |
            | CheckDeprecatedBuiltins    |
            | BuildRuleIndices           |
            | BuildComprehensionIndices  |
            | BuildRequiredCapabilities  |
        And RewriteNegationV2 appears at most once and never before ResolveRefs
        And every stage name is unique
        And compiling a valid module executes every listed stage in that order

    @unsafe-var @A4 @in-process @gate
    Scenario: unsafe variable message
        Given a v1 module "test-0.rego" whose first line is "package x p if { x > 1 }"
        When the modules are compiled
        Then exactly 1 error is raised
        And error 1 has code "rego_unsafe_var_error"
        And error 1 has message "var x is unsafe"
        And error 1 is located at "test-0.rego" row 1

    @recursion @A4 @in-process @gate
    Scenario: recursion
        Given a v1 module "test-0.rego" with the lines
            | line      |
            | package x |
            | p if q    |
            | q if p    |
        When the modules are compiled
        Then every error has code "rego_recursion_error"
        And a recursion error names rule "data.x.p" in the cycle "data.x.p -> data.x.q -> data.x.p"
        And a recursion error names rule "data.x.q" in the cycle "data.x.q -> data.x.p -> data.x.q"
        And compilation stopped after stage "CheckRecursion"

    @corpus @A4 @in-process @gate
    Scenario: A4 compile-time cases
        Given every corpus case asserting want_error_code with a compile-time code
        When each case is compiled directly through the default CompilerPipeline
        Then each case passes, is excluded with reason and owner, or is classified unsupported_builtin
        And the error-text pass count is logged separately from code-only passes
        And the classifier is not vacuous on these control cases
            | module                              | want_error_code       | want_error          | outcome             |
            | package x\n\np if { x > 1 }\n       | rego_unsafe_var_error | var x is unsafe     | error_text_pass     |
            | package x\n\np if { x > 1 }\n       | rego_unsafe_var_error |                     | code_pass           |
            | package x\n\np if { x > 1 }\n       | rego_unsafe_var_error | var y is unsafe     | fail                |
            | package x\n\np if { x > 1 }\n       | rego_type_error       |                     | fail                |
            | package x\n\np := 1\n               | rego_compile_error    |                     | fail                |
            | package x\n\np := test.sleep("1")\n | rego_type_error       |                     | unsupported_builtin |

    @stop-after @A13 @in-process @gate
    Scenario: StopAfter
        Given a pipeline with StopAfter("CheckTypes")
        And a v1 module "test-0.rego" with the lines
            | line                 |
            | package x            |
            | p if input.a == 1    |
        When the modules are compiled
        Then no error is raised
        And the last executed stage is "CheckTypes"
        And stage "BuildRuleIndices" did not execute
        And no rule index is attached to the result
        And no stage after "CheckTypes" executed
