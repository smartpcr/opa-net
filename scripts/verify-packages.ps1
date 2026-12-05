# -----------------------------------------------------------------------
# <copyright file="verify-packages.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

<#
.SYNOPSIS
    Asserts that every packed .nupkg carries its binaries (Stage 9.2, E2E-P9-09).

.DESCRIPTION
    Lists the entries of each archive in -PackagesDirectory and checks:
      * a library package contains lib/<TargetFramework>/<PackageId>.dll;
      * the tool package (-ToolPackageId, default OpaNet.Cli) contains tools/<TargetFramework>/any/<ToolPackageId>.dll
        and a tools/<TargetFramework>/any/DotnetToolSettings.xml whose Commands/Command element has
        Name="<ToolCommandName>", EntryPoint="<ToolPackageId>.dll" and Runner="dotnet" (attributes matched by name,
        order-insensitive), as emitted by the SDK GenerateToolsSettingsFile task.
    When -ExpectedPackageId is given (an array, or one comma- or whitespace-separated string), exactly one package
    per id must exist and no other package may be present.
    The package id is read from the archive's .nuspec, not parsed from the file name.
    Every problem is reported (GitHub Actions ::error:: annotations); the script exits 1 if there was any.

.EXAMPLE
    pwsh scripts/verify-packages.ps1 -PackagesDirectory ./packages -ExpectedPackageId OpaNet,OpaNet.Cli
#>
[CmdletBinding()]
param(
    [string] $PackagesDirectory = './packages',
    [string[]] $ExpectedPackageId = @(),
    [string] $TargetFramework = 'net10.0',
    [string] $ToolPackageId = 'OpaNet.Cli',
    [string] $ToolCommandName = 'opanet'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$script:Failures = [System.Collections.Generic.List[string]]::new()

# `pwsh -File` passes `-ExpectedPackageId a,b` as one string; accept comma- or whitespace-separated ids either way.
$ExpectedPackageId = @($ExpectedPackageId | ForEach-Object { $_ -split '[,\s]+' } | Where-Object { $_ })

function Add-Failure([string] $Message) {
    $script:Failures.Add($Message)
    Write-Host "::error::$Message"
}

function Read-EntryText([System.IO.Compression.ZipArchiveEntry] $Entry) {
    $reader = [System.IO.StreamReader]::new($Entry.Open())
    try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
}

function Get-PackageId([System.IO.Compression.ZipArchive] $Archive, [string] $FileName) {
    $nuspec = @($Archive.Entries | Where-Object { $_.FullName -notmatch '/' -and $_.FullName -like '*.nuspec' })
    if ($nuspec.Count -ne 1) {
        Add-Failure "$FileName has $($nuspec.Count) root .nuspec entries; expected 1"
        return $null
    }

    [xml] $xml = Read-EntryText $nuspec[0]
    $id = $xml.SelectSingleNode("/*[local-name()='package']/*[local-name()='metadata']/*[local-name()='id']")
    if ($null -eq $id -or [string]::IsNullOrWhiteSpace($id.InnerText)) {
        Add-Failure "$FileName has no package id in its .nuspec"
        return $null
    }

    return $id.InnerText.Trim()
}

function Test-ToolSettings([System.IO.Compression.ZipArchive] $Archive, [string] $FileName, [string] $ToolDirectory) {
    $settingsPath = "$ToolDirectory/DotnetToolSettings.xml"
    $settings = $Archive.GetEntry($settingsPath)
    if ($null -eq $settings) {
        Add-Failure "$FileName is missing $settingsPath"
        return
    }

    [xml] $xml = Read-EntryText $settings
    $commands = @($xml.SelectNodes("/*/*[local-name()='Commands']/*[local-name()='Command']"))
    if ($commands.Count -ne 1) {
        Add-Failure "$FileName ${settingsPath}: expected exactly one Commands/Command element, found $($commands.Count)"
        return
    }

    $expected = [ordered]@{ Name = $ToolCommandName; EntryPoint = "$ToolPackageId.dll"; Runner = 'dotnet' }
    $ok = $true
    foreach ($attribute in $expected.Keys) {
        $actual = $commands[0].GetAttribute($attribute)
        if ($actual -cne $expected[$attribute]) {
            Add-Failure "$FileName ${settingsPath}: Command $attribute is '$actual'; expected '$($expected[$attribute])'"
            $ok = $false
        }
    }

    if ($ok) {
        Write-Host "ok   $FileName ${settingsPath}: Command Name=`"$ToolCommandName`" EntryPoint=`"$ToolPackageId.dll`" Runner=`"dotnet`""
    }
}

if (-not (Test-Path -LiteralPath $PackagesDirectory -PathType Container)) {
    Write-Host "::error::Packages directory '$PackagesDirectory' does not exist"
    exit 1
}

$packages = @(Get-ChildItem -LiteralPath $PackagesDirectory -Filter '*.nupkg' -File |
    Where-Object { $_.Name -notlike '*.symbols.nupkg' } |
    Sort-Object Name)
if ($packages.Count -eq 0) {
    Add-Failure "No .nupkg found in '$PackagesDirectory'"
}

$found = [System.Collections.Generic.Dictionary[string, System.Collections.Generic.List[string]]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($package in $packages) {
    $archive = [System.IO.Compression.ZipFile]::OpenRead($package.FullName)
    try {
        $id = Get-PackageId $archive $package.Name
        if ($null -eq $id) {
            continue
        }

        if (-not $found.ContainsKey($id)) {
            $found[$id] = [System.Collections.Generic.List[string]]::new()
        }

        $found[$id].Add($package.Name)
        $entries = [System.Collections.Generic.HashSet[string]]::new([string[]] @($archive.Entries | ForEach-Object FullName), [System.StringComparer]::Ordinal)

        if ($id -eq $ToolPackageId) {
            $toolDirectory = "tools/$TargetFramework/any"
            $assembly = "$toolDirectory/$ToolPackageId.dll"
            if ($entries.Contains($assembly)) {
                Write-Host "ok   $($package.Name): $assembly"
            }
            else {
                Add-Failure "$($package.Name) (tool $id) is missing $assembly"
            }

            Test-ToolSettings $archive $package.Name $toolDirectory
        }
        else {
            $assembly = "lib/$TargetFramework/$id.dll"
            if ($entries.Contains($assembly)) {
                Write-Host "ok   $($package.Name): $assembly"
            }
            else {
                Add-Failure "$($package.Name) (library $id) is missing $assembly"
            }
        }
    }
    finally {
        $archive.Dispose()
    }
}

if ($ExpectedPackageId.Count -gt 0) {
    $expectedSet = [System.Collections.Generic.HashSet[string]]::new([string[]] $ExpectedPackageId, [System.StringComparer]::OrdinalIgnoreCase)
    foreach ($id in $ExpectedPackageId) {
        if (-not $found.ContainsKey($id)) {
            Add-Failure "No package for expected id '$id' in '$PackagesDirectory'"
        }
        elseif ($found[$id].Count -ne 1) {
            Add-Failure "Expected one package for '$id'; found $($found[$id].Count): $($found[$id] -join ', ')"
        }
    }

    foreach ($id in $found.Keys) {
        if (-not $expectedSet.Contains($id)) {
            Add-Failure "Unexpected package '$id' ($($found[$id] -join ', ')) in '$PackagesDirectory'"
        }
    }

    Write-Host "Packages: $($packages.Count) found, $($ExpectedPackageId.Count) expected"
}

if ($script:Failures.Count -gt 0) {
    Write-Host "verify-packages: $($script:Failures.Count) problem(s)"
    exit 1
}

Write-Host "verify-packages: $($packages.Count) package(s) verified"
exit 0
