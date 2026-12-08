@opa @ts_21
Feature: High availability
  Verify the documented behavior and configured acceptance contract.

  @HA-001 @p0
  Scenario: HA-001 - Deploy multiple OPA replicas
    Given three independent OPA replicas behind a load balancer using a shared bundle source
    When exercise Deploy multiple OPA replicas during continuous requests
    Then healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

  @HA-002 @p0
  Scenario: HA-002 - Distribute traffic across replicas
    Given three independent OPA replicas behind a load balancer using a shared bundle source
    When exercise Distribute traffic across replicas during continuous requests
    Then healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

  @HA-003 @p0
  Scenario: HA-003 - Terminate one replica
    Given three independent OPA replicas behind a load balancer using a shared bundle source
    When exercise Terminate one replica during continuous requests
    Then healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

  @HA-004 @p0
  Scenario: HA-004 - Recover terminated replica
    Given three independent OPA replicas behind a load balancer using a shared bundle source
    When exercise Recover terminated replica during continuous requests
    Then healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

  @HA-005 @p1
  Scenario: HA-005 - Scale replicas horizontally
    Given three independent OPA replicas behind a load balancer using a shared bundle source
    When exercise Scale replicas horizontally during continuous requests
    Then healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

  @HA-006 @p1
  Scenario: HA-006 - Remove replicas while traffic is active
    Given three independent OPA replicas behind a load balancer using a shared bundle source
    When exercise Remove replicas while traffic is active during continuous requests
    Then healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

  @HA-007 @p0
  Scenario: HA-007 - Distribute identical bundles to replicas
    Given three independent OPA replicas behind a load balancer using a shared bundle source
    When exercise Distribute identical bundles to replicas during continuous requests
    Then healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

  @HA-008 @p0
  Scenario: HA-008 - Measure policy revision convergence
    Given three independent OPA replicas behind a load balancer using a shared bundle source
    When exercise Measure policy revision convergence during continuous requests
    Then healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

  @HA-009 @p0
  Scenario: HA-009 - Detect inconsistent policy revisions
    Given three independent OPA replicas behind a load balancer using a shared bundle source
    When exercise Detect inconsistent policy revisions during continuous requests
    Then healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

  @HA-010 @p0
  Scenario: HA-010 - Compare decisions across replicas
    Given three independent OPA replicas behind a load balancer using a shared bundle source
    When exercise Compare decisions across replicas during continuous requests
    Then healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

  @HA-011 @p0
  Scenario: HA-011 - Rolling upgrade under load
    Given three independent OPA replicas behind a load balancer using a shared bundle source
    When exercise Rolling upgrade under load during continuous requests
    Then healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

  @HA-012 @p0
  Scenario: HA-012 - Rollback under load
    Given three independent OPA replicas behind a load balancer using a shared bundle source
    When exercise Rollback under load during continuous requests
    Then healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

  @HA-013 @p1
  Scenario: HA-013 - Availability-zone failure
    Given three independent OPA replicas behind a load balancer using a shared bundle source
    When exercise Availability-zone failure during continuous requests
    Then healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

  @HA-014 @p0
  Scenario: HA-014 - Management-plane outage
    Given three independent OPA replicas behind a load balancer using a shared bundle source
    When exercise Management-plane outage during continuous requests
    Then healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

  @HA-015 @p1
  Scenario: HA-015 - Network partition between agents
    Given three independent OPA replicas behind a load balancer using a shared bundle source
    When exercise Network partition between agents during continuous requests
    Then healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

  @HA-016 @p0
  Scenario: HA-016 - Restore service after complete deployment outage
    Given three independent OPA replicas behind a load balancer using a shared bundle source
    When exercise Restore service after complete deployment outage during continuous requests
    Then healthy replicas return correct decisions and converge to the intended revision within the configured recovery objective

