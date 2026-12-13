# -----------------------------------------------------------------------
# <copyright file="vendor-opa.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

<#
.SYNOPSIS
Vendors the OPA conformance corpus and capability files into testdata/opa-<version>/ (D3, C-1, C-64).

.DESCRIPTION
Off-gate developer procedure (cross-platform PowerShell 7.4+). The gate never runs it.

1. Shallow-clones OPA at -Tag (or uses -SourceDir, an existing checkout of that tag).
2. Refuses to continue unless HEAD starts with -Commit and the checkout has no modified or
   untracked files under the pinned paths. All bytes are then read from that commit's Git tree
   (never from the working directory), so the output is exactly the upstream content.
3. Packs v1/test/cases/testdata/v1/** into ONE deterministic archive cases.tar.gz
   (sorted entries, fixed mtime; see scripts/lib/DeterministicArchive.ps1), so a re-vendor
   changes a handful of files instead of 1,208.
4. Copies capabilities.json, builtin_metadata.json and LICENSE verbatim, the compiler diagnostic
   cases v1/test/compilecases/testdata/v1/** into compilecases/ and the TestScheduler sources
   v1/test/scheduler/{scheduler_test.go,testdata/data_10nodes_30pods.json} into scheduler/
   (PG-01, PAR-ENG-03, PAR-ENG-04), writes NOTICE, and writes SOURCE.txt recording tag, commit,
   entry counts and the SHA-256 of every vendored file.

Nothing under -Destination is touched until every step above has succeeded.

.EXAMPLE
pwsh scripts/vendor-opa.ps1
#>
[CmdletBinding()]
param(
    [string] $Tag = 'v1.23.0',
    [string] $Commit = '7c0ba9d',
    [string] $Repository = 'https://github.com/open-policy-agent/opa.git',
    [string] $Destination = (Join-Path $PSScriptRoot '..' 'testdata' 'opa-1.23.0'),
    [string] $SourceDir
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'lib' 'DeterministicArchive.ps1')

$corpusPath = 'v1/test/cases/testdata/v1'
$verbatimFiles = @('capabilities.json', 'builtin_metadata.json', 'LICENSE')
# Upstream directory -> directory under -Destination; every file below it is copied byte-for-byte.
$compileCasesPath = 'v1/test/compilecases/testdata/v1'
$schedulerPath = 'v1/test/scheduler'
$schedulerFiles = @("$schedulerPath/scheduler_test.go", "$schedulerPath/testdata/data_10nodes_30pods.json")
$cloneDir = $null

# Reads blobs straight from the commit's tree, so working-directory bytes never reach testdata/.
function Read-GitTreeFile {
    param([string] $Repo, [string] $Revision, [string[]] $Path)

    $previous = [Console]::OutputEncoding
    [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
    try {
        $listing = (& git -C $Repo ls-tree -r -z --full-tree $Revision -- @Path | Out-String)
        if ($LASTEXITCODE -ne 0) { throw "git ls-tree $Revision failed (exit $LASTEXITCODE)." }
    }
    finally {
        [Console]::OutputEncoding = $previous
    }

    $blobs = [System.Collections.Generic.List[object]]::new()
    foreach ($record in $listing.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)) {
        $record = $record.TrimStart("`r", "`n")
        if (-not $record) { continue }
        $meta, $name = $record.Split([char]9, 2)
        $mode, $type, $sha = $meta.Split(' ')
        if ($type -ne 'blob' -or $mode -notin @('100644', '100755')) {
            throw "'$name' in $Revision is a $type with mode $mode; only regular files can be vendored."
        }

        $blobs.Add([pscustomobject]@{ Name = $name; Sha = $sha })
    }

    $psi = [System.Diagnostics.ProcessStartInfo]::new('git')
    foreach ($a in @('-C', $Repo, 'cat-file', '--batch')) { $psi.ArgumentList.Add($a) }
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.UseShellExecute = $false
    $process = [System.Diagnostics.Process]::Start($psi)
    $files = [ordered]@{}
    try {
        $out = $process.StandardOutput.BaseStream
        foreach ($blob in $blobs) {
            $process.StandardInput.Write("$($blob.Sha)`n")
            $process.StandardInput.Flush()
            $header = [System.Text.StringBuilder]::new()
            while (($b = $out.ReadByte()) -ne 10) {
                if ($b -lt 0) { throw "git cat-file ended while reading $($blob.Name)." }
                [void]$header.Append([char]$b)
            }

            $parts = $header.ToString().Split(' ')
            if ($parts.Count -ne 3 -or $parts[1] -ne 'blob') { throw "git cat-file returned '$header' for $($blob.Name)." }
            $bytes = [byte[]]::new([long]$parts[2])
            $out.ReadExactly($bytes, 0, $bytes.Length)
            [void]$out.ReadByte()
            $files[$blob.Name] = $bytes
        }
    }
    finally {
        $process.StandardInput.Close()
        $process.WaitForExit()
        $process.Dispose()
    }

    return $files
}

try {
    if ($SourceDir) {
        $checkout = (Resolve-Path -LiteralPath $SourceDir).Path
    }
    else {
        $cloneDir = Join-Path ([System.IO.Path]::GetTempPath()) "opanet-vendor-$([guid]::NewGuid().ToString('N'))"
        Write-Host "Cloning $Repository at $Tag into $cloneDir"
        & git -c advice.detachedHead=false clone --quiet --depth 1 --branch $Tag $Repository $cloneDir
        if ($LASTEXITCODE -ne 0) {
            throw "git clone of $Repository at $Tag failed (exit $LASTEXITCODE)."
        }

        $checkout = $cloneDir
    }

    $head = (& git -C $checkout rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0 -or -not $head.StartsWith($Commit, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Checkout at '$checkout' is commit '$head'; expected tag $Tag to be commit $Commit. Refusing to vendor."
    }

    # NOTICE states the files are unmodified upstream content, so local edits must not pass silently.
    $pinned = @($corpusPath, $compileCasesPath) + $schedulerFiles + $verbatimFiles
    $dirty = @(& git -C $checkout status --porcelain=v1 --untracked-files=all -- @pinned)
    if ($LASTEXITCODE -ne 0) {
        throw "git status in '$checkout' failed (exit $LASTEXITCODE)."
    }

    if ($dirty.Count -gt 0) {
        throw "Checkout at '$checkout' has local changes to pinned inputs; refusing to vendor:`n  $($dirty -join "`n  ")"
    }

    $entries = [ordered]@{}
    $corpusFiles = Read-GitTreeFile -Repo $checkout -Revision $head -Path @("$corpusPath/")
    foreach ($name in $corpusFiles.Keys) {
        $entries[(ConvertTo-ArchiveEntryName -Name $name.Substring($corpusPath.Length + 1))] = $corpusFiles[$name]
    }

    if ($entries.Count -eq 0) {
        throw "Corpus directory '$corpusPath' is empty or missing in $head."
    }

    $archive = New-DeterministicTarGz -Entries $entries
    $roundTrip = Read-TarGzEntries -Bytes $archive
    if ($roundTrip.Count -ne $entries.Count) {
        throw "Archive round trip yielded $($roundTrip.Count) entries; expected $($entries.Count)."
    }

    $verbatim = Read-GitTreeFile -Repo $checkout -Revision $head -Path $verbatimFiles
    foreach ($name in $verbatimFiles) {
        if (-not $verbatim.Contains($name)) {
            throw "Upstream file '$name' not found in $head."
        }
    }

    # Relative path under -Destination -> bytes, for the loose (unpacked) vendored sources.
    $loose = [ordered]@{}
    $compileCases = Read-GitTreeFile -Repo $checkout -Revision $head -Path @("$compileCasesPath/")
    foreach ($name in $compileCases.Keys) {
        $loose["compilecases/$($name.Substring($compileCasesPath.Length + 1))"] = $compileCases[$name]
    }

    if ($compileCases.Count -eq 0) {
        throw "Compile-case directory '$compileCasesPath' is empty or missing in $head."
    }

    $scheduler = Read-GitTreeFile -Repo $checkout -Revision $head -Path $schedulerFiles
    foreach ($name in $schedulerFiles) {
        if (-not $scheduler.Contains($name)) {
            throw "Upstream file '$name' not found in $head."
        }

        $loose["scheduler/$($name.Substring($schedulerPath.Length + 1))"] = $scheduler[$name]
    }

    $source = [System.Text.StringBuilder]::new()
    [void]$source.Append("# Generated by scripts/vendor-opa.ps1. Do not edit; re-run the script to re-vendor.`n")
    [void]$source.Append("repository: $($Repository -replace '\.git$', '')`n")
    [void]$source.Append("tag: $Tag`n")
    [void]$source.Append("commit: $head`n")
    [void]$source.Append("corpus_path: $corpusPath`n")
    [void]$source.Append("corpus_entries: $($entries.Count)`n")
    [void]$source.Append("archive: cases.tar.gz`n")
    [void]$source.Append("archive_sha256: $(Get-Sha256Hex -Bytes $archive)`n")
    foreach ($name in $verbatimFiles) {
        [void]$source.Append("$($name)_sha256: $(Get-Sha256Hex -Bytes $verbatim[$name])`n")
    }

    [void]$source.Append("compilecases_path: $compileCasesPath`n")
    [void]$source.Append("compilecases_entries: $($compileCases.Count)`n")
    [void]$source.Append("scheduler_path: $schedulerPath`n")
    foreach ($name in $loose.Keys) {
        [void]$source.Append("$($name)_sha256: $(Get-Sha256Hex -Bytes $loose[$name])`n")
    }

    $notice = @"
OpaNet conformance test data
Copyright (c) Microsoft Corp.

This directory contains files from Open Policy Agent (OPA),
https://github.com/open-policy-agent/opa, tag $Tag (commit $head):

  cases.tar.gz           packed copy of $corpusPath/**
  capabilities.json      capabilities.json
  builtin_metadata.json  builtin_metadata.json
  LICENSE                LICENSE
  compilecases/**        $compileCasesPath/**
  scheduler/**           $($schedulerFiles -join "`n                         ")

Copyright The OPA Authors. Licensed under the Apache License, Version 2.0
(see LICENSE in this directory). The files are redistributed unmodified,
except that the conformance corpus is packed into a single tar.gz archive.

The golden files under goldens/ are output of the OPA $($Tag.TrimStart('v')) binary
(scripts/regen-goldens.ps1) and are derived from the files above.

tests/OpaNet.Conformance.Core/AuthzWorkload.cs is a C# port of
v1/test/authz/testing.go at the same tag (Copyright 2019 The OPA Authors,
Apache License, Version 2.0): upstream's policy.restauthz module verbatim and
its dataset and input generators, served as the 'authz' conformance source.

"@

    New-Item -ItemType Directory -Path $Destination -Force | Out-Null
    [System.IO.File]::WriteAllBytes((Join-Path $Destination 'cases.tar.gz'), $archive)
    foreach ($name in $verbatimFiles) {
        [System.IO.File]::WriteAllBytes((Join-Path $Destination $name), $verbatim[$name])
    }

    # A re-vendor replaces these directories wholesale, so a file removed upstream does not linger.
    foreach ($dir in 'compilecases', 'scheduler') {
        $path = Join-Path $Destination $dir
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
    }

    foreach ($name in $loose.Keys) {
        $path = Join-Path $Destination $name
        New-Item -ItemType Directory -Path (Split-Path -Parent $path) -Force | Out-Null
        [System.IO.File]::WriteAllBytes($path, $loose[$name])
    }

    Write-Utf8LfFile -Path (Join-Path $Destination 'NOTICE') -Text $notice
    Write-Utf8LfFile -Path (Join-Path $Destination 'SOURCE.txt') -Text $source.ToString()

    Write-Host "Vendored $($entries.Count) corpus entries from $Tag ($head) into $Destination"
    Write-Host "archive_sha256: $(Get-Sha256Hex -Bytes $archive)"
}
finally {
    if ($cloneDir -and (Test-Path -LiteralPath $cloneDir)) {
        Remove-Item -LiteralPath $cloneDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
