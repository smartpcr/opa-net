# -----------------------------------------------------------------------
# <copyright file="DeterministicArchive.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------
#
# Shared helpers for scripts/vendor-opa.ps1 and scripts/regen-goldens.ps1.
# Dot-source this file; it defines functions only and has no side effects.
#
# Archives are byte-for-byte reproducible for a given PowerShell/.NET runtime:
#   - entries are regular files only, sorted by ordinal name,
#   - ustar format (no pax headers carrying atime/ctime),
#   - fixed mtime 2000-01-01T00:00:00Z, mode 0644, uid/gid 0, empty user/group names,
#   - gzip header mtime 0 and OS byte 255 ("unknown") so Windows and Linux agree.
# Different zlib builds may still compress differently; SOURCE.txt and the golden
# sidecars therefore record hashes of the committed bytes, never of a rebuild.

Set-StrictMode -Version Latest

$script:DeterministicArchiveMTime = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)

function Get-Sha256Hex {
    [CmdletBinding()]
    param([Parameter(Mandatory)][AllowEmptyCollection()][byte[]] $Bytes)

    return [Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData($Bytes)).ToLowerInvariant()
}

function ConvertTo-ArchiveEntryName {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Name)

    $normalized = $Name.Replace('\', '/')
    while ($normalized.StartsWith('./', [StringComparison]::Ordinal)) {
        $normalized = $normalized.Substring(2)
    }

    if ([string]::IsNullOrEmpty($normalized) -or $normalized.StartsWith('/', [StringComparison]::Ordinal) -or
        ($normalized.Split('/') -contains '..')) {
        throw "Archive entry name '$Name' is empty, absolute or escapes the archive root."
    }

    return $normalized
}

function New-DeterministicTarGz {
    <#
    .SYNOPSIS
    Packs an in-memory map of entry name -> bytes into a reproducible .tar.gz byte array.
    #>
    [CmdletBinding()]
    [OutputType([byte[]])]
    param([Parameter(Mandatory)][System.Collections.IDictionary] $Entries)

    $names = [System.Collections.Generic.List[string]]::new()
    $byName = [System.Collections.Generic.Dictionary[string, byte[]]]::new([StringComparer]::Ordinal)
    foreach ($key in $Entries.Keys) {
        $name = ConvertTo-ArchiveEntryName -Name ([string]$key)
        if ($byName.ContainsKey($name)) {
            throw "Duplicate archive entry '$name'."
        }

        $byName[$name] = [byte[]]$Entries[$key]
        $names.Add($name)
    }

    $names.Sort([StringComparer]::Ordinal)

    $buffer = [System.IO.MemoryStream]::new()
    $gzip = [System.IO.Compression.GZipStream]::new($buffer, [System.IO.Compression.CompressionLevel]::SmallestSize, $true)
    $writer = [System.Formats.Tar.TarWriter]::new($gzip, [System.Formats.Tar.TarEntryFormat]::Ustar, $false)
    try {
        foreach ($name in $names) {
            $entry = [System.Formats.Tar.UstarTarEntry]::new([System.Formats.Tar.TarEntryType]::RegularFile, $name)
            $entry.ModificationTime = $script:DeterministicArchiveMTime
            $entry.Mode = [System.IO.UnixFileMode]'UserRead, UserWrite, GroupRead, OtherRead'
            $entry.Uid = 0
            $entry.Gid = 0
            $entry.UserName = ''
            $entry.GroupName = ''
            $entry.DataStream = [System.IO.MemoryStream]::new($byName[$name], $false)
            $writer.WriteEntry($entry)
        }
    }
    finally {
        $writer.Dispose()
        $gzip.Dispose()
    }

    $bytes = $buffer.ToArray()

    # RFC 1952: bytes 4-7 are MTIME (zero from .NET), byte 9 is OS. Pin OS to 255 (unknown).
    $bytes[9] = 255
    return , $bytes
}

function Read-TarGzEntries {
    <#
    .SYNOPSIS
    Reads a .tar.gz byte array into an ordinal-sorted map of entry name -> bytes (regular files only).
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][byte[]] $Bytes)

    $result = [System.Collections.Generic.SortedDictionary[string, byte[]]]::new([StringComparer]::Ordinal)
    $gzip = [System.IO.Compression.GZipStream]::new([System.IO.MemoryStream]::new($Bytes, $false), [System.IO.Compression.CompressionMode]::Decompress)
    $reader = [System.Formats.Tar.TarReader]::new($gzip, $false)
    try {
        while ($null -ne ($entry = $reader.GetNextEntry($true))) {
            if ($entry.EntryType -eq [System.Formats.Tar.TarEntryType]::Directory) {
                continue
            }

            if ($entry.EntryType -ne [System.Formats.Tar.TarEntryType]::RegularFile -and
                $entry.EntryType -ne [System.Formats.Tar.TarEntryType]::V7RegularFile) {
                throw "Unsupported archive entry type $($entry.EntryType) for '$($entry.Name)'."
            }

            $name = ConvertTo-ArchiveEntryName -Name $entry.Name
            if ($result.ContainsKey($name)) {
                throw "Duplicate archive entry '$name'."
            }

            $data = [System.IO.MemoryStream]::new()
            if ($null -ne $entry.DataStream) {
                $entry.DataStream.CopyTo($data)
            }

            $result[$name] = $data.ToArray()
        }
    }
    finally {
        $reader.Dispose()
        $gzip.Dispose()
    }

    return , $result
}

function Write-Utf8LfFile {
    <#
    .SYNOPSIS
    Writes text as UTF-8 without BOM and with LF line endings, so generated files hash the same on every OS.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $Path,
        [Parameter(Mandatory)][AllowEmptyString()][string] $Text)

    $parent = Split-Path -Parent $Path
    if ($parent -and -not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }

    $normalized = $Text.Replace("`r`n", "`n")
    [System.IO.File]::WriteAllBytes($Path, [System.Text.UTF8Encoding]::new($false).GetBytes($normalized))
}
