@story-harness:IMPLEMENT-E2E-USING- @phase-engine-and-fixture-actions-h1 @stage-fixture-and-file-system-drivers @setup-compose @e2e
Feature: engine_and_fixture_actions_h1_fixture_and_file_system_drivers
    Fixture and File System Drivers, Stage 2.2 of Phase "Engine and Fixture Actions H1" (story
    harness:IMPLEMENT-E2E-USING-). FileSystemDriver backs fixture.workspace, fixture.writeFiles, fixture.copy,
    fixture.generate and fs.*: a workspace is a TempDirFixture registered on the case's ResourceStack, so case.end deletes
    it; text is UTF-8 without a BOM with line endings as authored; fixture.generate draws from a driver-owned
    Random(seed); fs.list is ordinal with "/" separators on every OS; fixture.copy from "corpus:" reads the corpus
    embedded in OpaNet.Acceptance, never the checkout.
    Gate provisioning: no docker and no service. The built OpaNet.Acceptance binding, its Smartpcr.BddSuite runtime and the
    OpaNet.Acceptance.UnitTest helpers (FakeActionRequest, CatalogShape) are loaded from OpaNet.Acceptance.UnitTest's
    output folder in a separate AssemblyLoadContext and the real OpaNetActions handlers run in-process; every capture is
    checked against the embedded catalog copy. Each run takes OPANET_E2E_FS_ROOT from the process environment (unset on
    the Forge gate, so workspaces are under the OS temp directory's "opanet-tests"; /fsroot in the compose stack) and
    never OPANET_ACCEPTANCE_JOURNAL, so fake cases never reach the acceptance journal.
    The fs.list tree follows ES-2.10 (docs/stories/harness-IMPLEMENT-E2E-USING/e2e-scenarios.md): the plan's "b/x.rego",
    "a/y.rego", "A/z.rego" would put "a/" and "A/" in one folder on case-insensitive NTFS, so the folders are "beta",
    "alpha" and "Zeta", which keep the same ordinal question (upper-case "Z" 0x5A before lower-case "a" 0x61) and are one
    tree on both OS legs.

    @service:local-fs @gate @ES-2.09
    Scenario: Workspace is removed by case.end
        Given an AcceptanceRun started with OPANET_E2E_FS_ROOT from the process environment and no journal
        And case "pol-008" begun through "case.begin" with a "fixture.workspace"
        When "fixture.writeFiles" writes these files into the workspace
            | path          | content                      |
            | policy/a.rego | package a\r\nallow := true\n |
            | data/b.json   | {"k": [1, 2], "s": "é"}\n    |
        Then the workspace is under the run's workspace root
        And the "fixture.writeFiles" paths are those files under the workspace, in order
        And "fs.read" of each file returns its content byte for byte, UTF-8 without a BOM
        When "case.end" runs for case "pol-008"
        Then the "case.end" capture reports disposed 1 and leaks "[]"
        And every workspace of the case no longer exists
        And the run holds no live case

    @service:local-fs @gate @ES-2.10
    Scenario: Seeded generation is deterministic
        Given an AcceptanceRun started with OPANET_E2E_FS_ROOT from the process environment and no journal
        And case "generate" begun through "case.begin"
        And these "fixture.generate" steps
            | kind   | seed | count | path            |
            | json   | 42   | 50    | data.json       |
            | module | 42   | 20    | policy/gen.rego |
        When a fresh "fixture.workspace" is created and the steps run into it, twice
        And both generated trees are hashed with SHA-256
        Then the two workspaces are different directories under the run's workspace root
        And each "fixture.generate" capture's bytes equals the size of the file it wrote
        And each file's SHA-256 is equal in both workspaces and equals its "fs.read" sha256 capture
        And the two tree SHA-256 values are equal
        And the tree SHA-256 is the committed golden "67db30eaa5cb852a59cf9e05192593474b1f257794cbf406d074aca797dc2844"
        And the same steps with seed 7 in a third workspace produce a different tree SHA-256
        When "case.end" runs for case "generate"
        Then the "case.end" capture reports disposed 3 and leaks "[]"
        And every workspace of the case no longer exists

    @service:local-fs @gate @ES-2.10
    Scenario: fs.list is ordinal and separator-stable
        Given an AcceptanceRun started with OPANET_E2E_FS_ROOT from the process environment and no journal
        And case "list" begun through "case.begin" with a "fixture.workspace"
        When "fixture.writeFiles" writes these files into the workspace
            | path         | content   |
            | beta/x.rego  | package x |
            | alpha/y.rego | package y |
            | Zeta/z.rego  | package z |
        And "fs.list" runs with "path: ."
        Then no two sibling folders of those files differ only by case
        And the "fs.list" entries are exactly "Zeta/z.rego, alpha/y.rego, beta/x.rego" with count 3
        And every "fs.list" entry separates folders with "/" and holds no backslash
        And the entries are in ordinal order, while a case-insensitive sort of them puts "Zeta/z.rego" last
        And "fs.list" with "path: .\nrecursive: false" returns exactly "Zeta, alpha, beta"
        And "fs.list" with "path: beta" returns exactly "x.rego"
        When "case.end" runs for case "list"
        Then the "case.end" capture reports disposed 1 and leaks "[]"
        And every workspace of the case no longer exists

    @in-process @gate
    Scenario: Corpus copy reads the embedded corpus
        Given an AcceptanceRun whose repository root is a decoy folder holding "jwtdecodeverify" and "testdata/opa-1.23.0/cases.tar.gz" with other bytes, each file held open with FileShare.None
        And case "corpus" begun through "case.begin" with a "fixture.workspace"
        When "fixture.copy" runs with "from: 'corpus:jwtdecodeverify'\nto: cases"
        Then the "fixture.copy" path is "cases" under the workspace
        And the "fixture.copy" files are exactly the "jwtdecodeverify/" entries of EmbeddedCorpus.ReadArchive over the OpaNet.Acceptance assembly, relative and in ordinal order
        And each copied file's bytes equal its EmbeddedCorpus.ReadArchive entry
        And those entries equal the "testdata/opa-1.23.0/cases.tar.gz" corpus this test assembly embeds
        And "fixture.copy" of the single entry "corpus:jwtdecodeverify/<first file>" copies exactly that entry's bytes
        And no repository file was opened: every decoy file is unchanged and none of its bytes reached the workspace
        When "case.end" runs for case "corpus"
        Then the "case.end" capture reports disposed 1 and leaks "[]"
        And every workspace of the case no longer exists
