@opanet @ts_25 @nonfunctional @compatibility
Feature: Compatibility
  OpaNet acceptance scenarios for catalog TS-25. Coverage map: docs/test-scenarios/coverage-map.md
  OpaNet pins upstream OPA v1.23.0 (C-1, PD-1): corpus, capabilities and goldens come from that tag, and a re-sync is one
  reviewed change. OpaNet defaults to Rego v2 (D1) where upstream defaults to v1; v0 is rejected (C-2).

  @CPT-001 @p0 @E2E-P9-01 @E2E-P4-16 @E2E-P9-10 @PAR-CLI-17 @in-process @ci-only @existing
  Scenario: CPT-001 - Linux AMD64
    Given the build.yml leg on ubuntu-latest (x64), Debug and Release, with no docker, no opa on PATH and no network after restore
    When dotnet test OpaNet.sln -c Release runs
    Then it exits 0 and no test is skipped for a missing dependency
    And the log contains the final conformance.pass_count, excluded_count and unsupported_count with zero failures (E2E-P4-16)
    And on the Release leg the opanet tool installs offline and "opanet eval \"1 + 1\" --format json" returns 2 (E2E-P9-10, ci-only)

  @CPT-002 @p0 @PAR-COMPAT-01 @in-process @ci-only @new
  Scenario Outline: CPT-002 - Linux ARM64
    Given the CI-only job platform-matrix leg <leg> using the SDK pinned by global.json
    When dotnet test OpaNet.sln -c Release runs and the packed opanet tool is installed offline
    Then the leg exits 0 and logs OSArchitecture <arch>
    And its conformance pass, excluded and unsupported counts equal those of the ubuntu-latest x64 leg for the same commit
    And opanet eval "1 + 1" --format json returns 2

    Examples:
      | leg                 | arch  |
      | ubuntu-24.04-arm    | Arm64 |

  @CPT-003 @p0 @E2E-P9-01 @E2E-P1-01 @E2E-P4-16 @in-process @gate @existing
  Scenario: CPT-003 - Windows AMD64
    Given the build.yml leg on windows-latest (x64), Debug and Release
    When dotnet test OpaNet.sln runs
    Then it exits 0 with zero conformance failures
    And every OpaNet engine assembly reports TargetFrameworkAttribute .NETCoreApp,Version=v10.0 and no net462 output folder exists (E2E-P1-01)

  @CPT-004 @p1 @PAR-COMPAT-01 @in-process @ci-only @new
  Scenario Outline: CPT-004 - macOS AMD64
    Given the CI-only job platform-matrix leg <leg> using the SDK pinned by global.json
    When dotnet test OpaNet.sln -c Release runs and the packed opanet tool is installed offline
    Then the leg exits 0 and logs OSArchitecture <arch>
    And its conformance pass, excluded and unsupported counts equal those of the ubuntu-latest x64 leg for the same commit

    Examples:
      | leg                  | arch |
      | Intel macOS image    | X64  |

  @CPT-005 @p1 @PAR-COMPAT-01 @in-process @ci-only @new
  Scenario Outline: CPT-005 - macOS ARM64
    Given the CI-only job platform-matrix leg <leg> using the SDK pinned by global.json
    When dotnet test OpaNet.sln -c Release runs and the packed opanet tool is installed offline
    Then the leg exits 0 and logs OSArchitecture <arch>
    And its conformance pass, excluded and unsupported counts equal those of the ubuntu-latest x64 leg for the same commit

    Examples:
      | leg           | arch  |
      | macos-latest  | Arm64 |

  @CPT-006 @p0 @na
  Scenario: CPT-006 - Supported Go compiler versions
    Given the behavior is not applicable to OpaNet: it is not built with Go; the .NET SDK is pinned by global.json (C-21) and every assembly targets net10.0 only (E2E-P1-01)

  @CPT-007 @p1 @na
  Scenario: CPT-007 - Rego v0 compatibility mode
    Given the behavior is not applicable to OpaNet: Rego v0 and the v0/v1 compatibility mode are excluded (C-2, D6); a v0 request fails with opanet_invalid_rego_version (E2E-P4-04, E2E-P5-07, PAR-CLI-21)

  @CPT-008 @p0 @E2E-P4-06 @E2E-P5-08 @E2E-P5-01 @E2E-P4-16 @PAR-CLI-21 @PAR-ENG-01 @in-process @gate @existing
  Scenario Outline: CPT-008 - Rego v1 policies
    Given negation.rego and input <input>
    When data.neg.deny is evaluated through RegoEngineBuilder.WithRegoVersion(<baseline>)
    Then the result is <result>
    And opanet eval -d policy/ -i input.json data.neg.deny with --rego-version 1 gives an undefined result for {"user":{}} (E2E-P5-08)

    Examples:
      | baseline | input                      | result    |
      | V1       | {"user":{}}                | undefined |
      | V2       | {"user":{}}                | true      |
      | V1       | {"user":{"roles":[]}}      | true      |

  @CPT-009 @p1 @E2E-P3-07 @E2E-P5-01 @PAR-CLI-21 @in-process @gate @existing
  Scenario Outline: CPT-009 - Mixed-version policy modules
    Given an in-memory bundle with manifest <manifest> and module <path> whose text <import>
    When the bundle is read
    Then the module's EffectiveVersion is <version>

    Examples:
      | manifest                                                 | path      | import                    | version                       |
      | {"rego_version":1,"file_rego_versions":{"v2/*.rego":2}}  | v2/a.rego | has none                  | V2 (file glob wins)           |
      | {"rego_version":1,"file_rego_versions":{"v2/*.rego":2}}  | b.rego    | has none                  | V1 (manifest)                 |
      | {"rego_version":1}                                       | e.rego    | contains import rego.v2   | V2 (in-module import upgrades) |
      | {}                                                       | d.rego    | has none                  | V2 (engine default, D1)       |

  @CPT-010 @p0 @PAR-COMPAT-02 @E2E-P5-01 @E2E-P5-02 @PAR-BND-05 @local-fs @golden @gate @new
  Scenario Outline: CPT-010 - Previous-version policy bundles
    Given the bundle <bundle> copied into a TempDirFixture
    When opanet eval -b <bundle> -i input.json data.x.allow --format json <flags> runs
    Then <outcome>

    Examples:
      | bundle                                   | flags              | outcome                                                                  |
      | opa-built-same.tar.gz (opa build 1.23.0) |                    | stdout equals the opa eval -b golden byte for byte, exit 0               |
      | opa-built-same.tar.gz (opa build 1.23.0) | --rego-version 1   | stdout equals the opa eval -b golden byte for byte, exit 0               |
      | opa-built-not.tar.gz (opa build 1.23.0)  | --rego-version 1   | stdout equals the opa eval -b golden byte for byte, exit 0               |
      | manifest rego_version 0                  |                    | exit 2, stderr names opanet_invalid_rego_version and the manifest, stdout empty |
      | file_rego_versions old/*.rego: 0         |                    | exit 2, stderr names opanet_invalid_rego_version and old/a.rego, stdout empty   |

  @CPT-011 @p0 @PAR-SRV-01 @PAR-SRV-03 @process @ci-only @planned @scope-gated
  Scenario: CPT-011 - REST API backward compatibility
    Given opanet run --server on 127.0.0.1:0 with a policy and data (only after PD-3 lifts the server)
    When GET and POST /v1/data, POST /v0/data and POST / are sent
    Then each response status and body equals upstream's for the same request, including the legacy v0 data API and the default decision

  @CPT-012 @p0 @PAR-EMB-13 @PAR-EMB-01 @in-process @gate @new
  Scenario: CPT-012 - Go SDK backward compatibility
    Given committed public-API snapshots api/<AssemblyName>.txt for every packable OpaNet library, each recording the version.json major it was taken at
    When PublicApiTests renders the public and protected surface of each built assembly
    Then an unchanged surface equals its snapshot
    And a removed or changed member fails the test with its full signature unless the major version was raised
    And an added member fails until the snapshot is updated in the same change
    And the E2E-P4-01 embedding sample compiles against the snapshot's members only

  @CPT-013 @p0 @PAR-CMP-12 @PAR-CMP-05 @process @ci-only @scope-gated
  Scenario: CPT-013 - Wasm ABI compatibility
    Given PD-3 has lifted Wasm and opanet build -t wasm -e x/allow has built the authz fixture
    When a pinned upstream OPA Wasm SDK host loads policy.wasm and reads opa_wasm_abi_version and opa_wasm_abi_minor_version
    Then the pair equals an entry of wasm_abi_versions in the vendored 1.23.0 capabilities.json
    And the host's decisions for the three fixture inputs equal opanet eval's

  @CPT-014 @p1 @PAR-COMPAT-03 @E2E-P1-05 @E2E-P3-02 @E2E-P4-03 @E2E-P5-07 @PAR-BI-01 @PAR-BND-07 @PAR-CLI-13 @golden @gate @new
  Scenario Outline: CPT-014 - Built-in capability compatibility
    Given the vendored upstream capabilities/v1.0.0.json and the module <module>
    When opanet check --capabilities <caps> --format json runs and the module is compiled with WithCapabilities(Capabilities.Load(v1.0.0.json))
    Then <outcome>

    Examples:
      | module                         | caps              | outcome                                                               |
      | p := $"hi {input.name}"        | caps/v1.0.0.json  | exit 1; errors equal the opa check --capabilities v1.0.0 golden       |
      | p := $"hi {input.name}"        | v1.0.0            | exit 1; errors equal the same golden                                  |
      | import rego.v2 with p if true  | v1.0.0            | exit 1; errors equal the golden; the builder throws the same codes    |
      | p := count([1])                | v1.0.0            | exit 0                                                                |
      | p := count([1])                | v9.9.9            | exit 2 with the golden's usage error                                  |

  @CPT-015 @p0 @PAR-CP-24 @PAR-CP-09 @process @ci-only @scope-gated
  Scenario Outline: CPT-015 - Configuration compatibility across upgrades
    Given PD-3 has lifted the server and control plane, and the config file <config>
    When opanet run --server --addr 127.0.0.1:0 -c <config> starts and /v1/config is read
    Then the server starts and the redacted /v1/config body equals the normalised opa run golden
    And <log>

    Examples:
      | config                          | log                                                     |
      | legacy singular bundle: section | the log contains upstream's deprecation warning for bundle |
      | services written as a list      | no warning is logged                                    |
      | services written as a map       | no warning is logged                                    |

  @CPT-016 @p0 @PAR-CLI-27 @E2E-P5-04 @E2E-P1-13 @PAR-BI-02 @PAR-CLI-11 @local-fs @golden @gate @new
  Scenario: CPT-016 - JSON and YAML interoperability
    Given a TempDirFixture with json/users/data.json and yaml/users/data.yaml holding the same document, including the key on: yes and the integer 12345678901234567890, and input.json and input.yaml holding the same object
    When opanet eval -d policy/ -d json/ -i input.json data.x --format json runs, then the same command with -d yaml/ -i input.yaml
    Then both outputs are byte-identical and equal the opa eval golden, with "on" a key, "yes" a string and the integer exact
    And opanet eval -d bad.yaml exits 1 with the golden's error text and empty stdout
    And yaml.unmarshal("on: yes") returns {"on": "yes"} once PG-04 lands (PAR-BI-02)

  @CPT-017 @p1 @PAR-COMPAT-04 @E2E-P5-05 @E2E-P7-12 @PAR-CLI-17 @PAR-CLI-16 @local-fs @gate @new
  Scenario: CPT-017 - Cross-platform path handling
    Given on both gate legs (ubuntu-latest, windows-latest) a TempDirFixture with policy/sub/a.rego, data/x/data.json and a manifest with file_rego_versions {"sub/*.rego": 1}
    When opanet build -b policy -o b.tar.gz runs (on Windows also with the argument policy\) and opanet eval -b b.tar.gz -d data data.x runs
    Then the archive entries are /.manifest, /sub/a.rego and /data.json with forward slashes and the archive SHA-256 equals the committed value on both legs
    And data/x/data.json mounts at data.x and sub/a.rego has EffectiveVersion V1 on both legs
    And opanet check error locations use the separator opa uses on that OS (per-OS golden variants)

  @CPT-018 @p1 @E2E-P1-13 @E2E-P2-09 @E2E-P4-14 @E2E-P4-18 @E2E-P2-10 @in-process @gate @existing
  Scenario: CPT-018 - UTF-8 and Unicode interoperability
    Given the JSON string "😀a" and the differential policy strings.rego
    When CodePointLength and Substring(1,1) are applied, and strings.rego is evaluated and serialised
    Then the length is 2 and the substring is "a" (E2E-P1-13)
    And substring("😀abc", 1, 2) is "ab" and count("😀a") is 2 (E2E-P4-14)
    And the strings.rego output equals the opa eval golden byte for byte, and the LSP position after "é" maps to code-point column 12 (E2E-P2-09)
