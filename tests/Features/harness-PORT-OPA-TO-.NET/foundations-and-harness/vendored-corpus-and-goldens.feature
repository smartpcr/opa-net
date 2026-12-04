@story-harness:PORT-OPA-TO-.NET @phase-foundations-and-harness @stage-vendored-corpus-and-goldens @setup-compose @e2e
Feature: Vendored Corpus and Goldens
    Stage 1.2 of Phase "Foundations and Harness": the OPA 1.23.0 conformance corpus, capabilities and
    off-gate goldens are compiled into the test assembly as EmbeddedResource and read in memory only.
    The archive matches its SOURCE.txt provenance, capabilities are pinned, and a golden whose recorded
    input SHA-256 no longer matches the corpus fails loudly, naming the input.

    @D3 @in-process @gate @E2E-P1-04
    Scenario: corpus integrity
        Given the embedded corpus archive "cases.tar.gz"
        When EmbeddedCorpus.Load() runs
        Then it yields 1208 entries
        And every corpus entry name ends with ".yaml" and has content
        And the archive SHA-256 equals the "archive_sha256" recorded in SOURCE.txt
        And SOURCE.txt records "corpus_entries" as 1208
        And SOURCE.txt records "tag" as "v1.23.0"
        And SOURCE.txt records "commit" starting with "7c0ba9d"
        And the corpus entry count is written to the test log

    @D3 @in-process @gate @E2E-P1-05
    Scenario: pinned capabilities
        Given the embedded "capabilities.json"
        When the capabilities document is deserialized
        Then it lists 207 builtins with unique names
        And its features are exactly
            | Feature          |
            | keywords_in_refs |
            | rego_v1          |
            | rego_v2          |
            | rego_v2_import   |
            | template_strings |
        And the capabilities SHA-256 equals the "capabilities.json_sha256" recorded in SOURCE.txt

    @A2 @golden @gate @E2E-P1-06
    Scenario Outline: stale golden detection
        Given the embedded "parse" goldens with their sidecar
        And the corpus input "<input>" is recorded in the sidecar
        When <tamper> for "<input>"
        And the stale golden check runs
        Then the stale golden check fails naming "<input>"
        And the failure names no other corpus input

        Examples:
            | input                                | tamper                                          |
            | logic_operators/rego_v2_import.yaml  | the sidecar SHA-256 is replaced with zeros      |
            | negation/test-not-body-rego-v2.yaml  | a byte is appended to the corpus input          |

    @A2 @golden @gate @E2E-P1-06
    Scenario: committed goldens are not stale
        Given the embedded "parse" goldens with their sidecar
        When the stale golden check runs
        Then the stale golden check passes
        And the sidecar records the SHA-256 of every corpus input
