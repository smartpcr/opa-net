@opa @ts_02
Feature: Parser
  Verify the documented behavior and configured acceptance contract.

  @PAR-001 @p0
  Scenario: PAR-001 - Parse valid Rego modules
    Given a source fixture for Parse valid Rego modules and its expected AST or diagnostic
    When parse the source in the selected Rego version
    Then the AST matches the fixture or the expected diagnostic identifies the offending token

  @PAR-002 @p0
  Scenario: PAR-002 - Reject invalid syntax
    Given a source fixture for Reject invalid syntax and its expected AST or diagnostic
    When parse the source in the selected Rego version
    Then the AST matches the fixture or the expected diagnostic identifies the offending token

  @PAR-003 @p1
  Scenario: PAR-003 - Parse empty policy
    Given a source fixture for Parse empty policy and its expected AST or diagnostic
    When parse the source in the selected Rego version
    Then the AST matches the fixture or the expected diagnostic identifies the offending token

  @PAR-004 @p1
  Scenario: PAR-004 - Parse comments and whitespace
    Given a source fixture for Parse comments and whitespace and its expected AST or diagnostic
    When parse the source in the selected Rego version
    Then the AST matches the fixture or the expected diagnostic identifies the offending token

  @PAR-005 @p0
  Scenario: PAR-005 - Parse multiline expressions
    Given a source fixture for Parse multiline expressions and its expected AST or diagnostic
    When parse the source in the selected Rego version
    Then the AST matches the fixture or the expected diagnostic identifies the offending token

  @PAR-006 @p1
  Scenario: PAR-006 - Parse escaped characters
    Given a source fixture for Parse escaped characters and its expected AST or diagnostic
    When parse the source in the selected Rego version
    Then the AST matches the fixture or the expected diagnostic identifies the offending token

  @PAR-007 @p1
  Scenario: PAR-007 - Parse Unicode strings
    Given a source fixture for Parse Unicode strings and its expected AST or diagnostic
    When parse the source in the selected Rego version
    Then the AST matches the fixture or the expected diagnostic identifies the offending token

  @PAR-008 @p1
  Scenario: PAR-008 - Parse raw strings
    Given a source fixture for Parse raw strings and its expected AST or diagnostic
    When parse the source in the selected Rego version
    Then the AST matches the fixture or the expected diagnostic identifies the offending token

  @PAR-009 @p0
  Scenario: PAR-009 - Parse reserved keywords
    Given a source fixture for Parse reserved keywords and its expected AST or diagnostic
    When parse the source in the selected Rego version
    Then the AST matches the fixture or the expected diagnostic identifies the offending token

  @PAR-010 @p1
  Scenario: PAR-010 - Parse deeply nested expressions
    Given a source fixture for Parse deeply nested expressions and its expected AST or diagnostic
    When parse the source in the selected Rego version
    Then the AST matches the fixture or the expected diagnostic identifies the offending token

  @PAR-011 @p1
  Scenario: PAR-011 - Report accurate error location
    Given a source fixture for Report accurate error location and its expected AST or diagnostic
    When parse the source in the selected Rego version
    Then the AST matches the fixture or the expected diagnostic identifies the offending token

  @PAR-012 @p1
  Scenario: PAR-012 - Reject malformed metadata annotations
    Given a source fixture for Reject malformed metadata annotations and its expected AST or diagnostic
    When parse the source in the selected Rego version
    Then the AST matches the fixture or the expected diagnostic identifies the offending token

  @PAR-013 @p1
  Scenario: PAR-013 - Parse Rego v0 syntax
    Given a source fixture for Parse Rego v0 syntax and its expected AST or diagnostic
    When parse the source in the selected Rego version
    Then the AST matches the fixture or the expected diagnostic identifies the offending token

  @PAR-014 @p0
  Scenario: PAR-014 - Parse Rego v1 syntax
    Given a source fixture for Parse Rego v1 syntax and its expected AST or diagnostic
    When parse the source in the selected Rego version
    Then the AST matches the fixture or the expected diagnostic identifies the offending token

  @PAR-015 @p2
  Scenario: PAR-015 - Parse extremely large policy files
    Given a source fixture for Parse extremely large policy files and its expected AST or diagnostic
    When parse the source in the selected Rego version
    Then the AST matches the fixture or the expected diagnostic identifies the offending token

