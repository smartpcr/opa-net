# Fuzz seeds and regressions

Inputs for the fuzz targets in `tests/OpaNet.Fuzz`. The acceptance harness runs them with the `fuzz.run`
action (`tests/bdd/suites/30-fuzz-and-regression-testing.yml`, FUZ-001..FUZ-006). Stage 6.3 of the harness
implementation plan added this layout, for the PG-35 part that the harness cases name.

## Layout

```
testdata/fuzz/
  <target>/seeds.txt                  seed corpus of one target
  <target>/regressions/<input>        an input that once crashed or hung (Stage 6.4)
  <target>/regressions/<input>.meta.json
```

`<target>` is a registered `IFuzzTarget` name (`OpaNet.Fuzz.FuzzTargets.Names`). Each target is listed below with
the case that runs it and what it does with each seed.

| Target | Case | What each seed is |
|---|---|---|
| `parser` | FUZ-001 | A Rego module that is lexed, parsed, printed back and lowered at V1 and at V2. FUZ-001 copies `parser/seeds.txt` with `fixture.copy`, so keep the path. |
| `compiler` | FUZ-002 | A module compiled with `CompilerPipeline.StopAfter("CheckTypes")` and with `RegoEngineBuilder.Build()`. |
| `evaluator` | FUZ-003 | A module in package `fuzz`. Its last `# input: <json>` comment line is the input document. |
| `json` | FUZ-004 | A JSON document read through `RegoJson`. |
| `yaml` | FUZ-017 | A bundle `data.yaml` text read through `BundleReader`'s YAML data path. |
| `bundle` | FUZ-017 | `{"files": {"<path>": "<text>"}}` written as a deterministic `.tar.gz`, `{"tarGzBase64": "..."}` (a mutated archive), or any other text read as the archive bytes; read through `BundleReader`. |
| `regex`, `jsonPatch`, `jwt`, `crypto`, `schema` | FUZ-017 | A builtin call `{"builtin": "<name>", "args": [...]}` evaluated as `result := <name>(input.args[0], ...)` through the public engine's default registry, which already carries `OpaNet.Builtins.Crypto` (`jwt`, `crypto`) and `OpaNet.Builtins.JsonSchema` (`schema`). |
| `dataPath` | FUZ-017 | `{"data": {...}, "ops": [{"op": "read" \| "write", "path", "value"}]}` run against `InMemoryStore`. |
| `capabilities` | FUZ-017 | A `capabilities.json` text loaded with `Capabilities.Load`, then used to build an engine over a fixed module. |
| `designerOptions` | FUZ-017 | An `appsettings.json` text bound to `DesignerOptions` the way the designer host binds its `Designer` section. |
| `hostApi` | FUZ-006 | A request spec `{"method", "path", "body" \| "bodyBase64", "contentType", "repeat"}` sent to the designer host. Text that is not a spec is posted to `/api/v1/eval` as the body. |

### `seeds.txt`

- Each line holds one JSON string literal, and the decoded string is one seed. Blank lines are skipped.
- The file is ASCII only. Every U+FEFF, U+0000, lone surrogate (`\ud800`) and non-ASCII character is written as a
  `\uXXXX` escape, so the file stays text and is never re-encoded (`testdata/** -text`, HC-13).
- `OpaNet.Fuzz.FuzzSeeds` reads the file. `System.Text.Json` rejects lone-surrogate escapes, so do not use it for this.
- The runner executes every seed once, in file order. After that, it fills the rest of the budget with seeded
  mutations of the seeds and fresh outputs from the target's generator.
- When a target has no `seeds.txt`, the runner uses the generator alone.

### `regressions/`

- Each regression file holds the raw bytes of one input that crashed or timed out.
- `fuzz.run replay: true` runs each file once, in name order. A file ending in `.meta.json` is not an input.
- Each input has a `<input>.meta.json` next to it, holding:
  - `fixedIn`: the PR or commit that fixed it (`#<pr>`, `<sha>` or `#<pr> (<sha>)`). For an input taken from a
    seeded run that never failed, it is the PR that added it. `main` is squash-merged, so record the PR (and, once
    merged, its squash commit on `main`), never a commit on the PR branch.
  - `expectedOutcome`: either `ok` or `error:<code>`.
  - `source` (optional): where the input came from: the defect unit test that covers the fix, or the
    `fuzz.run` seed and iteration that produced it.
- `FuzzRegressionTests` (`OpaNet.Acceptance.UnitTest`, gate) replays every input through its target. The test fails,
  naming the file, when the meta is missing or malformed, or when the outcome is different.
- The `regex`, `jsonPatch`, `crypto` and `schema` inputs and the `jwt` input `seed42-iter19.input` record
  `error:rego_type_error`, because those builtins are not registered yet (`OpaNet.Builtins.Crypto` and
  `OpaNet.Builtins.JsonSchema` are wired into the default registry but add none). `ReplayTargetTests` asserts the same
  outcome for one builtin of each family. The stage that registers a family updates the meta and that test row in the
  same change. The `jwt` input `seed42-iter6.input` is a mutated spec that is not JSON; it covers the spec rejection
  path, not the builtin.
- Add regression inputs in changes of at most 10 input/meta pairs.

## Provenance

The seeds were written by hand for this repository. They were not copied from OPA or any other corpus. They cover:

- the shapes the generator in `OpaNet.Fuzz.RegoProgramGenerator` emits
- the edge cases the cases name: U+FEFF, U+0000, lone surrogates, CRLF, `1e400`, deep nesting, unsafe variables,
  recursion, invalid UTF-8 request bodies, 2 MiB bodies and workspace path traversal

To add a seed, append a line. When the seed contains a non-ASCII character, write the line with an ASCII-only JSON
encoder, such as Python's `json.dumps(s, ensure_ascii=True)`.

A crash found by a run is promoted into `<target>/regressions/` with its `.meta.json`. The runner never writes into
`testdata/`. It saves a found input under the case's `TestResults/fuzz/<target>/`.
