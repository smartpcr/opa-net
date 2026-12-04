@story-harness:PORT-OPA-TO-.NET @phase-foundations-and-harness @stage-value-model-and-store @setup-compose @e2e
Feature: Value Model and Store
    Stage 1.4 of Phase "Foundations and Harness": Rego values follow OPA's total order,
    numbers compare exactly beyond float64 precision, strings index by Unicode code point,
    raw number text survives a JSON round trip, and InMemoryStore read transactions are
    snapshot-isolated from later commits.

    @A5 @in-process @gate @E2E-P1-12
    Scenario: total order
        Given the Rego values in this order
            | Value  |
            | set()  |
            | {}     |
            | []     |
            | "a"    |
            | 0      |
            | true   |
            | false  |
            | null   |
        When the values are sorted with CompareTo
        Then the sorted values are
            | Value  |
            | null   |
            | false  |
            | true   |
            | 0      |
            | "a"    |
            | []     |
            | {}     |
            | set()  |
        And sorting the same values in reverse input order gives the same result

    @A5 @in-process @gate @E2E-P1-13
    Scenario: exact big numbers
        Given the JSON numbers "12345678901234567890" and "12345678901234567891" parsed with RegoJson
        When the two parsed numbers are compared
        Then the two numbers are unequal and the first sorts before the second
        And the JSON numbers "1.0" and "1" parsed with RegoJson are equal and hash identically

    @A5 @in-process @gate @E2E-P1-13
    Scenario: code-point strings
        Given the RegoString decoded from the escaped text "\U0001F600a"
        When CodePointLength and Substring(1, 1) are evaluated
        Then the code-point length is 2
        And the substring is "a"

    @A5 @in-process @gate @E2E-P1-13
    Scenario: raw number round trip
        Given the input JSON
            """
            {"n": 1e400}
            """
        When it is read with RegoJson.Read and written back with RegoJson.Write
        Then the written JSON text contains "1e400" unchanged
        And the value at "n" is a number whose raw text is "1e400"

    @in-process @gate @E2E-P1-14
    Scenario: snapshot isolation
        Given an InMemoryStore where "/a" holds "old"
        And an open read transaction on the store
        When a write transaction sets "/a" to "new" and commits
        Then the open read transaction still reads "old" at "/a"
        And a new read transaction reads "new" at "/a"
