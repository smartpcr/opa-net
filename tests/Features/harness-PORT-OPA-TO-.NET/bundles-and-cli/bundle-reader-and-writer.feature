@story-harness:PORT-OPA-TO-.NET @phase-bundles-and-cli @stage-bundle-reader-and-writer @setup-compose @e2e
Feature: Bundle Reader and Writer
    Stage 5.1 of Phase "Bundles and CLI": BundleReader reads an OPA bundle from any IBundleSource
    (InMemoryBundleSource, TarGzBundleSource, DirectoryBundleSource), resolving every module's effective Rego
    version (file_rego_versions glob > manifest rego_version > engine default), and BundleWriter writes it back as a
    deterministic .tar.gz or a directory. The A11b scenario touches the real disk through TempDirFixture: on the gate
    (OPANET_E2E_FS_ROOT unset) it lives under the OS temp dir; on the compose path TMPDIR=OPANET_E2E_FS_ROOT=/e2e-fs.
    Table cells use a literal \n for a line break.

    @version-precedence @in-process @gate
    Scenario: version precedence
        Given an in-memory bundle with these files:
            | path          | content                                                 |
            | .manifest     | {"rego_version":1,"file_rego_versions":{"v2/*.rego":2}} |
            | v2/a.rego     | package v2a\nx := 1\n                                   |
            | v2/sub/c.rego | package v2c\nz := 1\n                                   |
            | b.rego        | package b\ny := 1\n                                     |
        When the in-memory bundle is read with BundleReader
        Then the bundle has exactly 3 modules
        And the bundle module "v2/a.rego" has effective Rego version V2
        And the bundle module "v2/sub/c.rego" has effective Rego version V1
        And the bundle module "b.rego" has effective Rego version V1

    @version-precedence @engine-default @in-process @gate
    Scenario: engine default fallback
        Given an in-memory bundle with these files:
            | path          | content                                |
            | .manifest     | {"file_rego_versions":{"v1/*.rego":1}} |
            | v1/a.rego     | package v1a\nx := 1\n                  |
            | v1/sub/c.rego | package v1c\nz := 1\n                  |
            | b.rego        | package b\ny := 1\n                    |
        When the in-memory bundle is read with BundleReader
        Then the bundle has exactly 3 modules
        And the bundle module "v1/a.rego" has effective Rego version V1
        And the bundle module "v1/sub/c.rego" has effective Rego version V2
        And the bundle module "b.rego" has effective Rego version V2

    @tar-gz-round-trip @in-process @gate
    Scenario: tar.gz round trip in memory
        Given an in-memory bundle with these files:
            | path             | content                                              |
            | .manifest        | {"revision":"r1","roots":["authz"],"rego_version":2} |
            | authz/authz.rego | package authz\n\nallow if input.user.admin\n         |
            | authz/h/h.rego   | package authz.h\n\nyes := true\n                     |
            | authz/data.json  | {"admins":["alice"]}                                 |
        And the in-memory bundle is read with BundleReader
        When the bundle is written with BundleWriter to a MemoryStream
        And the MemoryStream is read back via TarGzBundleSource
        Then the archive starts with the gzip magic bytes
        And the round-tripped bundle has exactly 2 modules
        And the round-tripped manifest equals the original manifest
        And the round-tripped data equals the original data
        And the round-tripped data is '{"authz":{"admins":["alice"]}}'
        And the round-tripped modules equal the original modules by path, version and text
        And writing the same bundle twice produces byte-identical archives

    @a11b @local-fs @gate
    Scenario Outline: A11b real directory and archive
        Given a TempDirFixture directory
        And the bundle directory "policy" in it holds these files:
            | path             | content                                                                                     |
            | .manifest        | {"revision":"r1","roots":["authz"],"rego_version":2}                                        |
            | authz/authz.rego | package authz\n\nallow if input.user.admin\nallow if input.user.name in data.authz.admins\n |
            | authz/data.json  | {"admins":["alice"]}                                                                        |
        And the "policy" directory is written by BundleWriter to "bundle.tar.gz" in the TempDirFixture directory
        When the "policy" directory is loaded with DirectoryBundleSource
        And "bundle.tar.gz" is loaded with TarGzBundleSource over File.OpenRead
        And "data.authz.allow" is evaluated against each loaded bundle with input '<input>'
        Then both loaded bundles yield allowed = <allowed>
        And both loaded bundles yield the same result set
        And disposing the TempDirFixture deletes its directory

        Examples:
            | input                     | allowed |
            | {"user":{"admin":true}}   | true    |
            | {"user":{"name":"alice"}} | true    |
            | {"user":{"name":"bob"}}   | false   |
