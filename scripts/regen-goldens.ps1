# -----------------------------------------------------------------------
# <copyright file="regen-goldens.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

<#
.SYNOPSIS
Regenerates the OPA golden files under testdata/opa-1.23.0/goldens/ (architecture.md 9.3).

.DESCRIPTION
Off-gate developer procedure (cross-platform PowerShell 7.4+). The gate never runs it; it only
compares against the committed output, and StaleGoldenTests fails when an input no longer matches
the SHA-256 recorded in a sidecar (R-16). Review the resulting diff like code.

Refuses to run (exit 1, nothing modified) unless `opa version` reports exactly -RequiredVersion.

Writes, under <TestData>/goldens/:
  parse.tar.gz + parse.meta.json  `opa parse --format json` for every module of every corpus case
  fmt.tar.gz   + fmt.meta.json    `opa fmt` for every module of every corpus case
  eval.tar.gz  + eval.meta.json   `opa eval --format json` for every case in differential/manifest.json
  cli/**       + cli.meta.json    stdout of every command in cli/commands.json (cli/parse-errors/ included)
  capabilities/** + capabilities.meta.json
                                  every command in capabilities/commands.json, e.g. `opa check --capabilities`
  check/**     + check.meta.json  every command in cli/compile-errors/commands.json (`opa check --format json`)

Command goldens (cli, capabilities, check) hold stdout, plus `<name>.stderr` when opa wrote any; a command with
`"stream": "stderr"` keeps the stderr report itself as its golden, and `"stream": "all"` keeps the exit code,
stdout and stderr in the `.error.txt` layout below. `cwd` runs it in a subdirectory of the kind's input directory;
`"stage": { "from": "<dir>", "to": "<name>" }` copies that subdirectory to <name> in an empty temporary directory
and runs there, so opa reports the same paths as a case that copies the set under that name. The sidecar entry records
the command's `cwd` and `stage`, so a replay (CliGoldenTests) runs it in the same directory layout.
A subdirectory holding its own commands.json is another kind's input directory and is not hashed as an input of the
enclosing kind (cli does not record cli/compile-errors/**), so each kind regenerates on its own.

Corpus goldens are named <corpus file without .yaml>/<case index>/<module index>.<ext>, where <ext> is
`json` (parse) or `rego` (fmt) on success and `error.txt` (exit code, stdout, stderr) when opa fails.
Every sidecar records the opa version and the SHA-256 of each input it was generated from. Corpus
sidecars (parse, fmt) also record `modules`: per corpus file, the module count of each case, so the
gate can tell when a module's golden is missing (exactly one golden per module is expected).

Everything is generated in a temporary directory first; goldens/ is only written once all of it succeeded.

.EXAMPLE
pwsh scripts/regen-goldens.ps1
pwsh scripts/regen-goldens.ps1 -Opa ~/bin/opa-1.23.0 -Kind eval,cli
#>
[CmdletBinding()]
param(
    [string] $Opa = 'opa',
    [string] $TestData = (Join-Path $PSScriptRoot '..' 'testdata' 'opa-1.23.0'),
    [string] $RequiredVersion = '1.23.0',
    [ValidateSet('parse', 'fmt', 'eval', 'cli', 'capabilities', 'check')]
    [string[]] $Kind = @('parse', 'fmt', 'eval', 'cli', 'capabilities', 'check'),
    [ValidateRange(1, 256)]
    [int] $ThrottleLimit = [Math]::Max(1, [Environment]::ProcessorCount)
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'lib' 'DeterministicArchive.ps1')

function Invoke-OpaCapture {
    param([string] $Exe, [string[]] $Arguments, [string] $WorkingDirectory)

    if ($IsWindows -and [System.IO.Path]::GetExtension($Exe) -in @('.cmd', '.bat')) {
        # CreateProcess runs a batch file only through the command interpreter, so start it explicitly.
        $line = (@($Exe) + $Arguments | ForEach-Object {
                if ($_ -eq '' -or $_ -match '[\s"&|<>^%(),;=!]') { '"' + $_.Replace('"', '""') + '"' } else { $_ }
            }) -join ' '
        $psi = [System.Diagnostics.ProcessStartInfo]::new($env:ComSpec)
        $psi.Arguments = "/d /s /c `"$line`""
    }
    else {
        $psi = [System.Diagnostics.ProcessStartInfo]::new($Exe)
        foreach ($a in $Arguments) { $psi.ArgumentList.Add($a) }
    }

    $psi.WorkingDirectory = $WorkingDirectory
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.Environment['NO_COLOR'] = '1'
    $process = [System.Diagnostics.Process]::Start($psi)
    try {
        $out = [System.IO.MemoryStream]::new()
        $err = [System.IO.MemoryStream]::new()
        $outTask = $process.StandardOutput.BaseStream.CopyToAsync($out)
        $errTask = $process.StandardError.BaseStream.CopyToAsync($err)
        $process.WaitForExit()
        [System.Threading.Tasks.Task]::WaitAll(@($outTask, $errTask))
        return [pscustomobject]@{ ExitCode = $process.ExitCode; Stdout = $out.ToArray(); Stderr = $err.ToArray() }
    }
    finally {
        $process.Dispose()
    }
}

function Format-OpaFailure {
    param($Result)

    $utf8 = [System.Text.UTF8Encoding]::new($false)
    $text = "exit: $($Result.ExitCode)`n--- stdout`n$($utf8.GetString($Result.Stdout))`n--- stderr`n$($utf8.GetString($Result.Stderr))"
    return $utf8.GetBytes($text.Replace("`r`n", "`n"))
}

function New-Sidecar {
    param(
        [string] $SidecarKind,
        [string] $Command,
        [string] $Golden,
        [string] $InputRoot,
        [string] $Layout,
        [System.Collections.IDictionary] $InputHashes,
        [System.Collections.IDictionary] $Goldens,
        [System.Collections.IDictionary] $ModuleCounts)

    $inputs = [ordered]@{}
    foreach ($name in (Get-OrdinalSortedKeys $InputHashes)) {
        $inputs[$name] = $InputHashes[$name]
    }

    $modules = $null
    if ($null -ne $ModuleCounts) {
        $modules = [ordered]@{}
        foreach ($name in (Get-OrdinalSortedKeys $ModuleCounts)) {
            $modules[$name] = [int[]]@($ModuleCounts[$name])
        }
    }

    $sidecar = [ordered]@{
        schema    = 1
        kind      = $SidecarKind
        opa       = $RequiredVersion
        generator = 'scripts/regen-goldens.ps1'
        command   = $Command
        golden    = $Golden
        inputRoot = $InputRoot
        layout    = $Layout
        inputs    = $inputs
    }

    if ($null -ne $modules) {
        $sidecar['modules'] = $modules
    }

    if ($null -ne $Goldens) {
        $sidecar['goldens'] = $Goldens
    }

    # One line per module-count array keeps the inventory diff one line per corpus file.
    $json = [regex]::Replace(($sidecar | ConvertTo-Json -Depth 10), '\[(\s*\d+(?:,\s*\d+)*)?\s*\]', {
            param($m) '[' + (($m.Groups[1].Value -split ',' | ForEach-Object Trim | Where-Object { $_ }) -join ', ') + ']'
        })
    return $json + "`n"
}

function Get-OrdinalSortedKeys {
    param([System.Collections.IDictionary] $Map)

    $keys = [System.Collections.Generic.List[string]]::new()
    foreach ($k in $Map.Keys) { $keys.Add([string]$k) }
    $keys.Sort([StringComparer]::Ordinal)
    return , $keys
}

# Runs every command of <TestData>/<InputDir>/commands.json and adds <KindName>.meta.json to $outputs; returns the
# golden files keyed by name. A command runs in its `cwd` (relative to the input root, default the root), or with
# `stage` in a temporary directory holding a copy of one input subdirectory. Its golden is stdout, plus
# `<name>.stderr` when opa wrote any; with `"stream": "stderr"` the golden is the stderr report itself (opa check
# writes its JSON report there) and stdout must be empty; with `"stream": "all"` it is the exit code, stdout and stderr.
function Invoke-CommandKind {
    param([string] $KindName, [string] $InputDir = $KindName)

    $root = Join-Path $TestData $InputDir
    $commands = Get-Content -LiteralPath (Join-Path $root 'commands.json') -Raw | ConvertFrom-Json
    $files = [ordered]@{}
    $goldens = [ordered]@{}
    $hashes = [ordered]@{}
    # A subdirectory with its own commands.json is another kind's input root (cli/compile-errors is check's), so its
    # files are not inputs of this kind; GoldenSet.Load applies the same rule. Without it, editing a check fixture
    # would make every cli golden stale too.
    $nested = @(Get-ChildItem -LiteralPath $root -Recurse -File -Filter 'commands.json' |
        Where-Object { $_.DirectoryName -ne $root } |
        ForEach-Object { [System.IO.Path]::GetRelativePath($root, $_.DirectoryName).Replace('\', '/') + '/' })
    foreach ($file in Get-ChildItem -LiteralPath $root -Recurse -File) {
        $rel = [System.IO.Path]::GetRelativePath($root, $file.FullName).Replace('\', '/')
        if (@($nested | Where-Object { $rel.StartsWith($_, [StringComparison]::Ordinal) }).Count -gt 0) { continue }
        $hashes[$rel] = Get-Sha256Hex -Bytes ([System.IO.File]::ReadAllBytes($file.FullName))
    }

    foreach ($command in $commands.commands) {
        $inputs = @('commands.json')
        if ($command.PSObject.Properties['inputs']) { $inputs += @($command.inputs) }
        $cwd = if ($command.PSObject.Properties['cwd']) { Join-Path $root $command.cwd } else { $root }
        if ($command.PSObject.Properties['stage']) {
            $from = $command.stage.from.TrimEnd('/')
            $staged = @($hashes.Keys | Where-Object { $_.StartsWith("$from/", [StringComparison]::Ordinal) })
            if ($staged.Count -eq 0) { throw "$KindName command '$($command.name)' stages '$from', which has no files." }
            $inputs += $staged
            $cwd = Join-Path $work "stage-$([guid]::NewGuid().ToString('N'))"
            New-Item -ItemType Directory -Path $cwd -Force | Out-Null
            Copy-Item -LiteralPath (Join-Path $root $from) -Destination (Join-Path $cwd $command.stage.to) -Recurse
        }

        foreach ($i in $inputs) {
            if (-not $hashes.Contains($i)) { throw "$KindName command '$($command.name)' references missing file '$i'." }
        }

        if ($files.Contains($command.name)) { throw "$KindName command '$($command.name)' is listed twice." }
        $stream = if ($command.PSObject.Properties['stream']) { $command.stream } else { 'stdout' }
        $r = Invoke-OpaCapture -Exe $opaExe -Arguments ([string[]]$command.args) -WorkingDirectory $cwd
        $stderr = [System.Text.Encoding]::UTF8.GetBytes([System.Text.Encoding]::UTF8.GetString($r.Stderr).Replace("`r`n", "`n"))
        $golden = [ordered]@{ inputs = @($inputs | Sort-Object -Unique -CaseSensitive); exitCode = $r.ExitCode; args = @($command.args) }
        # The execution context, so a replay resolves the arguments' paths as opa did.
        if ($command.PSObject.Properties['cwd']) { $golden['cwd'] = [string]$command.cwd }
        if ($command.PSObject.Properties['stage']) { $golden['stage'] = [ordered]@{ from = $from; to = [string]$command.stage.to } }
        if ($stream -eq 'stderr') {
            if ($r.Stdout.Length -gt 0) { throw "$KindName command '$($command.name)' takes its golden from stderr but opa wrote stdout." }
            $files[$command.name] = $stderr
            $golden['stream'] = 'stderr'
        }
        elseif ($stream -eq 'all') {
            $files[$command.name] = Format-OpaFailure $r
            $golden['stream'] = 'all'
        }
        elseif ($stream -eq 'stdout') {
            $files[$command.name] = $r.Stdout
            if ($stderr.Length -gt 0) {
                $files["$($command.name).stderr"] = $stderr
                $golden['stderr'] = "$($command.name).stderr"
            }
        }
        else {
            throw "$KindName command '$($command.name)' has unknown stream '$stream' (stdout, stderr or all)."
        }

        $goldens[$command.name] = $golden
    }

    $outputs["$KindName.meta.json"] = New-Sidecar -SidecarKind $KindName -Command 'opa <args>' -Golden "$KindName/" -InputRoot $InputDir.Replace('\', '/') `
        -Layout 'explicit' -InputHashes $hashes -Goldens $goldens
    Write-Host "$KindName`: $($commands.commands.Count) commands from $($hashes.Count) inputs"
    return $files
}

# --- 1. Refuse to run against the wrong opa (E2E-P1-07). Nothing is written before this passes. ---
$opaCommand = Get-Command -Name $Opa -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if ($null -eq $opaCommand) {
    [Console]::Error.WriteLine("regen-goldens: '$Opa' was not found. OPA $RequiredVersion is required on PATH (or pass -Opa <path>).")
    exit 1
}

$opaExe = $opaCommand.Source
$versionText = (& $opaExe version 2>&1 | Out-String)
$versionMatch = [regex]::Match($versionText, '(?m)^Version:\s*(\S+)\s*$')
$foundVersion = if ($versionMatch.Success) { $versionMatch.Groups[1].Value } else { '<unknown>' }
if ($LASTEXITCODE -ne 0 -or $foundVersion -ne $RequiredVersion) {
    [Console]::Error.WriteLine("regen-goldens: requires opa $RequiredVersion, but '$opaExe' reports version $foundVersion. No goldens were modified.")
    exit 1
}

$TestData = (Resolve-Path -LiteralPath $TestData).Path
$goldensDir = Join-Path $TestData 'goldens'

# --- 2. The corpus archive must be the vendored one recorded in SOURCE.txt. ---
$casesBytes = [System.IO.File]::ReadAllBytes((Join-Path $TestData 'cases.tar.gz'))
$sourceText = [System.IO.File]::ReadAllText((Join-Path $TestData 'SOURCE.txt'))
$recorded = [regex]::Match($sourceText, '(?m)^archive_sha256:\s*([0-9a-f]{64})\s*$')
$actualCasesSha = Get-Sha256Hex -Bytes $casesBytes
if (-not $recorded.Success -or $recorded.Groups[1].Value -ne $actualCasesSha) {
    [Console]::Error.WriteLine("regen-goldens: cases.tar.gz SHA-256 $actualCasesSha does not match SOURCE.txt. Re-run scripts/vendor-opa.ps1 first.")
    exit 1
}

$work = Join-Path ([System.IO.Path]::GetTempPath()) "opanet-goldens-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $work -Force | Out-Null
$invokeDef = ${function:Invoke-OpaCapture}.ToString()
$failureDef = ${function:Format-OpaFailure}.ToString()
$outputs = [ordered]@{}

try {
    # --- 3. Corpus modules: YAML -> JSON via `opa eval -i` (no YAML package needed), then parse/fmt. ---
    if ($Kind -contains 'parse' -or $Kind -contains 'fmt') {
        $corpus = Read-TarGzEntries -Bytes $casesBytes
        $corpusHashes = [ordered]@{}
        $yamlDir = Join-Path $work 'yaml'
        $modDir = Join-Path $work 'modules'
        $yamlJobs = foreach ($name in $corpus.Keys) {
            $corpusHashes[$name] = Get-Sha256Hex -Bytes $corpus[$name]
            $path = Join-Path $yamlDir $name
            New-Item -ItemType Directory -Path (Split-Path -Parent $path) -Force | Out-Null
            [System.IO.File]::WriteAllBytes($path, $corpus[$name])
            [pscustomobject]@{ Name = $name; Path = $path }
        }

        Write-Host "Extracting modules from $($corpus.Count) corpus files"
        $modules = $yamlJobs | ForEach-Object -ThrottleLimit $ThrottleLimit -Parallel {
            ${function:Invoke-OpaCapture} = $using:invokeDef
            $r = Invoke-OpaCapture -Exe $using:opaExe -Arguments @('eval', '--format', 'json', '-i', $_.Path, 'input') -WorkingDirectory $using:work
            if ($r.ExitCode -ne 0) {
                throw "opa could not load '$($_.Name)' as YAML: $([System.Text.Encoding]::UTF8.GetString($r.Stderr))"
            }

            $root = [System.Text.Json.Nodes.JsonNode]::Parse([System.Text.Encoding]::UTF8.GetString($r.Stdout))
            $cases = $root['result'][0]['expressions'][0]['value']['cases']
            $counts = [System.Collections.Generic.List[int]]::new()
            if ($null -ne $cases) {
                $caseIndex = 0
                foreach ($case in $cases.AsArray()) {
                    $mods = $case['modules']
                    $moduleIndex = 0
                    if ($null -ne $mods) {
                        foreach ($m in $mods.AsArray()) {
                            [pscustomobject]@{
                                Input = $_.Name
                                Base  = "$($_.Name.Substring(0, $_.Name.Length - '.yaml'.Length))/$caseIndex/$moduleIndex"
                                Text  = $m.GetValue[string]()
                            }
                            $moduleIndex++
                        }
                    }

                    $counts.Add($moduleIndex)
                    $caseIndex++
                }
            }

            # Module count per case: the inventory the gate checks every golden against (completeness).
            [pscustomobject]@{ Inventory = $_.Name; Counts = $counts.ToArray() }
        }

        $moduleCounts = [ordered]@{}
        foreach ($i in @($modules | Where-Object { $_.PSObject.Properties['Inventory'] })) { $moduleCounts[$i.Inventory] = $i.Counts }
        $modules = @($modules | Where-Object { -not $_.PSObject.Properties['Inventory'] })
        if ($moduleCounts.Count -ne $corpus.Count) {
            throw "Module inventory covers $($moduleCounts.Count) corpus files; expected $($corpus.Count)."
        }

        foreach ($m in $modules) {
            $path = Join-Path $modDir "$($m.Base).rego"
            New-Item -ItemType Directory -Path (Split-Path -Parent $path) -Force | Out-Null
            [System.IO.File]::WriteAllBytes($path, [System.Text.UTF8Encoding]::new($false).GetBytes($m.Text))
        }

        Write-Host "Running opa parse/fmt over $(@($modules).Count) modules ($ThrottleLimit in parallel)"
        $kinds = $Kind
        $results = $modules | ForEach-Object -ThrottleLimit $ThrottleLimit -Parallel {
            ${function:Invoke-OpaCapture} = $using:invokeDef
            ${function:Format-OpaFailure} = $using:failureDef
            $rel = "$($_.Base).rego"
            if ($using:kinds -contains 'parse') {
                $r = Invoke-OpaCapture -Exe $using:opaExe -Arguments @('parse', '--format', 'json', $rel) -WorkingDirectory $using:modDir
                if ($r.ExitCode -eq 0) { [pscustomobject]@{ Kind = 'parse'; Name = "$($_.Base).json"; Bytes = $r.Stdout } }
                else { [pscustomobject]@{ Kind = 'parse'; Name = "$($_.Base).error.txt"; Bytes = (Format-OpaFailure $r) } }
            }

            if ($using:kinds -contains 'fmt') {
                $r = Invoke-OpaCapture -Exe $using:opaExe -Arguments @('fmt', $rel) -WorkingDirectory $using:modDir
                if ($r.ExitCode -eq 0) { [pscustomobject]@{ Kind = 'fmt'; Name = "$($_.Base).rego"; Bytes = $r.Stdout } }
                else { [pscustomobject]@{ Kind = 'fmt'; Name = "$($_.Base).error.txt"; Bytes = (Format-OpaFailure $r) } }
            }
        }

        foreach ($k in @('parse', 'fmt')) {
            if ($Kind -notcontains $k) { continue }
            $entries = [ordered]@{}
            foreach ($r in $results | Where-Object Kind -eq $k) { $entries[$r.Name] = $r.Bytes }
            $command = if ($k -eq 'parse') { 'opa parse --format json <module>.rego' } else { 'opa fmt <module>.rego' }
            $outputs["$k.tar.gz"] = New-DeterministicTarGz -Entries $entries
            $outputs["$k.meta.json"] = New-Sidecar -SidecarKind $k -Command $command -Golden "$k.tar.gz" -InputRoot 'cases.tar.gz' `
                -Layout '<input without .yaml>/<case index>/<module index>' -InputHashes $corpusHashes -Goldens $null `
                -ModuleCounts $moduleCounts
            Write-Host "$k`: $($entries.Count) goldens from $($corpusHashes.Count) inputs"
        }
    }

    # --- 4. Differential policy set (A6). ---
    if ($Kind -contains 'eval') {
        $diffDir = Join-Path $TestData 'differential'
        $manifest = Get-Content -LiteralPath (Join-Path $diffDir 'manifest.json') -Raw | ConvertFrom-Json
        $entries = [ordered]@{}
        $goldens = [ordered]@{}
        $hashes = [ordered]@{}
        foreach ($file in Get-ChildItem -LiteralPath $diffDir -Recurse -File) {
            $rel = [System.IO.Path]::GetRelativePath($diffDir, $file.FullName).Replace('\', '/')
            $hashes[$rel] = Get-Sha256Hex -Bytes ([System.IO.File]::ReadAllBytes($file.FullName))
        }

        foreach ($case in $manifest.cases) {
            $arguments = @('eval', '--format', 'json')
            $inputs = @('manifest.json')
            foreach ($m in $case.modules) { $arguments += @('-d', $m); $inputs += $m }
            if ($case.PSObject.Properties['input'] -and $case.input) { $arguments += @('-i', $case.input); $inputs += $case.input }
            $arguments += $case.query
            foreach ($i in $inputs) {
                if (-not $hashes.Contains($i)) { throw "differential case '$($case.name)' references missing file '$i'." }
            }

            $r = Invoke-OpaCapture -Exe $opaExe -Arguments $arguments -WorkingDirectory $diffDir
            $name = if ($r.ExitCode -eq 0) { "$($case.name).json" } else { "$($case.name).error.txt" }
            $entries[$name] = if ($r.ExitCode -eq 0) { $r.Stdout } else { Format-OpaFailure $r }
            $goldens[$name] = [ordered]@{ inputs = @($inputs | Sort-Object -Unique -CaseSensitive); exitCode = $r.ExitCode; args = $arguments }
        }

        $outputs['eval.tar.gz'] = New-DeterministicTarGz -Entries $entries
        $outputs['eval.meta.json'] = New-Sidecar -SidecarKind 'eval' -Command 'opa <args>' -Golden 'eval.tar.gz' -InputRoot 'differential' `
            -Layout 'explicit' -InputHashes $hashes -Goldens $goldens
        Write-Host "eval: $($entries.Count) goldens from $($hashes.Count) inputs"
    }

    # --- 5. Command goldens (A12a): commands.json of each command kind's input directory. ---
    $commandFiles = [ordered]@{}
    $commandDirs = [ordered]@{ cli = 'cli'; capabilities = 'capabilities'; check = 'cli/compile-errors' }
    foreach ($k in $commandDirs.Keys) {
        if ($Kind -contains $k) {
            $commandFiles[$k] = Invoke-CommandKind -KindName $k -InputDir $commandDirs[$k]
        }
    }

    # --- 6. Everything succeeded: replace the committed goldens. ---
    New-Item -ItemType Directory -Path $goldensDir -Force | Out-Null
    foreach ($name in $outputs.Keys) {
        $path = Join-Path $goldensDir $name
        if ($outputs[$name] -is [string]) { Write-Utf8LfFile -Path $path -Text $outputs[$name] }
        else { [System.IO.File]::WriteAllBytes($path, [byte[]]$outputs[$name]) }
    }

    foreach ($k in $commandFiles.Keys) {
        $kindOut = Join-Path $goldensDir $k
        if (Test-Path -LiteralPath $kindOut) { Remove-Item -LiteralPath $kindOut -Recurse -Force }
        New-Item -ItemType Directory -Path $kindOut -Force | Out-Null
        $files = $commandFiles[$k]
        foreach ($name in (Get-OrdinalSortedKeys $files)) {
            $path = Join-Path $kindOut $name
            New-Item -ItemType Directory -Path (Split-Path -Parent $path) -Force | Out-Null
            [System.IO.File]::WriteAllBytes($path, [byte[]]$files[$name])
        }
    }

    Write-Host "Goldens written to $goldensDir with opa $foundVersion. Review the diff like code."
}
finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
