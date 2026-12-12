@opanet @ts_02 @rego @parser
Feature: Parser
  OpaNet acceptance scenarios for catalog TS-02. Coverage map: docs/test-scenarios/coverage-map.md
  The parser is OpaNet.Syntax (lossless tree with error nodes). Goldens come from the real opa 1.23.0 binary
  (testdata/opa-1.23.0/goldens), regenerated off-gate by scripts/regen-goldens.ps1 and never edited by hand.

  @PAR-001 @p0 @E2E-P2-01 @E2E-P2-10 @E2E-P5-09 @golden @gate @existing
  Scenario: PAR-001 - Parse valid Rego modules
    Given every module of the embedded 1.23.0 corpus, parsed at V2 if it imports rego.v2 and at V1 otherwise
    When each syntax tree is printed back and each lowered module is written with AstJsonWriter
    Then the printed bytes equal the input bytes for every module
    And the AST JSON equals the committed opa parse --format json golden, with a mismatch report naming the module and the first differing JSON path
    And opanet parse --format json --rego-version 1 policy/authz.rego equals goldens/cli/parse-authz.json

  @PAR-002 @p0 @E2E-P2-02 @E2E-P2-14 @E2E-P2-06 @PAR-CLI-07 @in-process @gate @existing
  Scenario Outline: PAR-002 - Reject invalid syntax
    Given the source <source>
    When it is parsed at V2
    Then no exception escapes the parser and the tree contains an ErrorNode
    And a rego_parse_error diagnostic is reported at row <row>
    And printing the tree reproduces the source exactly

    Examples:
      | source                                  | row |
      | "package p\nallow if {"                 | 2   |
      | "package p\nallow if input.a =="        | 2   |
      | "package p\nallow if input.a or"        | 2   |
      | "package"                               | 1   |
      | "package p\nx := [1, 2"                 | 2   |

  @PAR-003 @p1 @PAR-LANG-10 @golden @gate @new
  Scenario Outline: PAR-003 - Parse empty policy
    Given the fixture <file> under testdata/opa-1.23.0/cli/parse-errors/ and its opa parse --format json golden
    When it is parsed by OpaNet.Syntax at V1 and V2 and by opanet parse --format json
    Then the outcome is <outcome>
    And the output equals the golden

    Examples:
      | file              | outcome                                                     |
      | empty.rego        | rego_parse_error with the golden's empty-module message, exit code 1 |
      | comments.rego     | rego_parse_error with the golden's empty-module message, exit code 1 |
      | package-only.rego | a module with package p and zero rules, exit code 0         |

  @PAR-004 @p1 @E2E-P2-01 @E2E-P2-10 @E2E-P2-11 @PAR-CLI-07 @golden @gate @existing
  Scenario: PAR-004 - Parse comments and whitespace
    Given every corpus module, including line comments, blank lines and tab and space indentation
    When it is parsed, printed back, written as AST JSON and formatted
    Then the printed bytes equal the input, so comments and whitespace survive as trivia
    And the comments in the AST JSON equal the opa parse golden, and Formatter.Format output equals the opa fmt golden byte for byte

  @PAR-005 @p0 @E2E-P2-01 @E2E-P2-10 @golden @gate @existing
  Scenario: PAR-005 - Parse multiline expressions
    Given corpus modules with array, object and comprehension literals spanning several lines and the multi-line template strings of "stringinterpolation/test-string_interpolation_multi-line"
    When they are parsed and lowered
    Then each AST JSON, including term locations, equals the opa parse golden

  @PAR-006 @p1 @E2E-P2-10 @E2E-P2-09 @E2E-P1-13 @golden @gate @existing
  Scenario: PAR-006 - Parse escaped characters
    Given corpus module text containing $"\t\n\"" (stringinterpolation) and json.unmarshal("\"\\ud800\"") (jsonbuiltins)
    When it is parsed and written as AST JSON
    Then the decoded string values equal the opa parse golden
    And the JSON input string "\ud83d\ude00a" has code-point length 2 (E2E-P1-13)

  @PAR-007 @p1 @E2E-P2-10 @E2E-P2-09 @E2E-P1-13 @golden @gate @existing
  Scenario: PAR-007 - Parse Unicode strings
    Given corpus modules with literals such as "åäö", "日本語" and "😀" and the line x := "\u00e9" + y
    When they are parsed
    Then the AST JSON equals the opa parse golden
    And the LSP position of y (line 0, character 11) converts to code-point column 12 and back (E2E-P2-09)

  @PAR-008 @p1 @E2E-P2-01 @E2E-P2-10 @golden @gate @existing
  Scenario: PAR-008 - Parse raw strings
    Given corpus modules that use backtick raw strings in "logic_operators", "jsonbuiltins", "graphql" and "jwtverifyrsa"
    When they are parsed and written as AST JSON
    Then each module round-trips byte for byte and its raw-string values, unescaped, equal the opa parse golden

  @PAR-009 @p0 @PAR-LANG-11 @E2E-P2-06 @E2E-P2-10 @golden @gate @new
  Scenario Outline: PAR-009 - Parse reserved keywords
    Given the module "package p" followed by <rule>
    When it is parsed with RegoEngineBuilder.WithRegoVersion(<baseline>) and with opanet parse --format json
    Then <outcome>

    Examples:
      | rule                         | baseline | outcome                                                                   |
      | every := 1                   | V1       | rego_parse_error with the golden's code, message, row and column; exit 1 |
      | every := 1                   | V2       | rego_parse_error with the golden's code, message, row and column; exit 1 |
      | in := 1                      | V1       | rego_parse_error with the golden's code, message, row and column; exit 1 |
      | or := 1                      | V2       | rego_parse_error, as E2E-P2-06 already asserts                            |
      | p if { data.foo.every == 1 } | V1       | parses; the AST JSON equals the golden (keywords are allowed inside refs) |

  @PAR-010 @p1 @E2E-P2-08 @in-process @gate @existing
  Scenario: PAR-010 - Parse deeply nested expressions
    Given an expression wrapped in 1,001 levels of parentheses
    When it is parsed
    Then a parse diagnostic is returned
    And the test process is still alive, with no StackOverflowException

  @PAR-011 @p1 @PAR-LANG-10 @E2E-P2-02 @E2E-P2-09 @PAR-CLI-07 @golden @gate @new
  Scenario Outline: PAR-011 - Report accurate error location
    Given the fixture <file> and its opa parse --format json golden
    When it is parsed by OpaNet.Syntax and by opanet parse --format json, and opened in the language server
    Then every error's code, message, row and column equal the golden and opanet parse exits 1
    And the LSP diagnostic is on the golden row at the UTF-16 character mapped from the golden's code-point column

    Examples:
      | file              |
      | broken.rego       |
      | unterminated.rego |

  @PAR-012 @p1 @PAR-LANG-10 @golden @gate @new
  Scenario Outline: PAR-012 - Reject malformed metadata annotations
    Given a module whose "# METADATA" block is <annotation>, and its opa parse --format json golden
    When it is parsed at V2
    Then a rego_parse_error is reported whose message, row and column equal the golden
    And printing the tree still reproduces the source byte for byte

    Examples:
      | annotation                                   |
      | invalid YAML: title: [unclosed               |
      | scope: nowhere                               |
      | scope: rule, placed above the package line   |

  @PAR-013 @p1 @na
  Scenario: PAR-013 - Parse Rego v0 syntax
    Given the behavior is not applicable to OpaNet: Rego v0 is excluded (C-2, D6); a v0 request fails with opanet_invalid_rego_version (E2E-P4-04, E2E-P5-07) and v0-only syntax is rejected at V1 and V2 (PAR-LANG-11)

  @PAR-014 @p0 @PAR-LANG-11 @E2E-P2-01 @E2E-P2-06 @E2E-P4-06 @golden @gate @new
  Scenario Outline: PAR-014 - Parse Rego v1 syntax
    Given the module "package p" followed by <rule>
    When it is parsed and compiled at V1 and at V2
    Then <outcome>

    Examples:
      | rule                                  | outcome                                                                  |
      | p { true }                            | rego_parse_error with the golden's message, row and column at both baselines |
      | deny[msg] { msg := "x" }              | rego_parse_error with the golden's message, row and column at both baselines |
      | q[k] = v { k := "a"; v := 1 }         | rego_parse_error with the golden's message, row and column at both baselines |
      | p contains x if { some x in [1] }     | parses at both baselines; the AST JSON equals the golden                  |

  @PAR-015 @p2 @PAR-PERF-01 @in-process @gate @new
  Scenario Outline: PAR-015 - Parse extremely large policy files
    Given a module generated in memory from seed 1 containing <content>
    When it is parsed at V2, lowered and compiled with RegoEngineBuilder.Build()
    Then there are zero diagnostics and <check>
    And printing the tree reproduces the generated text byte for byte
    And the ParseLargeModule benchmark smoke test returns the same count, with no timing threshold (NG-8)

    Examples:
      | content                                       | check                                                                 |
      | 20,000 rules r_<n> if input.x == <n>          | 20,000 rules are lowered and data.p.r_19999 with {"x": 19999} is true |
      | one rule whose value is a 1 MiB string        | the string keeps 1,048,576 code points                                |
      | one rule whose value is a 100,000-number array | the array keeps 100,000 elements                                     |
