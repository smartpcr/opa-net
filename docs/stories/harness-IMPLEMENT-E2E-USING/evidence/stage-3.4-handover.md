# Stage 3.4 handover and golden regeneration log

Stage 3.4 (Missing Goldens and Vendored Testdata) merged as #161 (`9220ba1`, head `0b92a11`). Its PR body is Forge's
generated summary. The implementer's untracked `.forge/pr-description.md`, which held the handover, never reached it.
This file is a **post-merge reproduction** of that handover and of the regeneration log, written by the Stage 3.4
qa-e2e workstream (D-32 (e)). Stage 3.5 copies the log block verbatim into the H2 evidence record's `goldenRegenLog`
(D-32 (c)). Stage 3.4 is not a closing candidate, so it has no gate evidence and no switch-on checklist.

## Handed on

- **Stage 4.4** settles the 24 `stage-h3` rows of `tests/OpaNet.Cli.Tests/cli-golden-pending.json` (D-31 (c)).
- **The PG-20 closing PR** settles the 7 `stage-pg-20` rows of `tests/OpaNet.Cli.Tests/cli-golden-pending.json` (D-31 (c)).
- **CMP-020**: **Stage 3.5** moves the case to `stage-pg-21` with its oracle comparison unchanged, and the **PG-21**
  closing PR makes the product report opa's parse-time template-string error (D-29 (c)).

## Golden regeneration log

<!-- golden-regen-log:begin -->
opa 1.23.0, as published (build commit 7c0ba9de299900febb624e46c8255fdf97847b12), one binary per platform:

```text
$ opa version            (windows/amd64 binary)
Version: 1.23.0
Build Commit: 7c0ba9de299900febb624e46c8255fdf97847b12
Build Timestamp: 2026-11-26T17:33:33Z
Build Hostname:
Go Version: go1.27.4
Platform: windows/amd64
Rego Version: v1
WebAssembly: available
sha256 ceac79fc9f9ee73a27429e8f291f8841d6638768db2e93be2bab277f5fdfaf1c  opa_windows_amd64.exe

$ opa version            (linux/amd64 static binary opa_linux_amd64_static, WSL Ubuntu 24.04)
Version: 1.23.0
Build Commit: 7c0ba9de299900febb624e46c8255fdf97847b12
Build Timestamp: 2026-11-26T17:33:33Z
Build Hostname:
Go Version: go1.27.4
Platform: linux/amd64
Rego Version: v1
WebAssembly: available
sha256 5a3fe2aee94c370a5cdf59acca2101e2a48ae17d2cf911d45f0af6cdd3fe4e6a  opa_linux_amd64_static
```

Stage 3.4 regenerated the `eval`, `cli`, `capabilities` and `check` kinds; `parse` and `fmt` did not change. Each run
below wrote into a scratch copy of `testdata/opa-1.23.0` (`-TestData <scratch>`), and its output was compared byte for
byte with the goldens committed by #161:

```text
windows/amd64, PowerShell 7.6:
pwsh scripts/regen-goldens.ps1 -Opa opa.exe -TestData <scratch> -Kind eval          exit 0  eval: 6 goldens from 8 inputs           byte-identical
pwsh scripts/regen-goldens.ps1 -Opa opa.exe -TestData <scratch> -Kind cli           exit 0  cli: 41 commands from 25 inputs         byte-identical
pwsh scripts/regen-goldens.ps1 -Opa opa.exe -TestData <scratch> -Kind capabilities  exit 0  capabilities: 1 commands from 3 inputs  byte-identical
pwsh scripts/regen-goldens.ps1 -Opa opa.exe -TestData <scratch> -Kind check         exit 0  check: 12 commands from 16 inputs       10 reports differ only in path separators (set\a.rego for set/a.rego)
linux/amd64, PowerShell 7.7:
pwsh scripts/regen-goldens.ps1 -Opa opa -TestData <scratch> -Kind capabilities      exit 0  capabilities: 1 commands from 3 inputs  byte-identical
pwsh scripts/regen-goldens.ps1 -Opa opa -TestData <scratch> -Kind check             exit 0  check: 12 commands from 16 inputs       byte-identical
```

The `check` goldens are the Linux run (paths `set/x.rego`, D-29 (a) fact 2); the cases that compare them list
`normalize: [paths]`. No golden was edited by hand.

CMP-020 (D-29 (c)): `testdata/opa-1.23.0/capabilities/missing-template-strings-and-future-keywords/caps.json` and the
case's `caps.json` setup in `tests/bdd/suites/03-compiler.yml` gained `features: [rego_v1]`, and the `capabilities` run
above regenerated `capabilities/missing-template-strings-and-future-keywords.json`, opa's report of one
`rego_parse_error` at `templates.rego` 5:8:

```json
{
  "errors": [
    {
      "message": "template strings are not supported by current capabilities",
      "code": "rego_parse_error",
      "location": {
        "file": "templates.rego",
        "row": 5,
        "col": 8
      },
      "details": {
        "line": "msg := $\"x\"",
        "idx": 7
      }
    }
  ]
}
```

HC-18 authoring correction: CMP-020's step text "PAR-BND-07 later rejects template strings and future keywords missing
from a capabilities file" became "PAR-BND-07 later rejects template strings missing from a capabilities file", because
opa 1.23.0 does not report the `future.keywords.in` import; no assertion was loosened.
<!-- golden-regen-log:end -->
