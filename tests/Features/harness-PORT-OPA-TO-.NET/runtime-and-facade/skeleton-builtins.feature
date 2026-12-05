@story-harness:PORT-OPA-TO-.NET @phase-runtime-and-facade @stage-skeleton-builtins @setup-inline @e2e
Feature: Skeleton Builtins
    Stage 4.3 of Phase "Runtime and Facade": the runtime ships the architecture.md 2.3.1 skeleton builtin set through
    DefaultBuiltins.Registry. sprintf formats exactly as Go's fmt.Sprintf, json.unmarshal keeps big integers exact,
    Capabilities.CreateSupported(registry.Names) advertises every skeleton builtin and nothing unimplemented, and every
    builtin a discovered rego.v2 corpus file references has a registered implementation. Everything runs in-process
    with an injected FakeClock and SeededRandom against the embedded capabilities.json and corpus.

    @sprintf-parity @in-process @gate
    Scenario: sprintf parity
        Given the skeleton-builtins expression:
            """
            sprintf("%v|%d|%.2f|%q", [[1,"a"], 42, 3.14159, "x"])
            """
        When the skeleton-builtins expression is evaluated with the default registry
        Then the skeleton-builtins result is the string:
            """
            [1, "a"]|42|3.14|"x"
            """

    @big-number-json-unmarshal @in-process @gate
    Scenario: big number through json.unmarshal
        Given the skeleton-builtins expression:
            """
            json.unmarshal("12345678901234567890") + 1
            """
        When the skeleton-builtins expression is evaluated with the default registry
        Then the skeleton-builtins result is the exact integer 12345678901234567891

    @supported-profile @in-process @gate
    Scenario: supported profile matches registry
        Given the default skeleton-builtins registry
        When Capabilities.CreateSupported is computed from the registry names
        Then the supported profile contains every skeleton builtin of architecture.md 2.3.1:
            | group                    | builtins                                                                                                       |
            | Operators and comparison | assign, eq, equal, neq, lt, lte, gt, gte, internal.member_2, internal.member_3                                 |
            | Numbers                  | plus, minus, mul, div, rem, abs, round, ceil, floor, numbers.range, to_number, format_int                      |
            | Aggregates               | count, sum, product, max, min, sort                                                                            |
            | Sets                     | and, or, intersection, union                                                                                   |
            | Strings                  | concat, contains, startswith, endswith, lower, upper, split, trim_space, replace, indexof, substring, sprintf   |
            | Types                    | is_string, is_number, is_boolean, is_array, is_set, is_object, is_null, type_name                              |
            | Arrays and objects       | array.concat, array.slice, object.get, object.keys, object.remove, object.union, object.filter                 |
            | Encoding                 | json.marshal, json.unmarshal, base64.encode, base64.decode                                                     |
            | Other                    | walk, print, internal.print, trace, internal.template_string                                                   |
        And the supported profile does not contain "crypto.sha256"
        And the supported profile advertises only builtins the registry implements
        And the registry validates against the supported profile without error

    @v2-builtin-coverage @in-process @gate
    Scenario: v2 builtin coverage
        Given the discovered rego.v2 files of the embedded corpus
        When the skeleton-builtins coverage scan collects every builtin their modules and queries call
        Then the scan references at least "assign" and "eq"
        And every referenced builtin has a registered implementation in the default registry
        And the same scan flags "crypto.sha256" as unregistered when a query calls it
