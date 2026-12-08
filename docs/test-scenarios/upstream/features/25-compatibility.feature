@opa @ts_25
Feature: Compatibility
  Verify the documented behavior and configured acceptance contract.

  @CPT-001 @p0
  Scenario: CPT-001 - Linux AMD64
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under Linux AMD64
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-002 @p0
  Scenario: CPT-002 - Linux ARM64
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under Linux ARM64
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-003 @p0
  Scenario: CPT-003 - Windows AMD64
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under Windows AMD64
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-004 @p1
  Scenario: CPT-004 - macOS AMD64
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under macOS AMD64
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-005 @p1
  Scenario: CPT-005 - macOS ARM64
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under macOS ARM64
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-006 @p0
  Scenario: CPT-006 - Supported Go compiler versions
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under Supported Go compiler versions
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-007 @p1
  Scenario: CPT-007 - Rego v0 compatibility mode
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under Rego v0 compatibility mode
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-008 @p0
  Scenario: CPT-008 - Rego v1 policies
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under Rego v1 policies
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-009 @p1
  Scenario: CPT-009 - Mixed-version policy modules
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under Mixed-version policy modules
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-010 @p0
  Scenario: CPT-010 - Previous-version policy bundles
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under Previous-version policy bundles
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-011 @p0
  Scenario: CPT-011 - REST API backward compatibility
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under REST API backward compatibility
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-012 @p0
  Scenario: CPT-012 - Go SDK backward compatibility
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under Go SDK backward compatibility
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-013 @p0
  Scenario: CPT-013 - Wasm ABI compatibility
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under Wasm ABI compatibility
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-014 @p1
  Scenario: CPT-014 - Built-in capability compatibility
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under Built-in capability compatibility
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-015 @p0
  Scenario: CPT-015 - Configuration compatibility across upgrades
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under Configuration compatibility across upgrades
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-016 @p0
  Scenario: CPT-016 - JSON and YAML interoperability
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under JSON and YAML interoperability
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-017 @p1
  Scenario: CPT-017 - Cross-platform path handling
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under Cross-platform path handling
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

  @CPT-018 @p1
  Scenario: CPT-018 - UTF-8 and Unicode interoperability
    Given a pinned OPA revision and reference corpus of allow, deny and undefined decisions
    When run the corpus under UTF-8 and Unicode interoperability
    Then supported combinations return equivalent decisions and unsupported combinations fail explicitly

