@story-harness:PORT-OPA-TO-.NET @phase-bundles-and-cli @stage-opanet-cli-commands @setup-compose @e2e
Feature: Opanet CLI Commands
    Stage 5.2 of Phase "Bundles and CLI": the opanet command line (eval, fmt, check, parse, build). The whole program is
    CliApp.Run(args, IConsole, IFileSystemView), so the logic scenarios run in memory (InMemoryFileSystemView and a
    StringConsole) and the A12b scenarios run against real files (PhysicalFileSystemView over a TempDirFixture). On the
    gate (OPANET_E2E_FS_ROOT unset) the TempDirFixture lives under the OS temp dir; on the compose path
    TMPDIR=OPANET_E2E_FS_ROOT=/e2e-fs. Exit codes: 0 ok, 1 policy error or --fail condition, 2 usage error.
    Table cells use a literal \n for a line break.

    @a12a @golden @in-process @gate
    Scenario: A12a eval output shape
        Given an opanet in-memory file view seeded with the committed CLI golden inputs "policy/authz.rego" and "input.json"
        And the committed CLI goldens are not stale
        When opanet runs "eval -d policy/ -i input.json data.authz.allow --format json"
        Then the opanet stdout equals the committed CLI golden "eval-authz.json"
        And the opanet stderr is empty
        And the opanet exit code is 0

    @usage-error @in-process @gate
    Scenario Outline: usage error
        Given an opanet in-memory file view with these files:
            | path              | content                                          |
            | policy/authz.rego | package authz\n\nallow if input.user == "admin"\n |
            | input.json        | {"user":"admin"}                                 |
        When opanet runs "eval --rego-version <version> -d policy/ -i input.json data.authz.allow"
        Then the opanet exit code is 2
        And the opanet stderr names "opanet_invalid_rego_version"
        And the opanet stdout is empty

        Examples:
            | version |
            | 0       |
            | 3       |

    @usage-error @in-process @gate
    Scenario: a supported rego version is not a usage error
        Given an opanet in-memory file view with these files:
            | path              | content                                          |
            | policy/authz.rego | package authz\n\nallow if input.user == "admin"\n |
            | input.json        | {"user":"admin"}                                 |
        When opanet runs "eval --rego-version 2 -d policy/ -i input.json data.authz.allow"
        Then the opanet exit code is 0
        And the opanet stderr does not name "opanet_invalid_rego_version"

    @fail-on-undefined @in-process @gate
    Scenario Outline: fail on undefined
        Given an opanet in-memory file view with these files:
            | path              | content                                          |
            | policy/authz.rego | package authz\n\nallow if input.user == "admin"\n |
            | input.json        | <input>                                          |
        When opanet runs "eval <flags> -d policy/ -i input.json data.authz.allow"
        Then the opanet exit code is <exit>
        And the opanet stdout is a JSON eval result that is <shape>

        Examples:
            | input            | flags  | exit | shape     |
            | {"user":"bob"}   | --fail | 1    | undefined |
            | {"user":"bob"}   |        | 0    | undefined |
            | {"user":"admin"} | --fail | 0    | true      |

    @a12b @fmt @local-fs @gate
    Scenario: A12b fmt -w on disk
        Given an opanet TempDirFixture working directory
        And the file "a.rego" in the opanet working directory holds:
            """
            package a
            allow if { input.x == 1
              input.y == 2 }
            """
        When opanet runs "fmt -w a.rego" with PhysicalFileSystemView
        Then the opanet exit code is 0
        And the file "a.rego" on disk equals the formatter output of its original text
        And the file "a.rego" on disk differs from its original text
        When opanet runs "fmt -w a.rego" with PhysicalFileSystemView again
        Then the opanet exit code is 0
        And the file "a.rego" on disk is byte-identical to the first run's output
        And disposing the opanet TempDirFixture deletes its directory

    @a12b @build @s7 @local-fs @gate
    Scenario Outline: A12b build to disk
        Given an opanet TempDirFixture working directory
        And the opanet working directory holds these files:
            | path                   | content                                                                       |
            | policy/authz.rego      | package authz\n\ndefault allow := false\n\nallow if input.user in data.authz.admins\n |
            | policy/authz/data.json | {"admins":["alice"]}                                                          |
            | input.json             | <input>                                                                       |
        When opanet runs "build -b policy/ -o bundle.tar.gz" with PhysicalFileSystemView
        Then the opanet exit code is 0
        And the file "bundle.tar.gz" exists on disk and starts with the gzip magic bytes
        When opanet runs "eval -b bundle.tar.gz -i input.json data.authz.allow" with PhysicalFileSystemView as "bundle"
        And opanet runs "eval -d policy/ -i input.json data.authz.allow" with PhysicalFileSystemView as "source"
        Then the "bundle" and "source" opanet runs both exit 0 with identical stdout
        And the "bundle" opanet run's stdout is a JSON eval result that is <allowed>
        And disposing the opanet TempDirFixture deletes its directory

        Examples:
            | input            | allowed |
            | {"user":"alice"} | true    |
            | {"user":"bob"}   | false   |
