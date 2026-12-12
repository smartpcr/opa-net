# -----------------------------------------------------------------------
# <copyright file="fuzz-differential.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

<#
.SYNOPSIS
Differential fuzz run (FUZ-019): every program evaluated by the real `opa` 1.23.0 and by `opanet`, compared.

.DESCRIPTION
Off-gate developer procedure (cross-platform PowerShell 7.4+). The gate never runs it against a real opa; the
`differential` target of `fuzz.run` (FuzzDriver) runs it for FUZ-019, and scripts/tests/fuzz-differential.Tests.ps1
checks it against fake opa and opanet scripts.

Refuses to run (exit 2, no program run, nothing written) unless `opa version` reports exactly 1.23.0, the guard of
regen-goldens.ps1 (pinned: no parameter overrides it), unless -Opanet and -ProgramsDir exist, and unless -OutDir is
safe to empty (see below).

A program is a `<name>.rego` file directly under -ProgramsDir, with an optional `<name>.input.json` beside it. In
ordinal name order, each runs from -ProgramsDir as
    opa    eval --format json -d <name>.rego [-i <name>.input.json] <Query>
    opanet eval --format json -d <name>.rego [-i <name>.input.json] <Query>
and the two are compared by exit code and by JSON-normalised stdout (object keys in ordinal order, insignificant
whitespace dropped, numbers compared by exact value with no rounding, so 1, 1.0 and 1e0 are equal and any two different
values are not; stdout that is not JSON is compared as text with LF line ends).

A program where opanet exits 2 naming `opanet_missing_builtins` is counted in `missingBuiltins` and not compared. A
program where opanet exits with a code other than 0, 1 or 2, or outlives -TimeoutSec, is a crash. Every crash and
every other difference is a finding, saved as a candidate fixture under -OutDir: the folder `<name>` holding the
program, its input and the two outputs (`opa.json`, `opanet.json`: exit code, stdout, stderr). Once the guards
pass, -OutDir is created, or emptied if it exists, so it holds only this run's candidates (it stays empty when
nothing differs); nothing else is written to it. A refused run leaves -OutDir untouched. -OutDir must not be a file
and must not contain -ProgramsDir, -Opa, -Opanet or the current folder (refused, exit 2).

Stdout is one line, the JSON summary:
    {"iterations":<programs>,"crashes":<n>,"findings":[{"program","reason","opaExitCode","opanetExitCode","fixture"}],"missingBuiltins":<n>}
`reason` is `crash`, `exitCode` or `stdout`. Exit 0 when there is no finding, 1 when there is any, 2 when refused.

The PD-1 re-sync mode (-OldOpa, -NewOpa) is not part of FUZ-019 and is not implemented.

.EXAMPLE
pwsh scripts/fuzz-differential.ps1 -ProgramsDir ./programs -Opanet ./tools/opanet -OutDir ./TestResults/fuzz/differential
pwsh scripts/fuzz-differential.ps1 -ProgramsDir ./programs -Opanet ./tools/opanet.exe -Opa ~/bin/opa-1.23.0 -OutDir ./out
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $ProgramsDir,

    [Parameter(Mandatory = $true)]
    [string] $Opanet,

    [string] $Opa = 'opa',

    [Parameter(Mandatory = $true)]
    [string] $OutDir,

    [string] $Query = 'data',

    [ValidateRange(1, 3600)]
    [int] $TimeoutSec = 60
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# Pinned, not a parameter: FUZ-019 compares against exactly this opa, the regen-goldens.ps1 guard.
$RequiredVersion = '1.23.0'

$Utf8 = [System.Text.UTF8Encoding]::new($false)

function Write-Refusal {
    param([string] $Message)

    [Console]::Error.WriteLine("fuzz-differential: $Message")
    exit 2
}

# True when the full path $Path is $Folder itself or lies under it (case-insensitive on Windows and macOS).
function Test-PathWithin {
    param([string] $Path, [string] $Folder)

    $comparison = if ($IsLinux) { [System.StringComparison]::Ordinal } else { [System.StringComparison]::OrdinalIgnoreCase }
    $separators = [char[]]@([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    $p = $Path.TrimEnd($separators)
    $f = $Folder.TrimEnd($separators)
    return $p.Equals($f, $comparison) -or $p.StartsWith($f + [System.IO.Path]::DirectorySeparatorChar, $comparison)
}

function Invoke-Capture {
    param([string] $Exe, [string[]] $Arguments, [string] $WorkingDirectory, [int] $TimeoutMs)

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
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.Environment['NO_COLOR'] = '1'
    $process = [System.Diagnostics.Process]::Start($psi)
    try {
        $process.StandardInput.Close()
        $out = [System.IO.MemoryStream]::new()
        $err = [System.IO.MemoryStream]::new()
        $outTask = $process.StandardOutput.BaseStream.CopyToAsync($out)
        $errTask = $process.StandardError.BaseStream.CopyToAsync($err)
        $timedOut = -not $process.WaitForExit($TimeoutMs)
        if ($timedOut) {
            $process.Kill($true)
            $process.WaitForExit()
        }

        $null = [System.Threading.Tasks.Task]::WaitAll(@($outTask, $errTask), 10000)
        return [pscustomobject]@{
            ExitCode = if ($timedOut) { -1 } else { $process.ExitCode }
            TimedOut = $timedOut
            Stdout   = $Utf8.GetString($out.ToArray())
            Stderr   = $Utf8.GetString($err.ToArray())
        }
    }
    finally {
        $process.Dispose()
    }
}

function ConvertTo-JsonStringLiteral {
    param([string] $Value)

    $escaped = [regex]::Replace($Value, '[\\"\x00-\x1f]', {
            param($m)
            switch ($m.Value) {
                '\' { '\\' }
                '"' { '\"' }
                default { '\u{0:x4}' -f [int][char]$m.Value }
            }
        })
    return '"' + $escaped + '"'
}

# The exact value of a JSON number literal as `<sign><significant digits>e<exponent>`, with no rounding: 1, 1.0, 1e0
# and 10e-1 all give `1e0`; 1e29 and 100000000000000000000000000000 give `1e29`; any two different values differ.
# Zero (any spelling, either sign) is `0`.
function ConvertTo-CanonicalNumber {
    param([string] $Raw)

    $m = [regex]::Match($Raw, '^(?<sign>-?)(?<int>\d+)(?:\.(?<frac>\d+))?(?:[eE](?<exp>[+-]?\d+))?$')
    if (-not $m.Success) {
        return $Raw
    }

    $digits = $m.Groups['int'].Value + $m.Groups['frac'].Value
    $exponent = [System.Numerics.BigInteger]::Zero
    if ($m.Groups['exp'].Success) {
        $exponent = [System.Numerics.BigInteger]::Parse($m.Groups['exp'].Value, [System.Globalization.CultureInfo]::InvariantCulture)
    }

    # Value = 0.<digits> scaled: digits * 10^(exponent - fractionLength).
    $exponent -= $m.Groups['frac'].Value.Length
    $significant = $digits.TrimStart('0')
    if ($significant.Length -eq 0) {
        return '0'
    }

    $trimmed = $significant.TrimEnd('0')
    $exponent += $significant.Length - $trimmed.Length
    return $m.Groups['sign'].Value + $trimmed + 'e' + $exponent.ToString([System.Globalization.CultureInfo]::InvariantCulture)
}

function Add-NormalJson {
    param([System.Text.Json.JsonElement] $Element, [System.Text.StringBuilder] $Text)

    switch ($Element.ValueKind) {
        'Object' {
            $names = [System.Collections.Generic.List[string]]::new()
            foreach ($property in $Element.EnumerateObject()) { $names.Add($property.Name) }
            $names.Sort([System.StringComparer]::Ordinal)
            $null = $Text.Append('{')
            for ($i = 0; $i -lt $names.Count; $i++) {
                if ($i -gt 0) { $null = $Text.Append(',') }
                $null = $Text.Append((ConvertTo-JsonStringLiteral $names[$i])).Append(':')
                Add-NormalJson -Element $Element.GetProperty($names[$i]) -Text $Text
            }

            $null = $Text.Append('}')
        }
        'Array' {
            $null = $Text.Append('[')
            $first = $true
            foreach ($item in $Element.EnumerateArray()) {
                if (-not $first) { $null = $Text.Append(',') }
                $first = $false
                Add-NormalJson -Element $item -Text $Text
            }

            $null = $Text.Append(']')
        }
        'String' { $null = $Text.Append((ConvertTo-JsonStringLiteral $Element.GetString())) }
        'Number' { $null = $Text.Append((ConvertTo-CanonicalNumber $Element.GetRawText())) }
        default { $null = $Text.Append($Element.GetRawText()) }
    }
}

# The comparison key of one stdout: `json:<normal form>` when it is one JSON document, `text:<text>` otherwise.
function Get-NormalStdout {
    param([string] $Stdout)

    $text = $Stdout.Replace("`r`n", "`n").Trim()
    if ($text.Length -eq 0) {
        return 'text:'
    }

    try {
        $document = [System.Text.Json.JsonDocument]::Parse($text, [System.Text.Json.JsonDocumentOptions]::new())
    }
    catch {
        return "text:$text"
    }

    try {
        $normal = [System.Text.StringBuilder]::new()
        Add-NormalJson -Element $document.RootElement -Text $normal
        return "json:$normal"
    }
    catch {
        return "text:$text"
    }
    finally {
        $document.Dispose()
    }
}

function Save-Candidate {
    param([string] $Name, [string] $Program, [string] $InputFile, $OpaResult, $OpanetResult, [string] $Reason)

    $folder = Join-Path $OutDir $Name
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $ProgramsDir $Program) -Destination $folder
    if ($InputFile) {
        Copy-Item -LiteralPath (Join-Path $ProgramsDir $InputFile) -Destination $folder
    }

    foreach ($side in @(@{ Name = 'opa'; Result = $OpaResult }, @{ Name = 'opanet'; Result = $OpanetResult })) {
        $record = [ordered]@{
            program  = $Program
            input    = if ($InputFile) { $InputFile } else { $null }
            query    = $Query
            reason   = $Reason
            exitCode = $side.Result.ExitCode
            timedOut = $side.Result.TimedOut
            stdout   = $side.Result.Stdout
            stderr   = $side.Result.Stderr
        }
        [System.IO.File]::WriteAllText((Join-Path $folder "$($side.Name).json"), ($record | ConvertTo-Json -Depth 4) + "`n", $Utf8)
    }

    return $folder
}

# --- 1. Refuse to run against the wrong opa (the regen-goldens.ps1 guard). Nothing runs or is written before this. ---
$opaCommand = Get-Command -Name $Opa -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if ($null -eq $opaCommand) {
    Write-Refusal "'$Opa' was not found. OPA $RequiredVersion is required on PATH (or pass -Opa <path>). No program was run."
}

$opaExe = $opaCommand.Source
$versionText = (& $opaExe version 2>&1 | Out-String)
$versionMatch = [regex]::Match($versionText, '(?m)^Version:\s*(\S+)\s*$')
$foundVersion = if ($versionMatch.Success) { $versionMatch.Groups[1].Value } else { '<unknown>' }
if ($LASTEXITCODE -ne 0 -or $foundVersion -ne $RequiredVersion) {
    Write-Refusal "requires opa $RequiredVersion, but '$opaExe' reports version $foundVersion. No program was run."
}

$opanetCommand = Get-Command -Name $Opanet -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if ($null -eq $opanetCommand) {
    Write-Refusal "the opanet tool '$Opanet' was not found (pass the installed tool's path with -Opanet). No program was run."
}

$opanetExe = $opanetCommand.Source
if (-not (Test-Path -LiteralPath $ProgramsDir -PathType Container)) {
    Write-Refusal "-ProgramsDir '$ProgramsDir' is not a folder. No program was run."
}

$ProgramsDir = (Resolve-Path -LiteralPath $ProgramsDir).ProviderPath
$OutDir = [System.IO.Path]::GetFullPath($OutDir, (Get-Location).ProviderPath)
if (Test-Path -LiteralPath $OutDir -PathType Leaf) {
    Write-Refusal "-OutDir '$OutDir' is a file. No program was run."
}

# -OutDir is emptied below, so it must not hold the programs, either tool or the current folder.
foreach ($kept in @($ProgramsDir, $opaExe, $opanetExe, (Get-Location).ProviderPath)) {
    if (Test-PathWithin -Path $kept -Folder $OutDir) {
        Write-Refusal "-OutDir '$OutDir' contains '$kept', and every run empties -OutDir. No program was run."
    }
}

# A fresh -OutDir: candidates from an earlier run must not stay beside this run's.
if (Test-Path -LiteralPath $OutDir -PathType Container) {
    Get-ChildItem -LiteralPath $OutDir -Force | Remove-Item -Recurse -Force
}

New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

# --- 2. Run every program through both and compare. ---
$programs = [System.Collections.Generic.List[string]]::new()
foreach ($file in Get-ChildItem -LiteralPath $ProgramsDir -File) {
    if ($file.Extension -ceq '.rego') { $programs.Add($file.Name) }
}

$programs.Sort([System.StringComparer]::Ordinal)
$timeoutMs = $TimeoutSec * 1000
$crashes = 0
$missingBuiltins = 0
$findings = [System.Collections.Generic.List[object]]::new()
for ($i = 0; $i -lt $programs.Count; $i++) {
    $program = $programs[$i]
    $name = [System.IO.Path]::GetFileNameWithoutExtension($program)
    $inputFile = "$name.input.json"
    $arguments = @('eval', '--format', 'json', '-d', $program)
    if (Test-Path -LiteralPath (Join-Path $ProgramsDir $inputFile) -PathType Leaf) {
        $arguments += @('-i', $inputFile)
    }
    else {
        $inputFile = $null
    }

    $arguments += $Query
    $opaResult = Invoke-Capture -Exe $opaExe -Arguments $arguments -WorkingDirectory $ProgramsDir -TimeoutMs $timeoutMs
    $opanetResult = Invoke-Capture -Exe $opanetExe -Arguments $arguments -WorkingDirectory $ProgramsDir -TimeoutMs $timeoutMs

    $reason = $null
    if ($opanetResult.TimedOut -or $opanetResult.ExitCode -notin @(0, 1, 2)) {
        $crashes++
        $reason = 'crash'
    }
    elseif ($opanetResult.ExitCode -eq 2 -and ($opanetResult.Stdout + $opanetResult.Stderr).Contains('opanet_missing_builtins')) {
        $missingBuiltins++
    }
    elseif ($opaResult.TimedOut -or $opaResult.ExitCode -ne $opanetResult.ExitCode) {
        $reason = 'exitCode'
    }
    elseif ((Get-NormalStdout $opaResult.Stdout) -cne (Get-NormalStdout $opanetResult.Stdout)) {
        $reason = 'stdout'
    }

    if ($null -ne $reason) {
        $fixture = Save-Candidate -Name $name -Program $program -InputFile $inputFile -OpaResult $opaResult -OpanetResult $opanetResult -Reason $reason
        $findings.Add([ordered]@{
                program        = $program
                reason         = $reason
                opaExitCode    = $opaResult.ExitCode
                opanetExitCode = $opanetResult.ExitCode
                fixture        = $fixture
            })
    }

    if (($i + 1) % 500 -eq 0) {
        [Console]::Error.WriteLine("fuzz-differential: $($i + 1)/$($programs.Count) programs, $($findings.Count) findings")
    }
}

# --- 3. The summary, the only stdout line. ---
$summary = [ordered]@{
    iterations      = $programs.Count
    crashes         = $crashes
    findings        = $findings
    missingBuiltins = $missingBuiltins
}
[Console]::Out.WriteLine(($summary | ConvertTo-Json -Depth 5 -Compress))
exit $(if ($findings.Count -gt 0) { 1 } else { 0 })
