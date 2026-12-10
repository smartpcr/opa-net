# -----------------------------------------------------------------------
# <copyright file="BaselineReplay.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

# The checks of scripts/replay-baseline-capture.ps1 (architecture 9.5 "Replay"), dot-sourced by the script and by its
# Pester tests. Every check returns an object with its counts and a problems list; none of them throws on a failed
# check, so the verdict always names every problem found.

Set-StrictMode -Version Latest

$script:BaselineMetaSchema = 'opanet-harness-baselines/v1'
$script:TrxNamespace = @{ t = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }

# capturedAtCommit must be a full object id (SHA-1 or SHA-256 repository), never a ref such as origin/main or HEAD:
# architecture 9.5 pins the capture to one commit C, and a ref would also move with the branch. Being hex, it can
# never start with '-' and reach git as an option.
$script:CommitIdPattern = '^(?:[0-9a-f]{40}|[0-9a-f]{64})$'
$script:Sha256Pattern = '^[0-9a-f]{64}$'
# file is a relative path inside the baseline directory: '/'-separated name segments, none of them '.' or '..', so it
# cannot be rooted, carry a drive or escape the directory through Join-Path.
$script:BaselineFilePattern = '^(?!.*(?:^|/)\.{1,2}(?:/|$))[A-Za-z0-9._-]+(?:/[A-Za-z0-9._-]+)*$'

# The only command and environment a replay runs (architecture 9.5). baselines.meta.json comes from the PR under review
# and the command runs through `pwsh -Command`, so an appended `; <anything>` or a variable such as DOTNET_STARTUP_HOOKS
# would run PR-authored code outside the trusted commit C. Each pattern must match the whole value; the command's
# project group must also equal the captureTest's namespace.
$script:RecordedCommandPattern = 'dotnet test tests/(?<project>[A-Za-z0-9_]+(?:\.[A-Za-z0-9_]+)*) -c Release --filter "FullyQualifiedName~HarnessBaselineCapture" --logger "trx;LogFileName=capture\.trx" --results-directory <out>/trx'
$script:RecordedEnvironmentPatterns = [ordered]@{ OPANET_CAPTURE_BASELINES = '<out>/files' }

function Get-BaselineField([object] $Object, [string] $Name) {
    if ($null -eq $Object) { return $null }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) { return $null }
    # The comma keeps a one-element array an array instead of unrolling it to its element.
    return , $property.Value
}

# Reads and validates baselines.meta.json. Returns the meta object; throws naming every missing or mistyped field,
# because a replay of an invalid provenance file proves nothing.
function Read-BaselineMeta([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Baseline provenance file '$Path' does not exist."
    }

    $meta = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    $problems = [System.Collections.Generic.List[string]]::new()
    if ((Get-BaselineField $meta 'schema') -ne $script:BaselineMetaSchema) { $problems.Add("schema is not '$script:BaselineMetaSchema'") }
    if (-not ((Get-BaselineField $meta 'move') -is [string])) { $problems.Add('move is missing') }
    $moved = Get-BaselineField $meta 'movedPaths'
    if ($moved -isnot [array] -or @($moved).Count -eq 0 -or @($moved | Where-Object { $_ -isnot [string] -or $_ -eq '' }).Count -gt 0) {
        $problems.Add('movedPaths must be a non-empty array of repository-relative paths')
    }

    $entries = Get-BaselineField $meta 'entries'
    if ($entries -isnot [array] -or @($entries).Count -eq 0) {
        $problems.Add('entries must be a non-empty array')
    }
    else {
        $index = 0
        foreach ($entry in $entries) {
            foreach ($field in 'file', 'capturedAtCommit', 'captureTest', 'command', 'sha256') {
                $value = Get-BaselineField $entry $field
                if ($value -isnot [string] -or $value -eq '') { $problems.Add("entries[$index].$field is missing") }
            }

            $commit = Get-BaselineField $entry 'capturedAtCommit'
            if ($commit -is [string] -and $commit -ne '' -and $commit -cnotmatch $script:CommitIdPattern) {
                $problems.Add("entries[$index].capturedAtCommit '$commit' is not a full lowercase commit id (40 or 64 hex digits)")
            }

            $sha256 = Get-BaselineField $entry 'sha256'
            if ($sha256 -is [string] -and $sha256 -ne '' -and $sha256 -cnotmatch $script:Sha256Pattern) {
                $problems.Add("entries[$index].sha256 '$sha256' is not 64 lowercase hex digits")
            }

            $file = Get-BaselineField $entry 'file'
            if ($file -is [string] -and $file -ne '' -and $file -cnotmatch $script:BaselineFilePattern) {
                $problems.Add("entries[$index].file '$file' is not a relative path inside the baseline directory")
            }

            $environment = Get-BaselineField $entry 'environment'
            if ($null -ne $environment -and $environment -isnot [System.Management.Automation.PSCustomObject]) {
                $problems.Add("entries[$index].environment must be an object")
            }

            $index++
        }
    }

    if ($problems.Count -gt 0) {
        throw "Baseline provenance file '$Path' is invalid: $($problems -join '; ')."
    }

    return $meta
}

# The capture-tooling source a captureTest lives in: tests/<namespace>/<class>.cs, so
# OpaNet.Conformance.HarnessBaselineCapture.CaptureConformanceBaselines -> tests/OpaNet.Conformance/HarnessBaselineCapture.cs.
function Get-CaptureToolingPath([string] $CaptureTest) {
    $parts = $CaptureTest -split '\.'
    if ($parts.Count -lt 3) {
        throw "captureTest '$CaptureTest' is not <namespace>.<class>.<method>."
    }

    $namespace = $parts[0..($parts.Count - 3)] -join '.'
    return "tests/$namespace/$($parts[-2]).cs"
}

# The allowlist Test-RecordedCommand checks against: Command is a regex for the whole command, Environment maps each
# required variable name (ordinal) to a regex for its whole value. Without $Path it is the recorded shape of
# architecture 9.5; with $Path it is read from a JSON file {"command": "<regex>", "environment": {"<name>": "<regex>"}},
# which only the Pester fixture passes.
function Get-CaptureAllowlist([string] $Path) {
    $environment = [System.Collections.Generic.Dictionary[string, string]]::new([System.StringComparer]::Ordinal)
    if (-not $Path) {
        foreach ($name in $script:RecordedEnvironmentPatterns.Keys) { $environment[$name] = $script:RecordedEnvironmentPatterns[$name] }
        return [pscustomobject]@{ Command = $script:RecordedCommandPattern; Environment = $environment }
    }

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Command allowlist '$Path' does not exist."
    }

    $json = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    $command = Get-BaselineField $json 'command'
    $variables = Get-BaselineField $json 'environment'
    if ($command -isnot [string] -or $command -eq '' -or ($null -ne $variables -and $variables -isnot [System.Management.Automation.PSCustomObject])) {
        throw "Command allowlist '$Path' must be {`"command`": `"<regex>`", `"environment`": {`"<name>`": `"<regex>`"}}."
    }

    if ($null -ne $variables) {
        foreach ($property in $variables.PSObject.Properties) {
            if ($property.Value -isnot [string]) { throw "Command allowlist '$Path': environment.$($property.Name) is not a regex string." }
            $environment[$property.Name] = $property.Value
        }
    }

    return [pscustomobject]@{ Command = $command; Environment = $environment }
}

function Test-WholeMatch([string] $Value, [string] $Pattern) {
    $match = [regex]::Match($Value, $Pattern, [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if ($match.Success -and $match.Index -eq 0 -and $match.Length -eq $Value.Length) { return $match }
    return $null
}

# Step 4, before anything runs: every entry's command must match $Allowlist.Command as a whole (and, when the pattern
# has a <project> group, name the captureTest's namespace), and its environment must set exactly the variables of
# $Allowlist.Environment, each to a value matching its pattern. A command or environment of any other shape is reported
# and never executed: the meta file is input from the PR under review, not part of the trusted commit.
function Test-RecordedCommand([object[]] $Entries, [object] $Allowlist) {
    $problems = [System.Collections.Generic.List[string]]::new()
    foreach ($entry in $Entries) {
        $file = $entry.file
        $command = "$($entry.command)"
        $match = Test-WholeMatch $command $Allowlist.Command
        if ($null -eq $match) {
            $problems.Add("$file command '$command' does not have the recorded capture shape; it was not run")
        }
        elseif ($match.Groups['project'].Success) {
            $parts = "$($entry.captureTest)" -split '\.'
            $namespace = if ($parts.Count -ge 3) { $parts[0..($parts.Count - 3)] -join '.' } else { '' }
            if ($match.Groups['project'].Value -cne $namespace) {
                $problems.Add("$file command runs tests/$($match.Groups['project'].Value), not tests/$namespace of captureTest $($entry.captureTest); it was not run")
            }
        }

        $names = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
        $environment = Get-BaselineField $entry 'environment'
        if ($null -ne $environment) {
            foreach ($property in $environment.PSObject.Properties) {
                [void] $names.Add($property.Name)
                $pattern = $null
                if (-not $Allowlist.Environment.TryGetValue($property.Name, [ref] $pattern)) {
                    $problems.Add("$file environment variable $($property.Name) is not allowed; the command was not run")
                }
                elseif ($property.Value -isnot [string] -or $null -eq (Test-WholeMatch $property.Value $pattern)) {
                    $problems.Add("$file environment $($property.Name) = '$($property.Value)' does not have the recorded shape; the command was not run")
                }
            }
        }

        foreach ($name in $Allowlist.Environment.Keys) {
            if (-not $names.Contains($name)) { $problems.Add("$file environment variable $name is missing; the command was not run") }
        }
    }

    return [pscustomobject]@{ Passed = $problems.Count -eq 0; Problems = [string[]] $problems }
}

function Invoke-BaselineGit([string] $RepoRoot, [string[]] $Arguments) {
    $output = & git -C $RepoRoot @Arguments 2>&1
    return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = (@($output) -join "`n") }
}

# Step 1: the capture commit must be an ancestor of main (git merge-base --is-ancestor).
function Test-CommitAncestorOfMain([string] $RepoRoot, [string] $Commit, [string] $MainRef) {
    $result = Invoke-BaselineGit $RepoRoot @('merge-base', '--is-ancestor', $Commit, $MainRef)
    $problems = @()
    if ($result.ExitCode -eq 1) { $problems = @("capturedAtCommit $Commit is not an ancestor of $MainRef") }
    elseif ($result.ExitCode -ne 0) { $problems = @("cannot check $Commit against ${MainRef}: $($result.Output)") }
    return [pscustomobject]@{ Passed = $result.ExitCode -eq 0; Problems = $problems }
}

# Step 2: every capture-tooling source must exist at the capture commit (git cat-file -e C:<path>).
function Test-CaptureToolingPresent([string] $RepoRoot, [string] $Commit, [string[]] $Paths) {
    $problems = @(foreach ($path in $Paths) {
            $result = Invoke-BaselineGit $RepoRoot @('cat-file', '-e', "${Commit}:$path")
            if ($result.ExitCode -ne 0) { "capture tooling $path does not exist at $Commit" }
        })
    return [pscustomobject]@{ Passed = $problems.Count -eq 0; Problems = $problems }
}

# Step 3: movedPaths must be identical at the capture commit and before the first move (git diff --quiet C <pre-move>).
function Test-MovedPathsUnchanged([string] $RepoRoot, [string] $Commit, [string] $PreMoveCommit, [string[]] $MovedPaths) {
    $result = Invoke-BaselineGit $RepoRoot (@('diff', '--quiet', $Commit, $PreMoveCommit, '--') + $MovedPaths)
    $problems = @()
    if ($result.ExitCode -eq 1) { $problems = @("movedPaths differ between $Commit and $PreMoveCommit") }
    elseif ($result.ExitCode -ne 0) { $problems = @("cannot compare movedPaths between $Commit and ${PreMoveCommit}: $($result.Output)") }
    return [pscustomobject]@{ Passed = $result.ExitCode -eq 0; Problems = $problems }
}

# Step 5: the capture.trx under $TrxDirectory must report at least one executed test, notExecuted = 0, and each of
# $CaptureTests (<className>.<method>) present, executed and Passed. A filter that matched nothing (VSTest exits 0
# with 0 tests) fails here.
function Test-CaptureTrx([string] $TrxDirectory, [string[]] $CaptureTests) {
    $problems = [System.Collections.Generic.List[string]]::new()
    $executed = 0
    $passed = 0
    $trx = @()
    if (Test-Path -LiteralPath $TrxDirectory -PathType Container) {
        $trx = @(Get-ChildItem -LiteralPath $TrxDirectory -Recurse -File -Filter 'capture.trx')
    }

    if ($trx.Count -ne 1) {
        $problems.Add("expected one capture.trx under $TrxDirectory, found $($trx.Count)")
        return [pscustomobject]@{ Passed = $false; TestsExecuted = 0; TestsPassed = 0; Problems = [string[]] $problems }
    }

    try {
        [xml] $document = Get-Content -LiteralPath $trx[0].FullName -Raw
    }
    catch {
        $problems.Add("capture.trx is not valid XML: $($_.Exception.Message)")
        return [pscustomobject]@{ Passed = $false; TestsExecuted = 0; TestsPassed = 0; Problems = [string[]] $problems }
    }

    $counters = Select-Xml -Xml $document -XPath '/t:TestRun/t:ResultSummary/t:Counters' -Namespace $script:TrxNamespace | Select-Object -First 1
    $counts = @{}
    foreach ($name in 'executed', 'passed', 'notExecuted') {
        $raw = if ($null -ne $counters) { $counters.Node.GetAttribute($name) } else { '' }
        $value = 0
        if ([int]::TryParse($raw, [ref] $value) -and $value -ge 0) { $counts[$name] = $value }
        else {
            $counts[$name] = 0
            $problems.Add("capture.trx Counters has no valid $name count")
        }
    }

    $executed = $counts['executed']
    $passed = $counts['passed']
    if ($executed -eq 0) { $problems.Add('capture.trx reports 0 executed tests') }
    if ($counts['notExecuted'] -ne 0) { $problems.Add("capture.trx reports notExecuted = $($counts['notExecuted'])") }

    # Ordinal: a TRX entry Fixture.Capture.Run is not the captureTest fixture.capture.run (PowerShell hashtables are
    # case-insensitive, .NET identifiers are not).
    $outcomes = [System.Collections.Generic.Dictionary[string, string]]::new([System.StringComparer]::Ordinal)
    foreach ($result in Select-Xml -Xml $document -XPath '/t:TestRun/t:Results/t:UnitTestResult' -Namespace $script:TrxNamespace) {
        $outcomes[$result.Node.GetAttribute('testId')] = $result.Node.GetAttribute('outcome')
    }

    $definitions = [System.Collections.Generic.Dictionary[string, string]]::new([System.StringComparer]::Ordinal)
    foreach ($test in Select-Xml -Xml $document -XPath '/t:TestRun/t:TestDefinitions/t:UnitTest' -Namespace $script:TrxNamespace) {
        $method = $test.Node.SelectSingleNode('*[local-name()="TestMethod"]')
        if ($null -eq $method) { continue }
        $definitions["$($method.GetAttribute('className')).$($method.GetAttribute('name'))"] = $test.Node.GetAttribute('id')
    }

    foreach ($captureTest in $CaptureTests | Sort-Object -Unique -CaseSensitive) {
        $testId = $null
        if (-not $definitions.TryGetValue($captureTest, [ref] $testId)) {
            $problems.Add("captureTest $captureTest is not in capture.trx")
            continue
        }

        $outcome = $null
        if (-not $outcomes.TryGetValue($testId, [ref] $outcome)) { $problems.Add("captureTest $captureTest has no result in capture.trx") }
        elseif ($outcome -cne 'Passed') { $problems.Add("captureTest $captureTest outcome is $outcome, expected Passed") }
    }

    return [pscustomobject]@{ Passed = $problems.Count -eq 0; TestsExecuted = $executed; TestsPassed = $passed; Problems = [string[]] $problems }
}

function Get-BaselineSha256([string] $Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

# Step 7: removes $Worktree (git worktree remove --force, then git worktree prune). Fails, naming each problem, when
# either git command fails, the directory is still there or git still lists the worktree. The worktree's leaf name is
# unique per replay, so it identifies the worktree in `git worktree list` whatever form git prints the path in.
function Remove-ReplayWorktree([string] $RepoRoot, [string] $Worktree) {
    $problems = [System.Collections.Generic.List[string]]::new()
    $removed = Invoke-BaselineGit $RepoRoot @('worktree', 'remove', '--force', $Worktree)
    if ($removed.ExitCode -ne 0) { $problems.Add("cannot remove worktree ${Worktree}: $($removed.Output)") }

    $pruned = Invoke-BaselineGit $RepoRoot @('worktree', 'prune')
    if ($pruned.ExitCode -ne 0) { $problems.Add("git worktree prune failed: $($pruned.Output)") }

    if (Test-Path -LiteralPath $Worktree) { $problems.Add("worktree directory $Worktree still exists") }

    $leaf = Split-Path -Leaf $Worktree
    $listed = Invoke-BaselineGit $RepoRoot @('worktree', 'list', '--porcelain')
    if ($listed.ExitCode -ne 0) {
        $problems.Add("cannot list worktrees: $($listed.Output)")
    }
    elseif (@($listed.Output -split "`n" | Where-Object { $_.StartsWith('worktree ') -and $_.TrimEnd().EndsWith($leaf, [System.StringComparison]::Ordinal) }).Count -gt 0) {
        $problems.Add("worktree $Worktree is still registered")
    }

    return [pscustomobject]@{ Passed = $problems.Count -eq 0; Problems = [string[]] $problems }
}

# Step 6: every entry's file must be produced under $ProducedDirectory, byte-equal to the committed file under
# $BaselineDirectory, and both must hash to the entry's sha256.
function Test-CaptureFiles([object[]] $Entries, [string] $ProducedDirectory, [string] $BaselineDirectory) {
    $problems = [System.Collections.Generic.List[string]]::new()
    $produced = 0
    $matched = 0
    foreach ($entry in $Entries) {
        $file = $entry.file
        $producedPath = Join-Path $ProducedDirectory $file
        $committedPath = Join-Path $BaselineDirectory $file
        if (-not (Test-Path -LiteralPath $producedPath -PathType Leaf)) {
            $problems.Add("$file was not produced")
            continue
        }

        $produced++
        if (-not (Test-Path -LiteralPath $committedPath -PathType Leaf)) {
            $problems.Add("$file is not committed in $BaselineDirectory")
            continue
        }

        $expected = "$($entry.sha256)".ToLowerInvariant()
        $committedHash = Get-BaselineSha256 $committedPath
        $producedHash = Get-BaselineSha256 $producedPath
        $ok = $true
        if ($committedHash -ne $expected) {
            $problems.Add("$file committed SHA-256 $committedHash does not match the meta entry $expected")
            $ok = $false
        }

        if ($producedHash -ne $committedHash) {
            $problems.Add("$file produced bytes differ from the committed file (SHA-256 $producedHash, committed $committedHash)")
            $ok = $false
        }

        if ($ok) { $matched++ }
    }

    return [pscustomobject]@{
        Passed        = $problems.Count -eq 0 -and $matched -eq @($Entries).Count
        FilesExpected = @($Entries).Count
        FilesProduced = $produced
        FilesMatched  = $matched
        Problems      = [string[]] $problems
    }
}

# Step 4: runs $Command in $WorkingDirectory with $Environment (both with <out> replaced by $OutDirectory), in a child
# of the current PowerShell. The child's output goes to stderr so stdout stays the JSON verdict. Returns the exit code.
# Callers pass only a command and environment that Test-RecordedCommand accepted.
function Invoke-RecordedCapture([string] $WorkingDirectory, [string] $Command, [object] $Environment, [string] $OutDirectory) {
    $resolvedCommand = $Command.Replace('<out>', $OutDirectory)
    $saved = @{}
    if ($null -ne $Environment) {
        foreach ($property in $Environment.PSObject.Properties) {
            $saved[$property.Name] = [Environment]::GetEnvironmentVariable($property.Name)
            [Environment]::SetEnvironmentVariable($property.Name, "$($property.Value)".Replace('<out>', $OutDirectory))
        }
    }

    $shell = (Get-Process -Id $PID).Path
    Push-Location -LiteralPath $WorkingDirectory
    try {
        [Console]::Error.WriteLine("replay: running '$resolvedCommand' in $WorkingDirectory")
        & $shell -NoProfile -NonInteractive -Command $resolvedCommand 2>&1 | ForEach-Object { [Console]::Error.WriteLine("$_") }
        return $LASTEXITCODE
    }
    finally {
        Pop-Location
        foreach ($name in $saved.Keys) {
            [Environment]::SetEnvironmentVariable($name, $saved[$name])
        }
    }
}
