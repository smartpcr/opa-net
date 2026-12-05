# -----------------------------------------------------------------------
# <copyright file="verify-packages.Tests.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

# Regression tests for scripts/verify-packages.ps1 (Pester 5). Builds fake .nupkg archives in a temp dir; no network.
#   pwsh -c "Invoke-Pester scripts/tests/verify-packages.Tests.ps1 -Output Detailed"
# CI runs this file on the Release/ubuntu leg of build.yml, before the 'Verify packages' step.

BeforeAll {
    $script:VerifyScript = Join-Path $PSScriptRoot '..' 'verify-packages.ps1'
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem

    function New-Package {
        param([string] $Directory, [string] $Id, [hashtable] $Entries)

        $path = Join-Path $Directory "$Id.1.0.0.nupkg"
        $archive = [System.IO.Compression.ZipFile]::Open($path, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            $all = @{ "$Id.nuspec" = "<?xml version=`"1.0`"?><package xmlns=`"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd`"><metadata><id>$Id</id><version>1.0.0</version></metadata></package>" }
            foreach ($key in $Entries.Keys) { $all[$key] = $Entries[$key] }
            foreach ($key in $all.Keys) {
                $writer = [System.IO.StreamWriter]::new($archive.CreateEntry($key).Open())
                try { $writer.Write($all[$key]) } finally { $writer.Dispose() }
            }
        }
        finally {
            $archive.Dispose()
        }
    }

    function New-ToolSettings([string] $Attributes) {
        return "<?xml version=`"1.0`" encoding=`"utf-8`"?><DotNetCliTool Version=`"2`"><Commands><Command $Attributes /></Commands></DotNetCliTool>"
    }

    function New-GoodSet([string] $Directory) {
        New-Package $Directory 'OpaNet' @{ 'lib/net10.0/OpaNet.dll' = 'x' }
        New-Package $Directory 'OpaNet.Cli' @{
            'tools/net10.0/any/OpaNet.Cli.dll' = 'x'
            'tools/net10.0/any/DotnetToolSettings.xml' = (New-ToolSettings 'Runner="dotnet" EntryPoint="OpaNet.Cli.dll" Name="opanet"')
        }
    }

    function Invoke-Verify([string] $Directory, [string] $Expected = 'OpaNet,OpaNet.Cli') {
        $log = & pwsh -NoProfile -File $script:VerifyScript -PackagesDirectory $Directory -ExpectedPackageId $Expected 2>&1 | Out-String
        return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Log = $log }
    }
}

Describe 'verify-packages.ps1' {
    BeforeEach {
        $script:Dir = Join-Path ([System.IO.Path]::GetTempPath()) "opanet-verify-$([guid]::NewGuid().ToString('N'))"
        New-Item -ItemType Directory -Path $script:Dir | Out-Null
    }

    AfterEach {
        Remove-Item -LiteralPath $script:Dir -Recurse -Force -ErrorAction SilentlyContinue
    }

    It 'passes a library and a tool package whose Command attributes appear in any order' {
        New-GoodSet $script:Dir

        $result = Invoke-Verify $script:Dir

        $result.ExitCode | Should -Be 0 -Because $result.Log
        $result.Log | Should -Match 'lib/net10.0/OpaNet.dll'
        $result.Log | Should -Match 'tools/net10.0/any/OpaNet.Cli.dll'
    }

    It 'fails a library package with no assembly' {
        New-GoodSet $script:Dir
        New-Package $script:Dir 'OpaNet.Syntax' @{ 'readme.md' = 'no binaries' }

        $result = Invoke-Verify $script:Dir 'OpaNet,OpaNet.Cli,OpaNet.Syntax'

        $result.ExitCode | Should -Be 1
        $result.Log | Should -Match 'library OpaNet.Syntax\) is missing lib/net10.0/OpaNet.Syntax.dll'
    }

    It 'fails a tool package with no assembly' {
        New-Package $script:Dir 'OpaNet' @{ 'lib/net10.0/OpaNet.dll' = 'x' }
        New-Package $script:Dir 'OpaNet.Cli' @{ 'tools/net10.0/any/DotnetToolSettings.xml' = (New-ToolSettings 'Name="opanet" EntryPoint="OpaNet.Cli.dll" Runner="dotnet"') }

        $result = Invoke-Verify $script:Dir

        $result.ExitCode | Should -Be 1
        $result.Log | Should -Match 'is missing tools/net10.0/any/OpaNet.Cli.dll'
    }

    It 'fails a tool package whose command is <Case>' -TestCases @(
        @{ Case = 'named differently'; Attributes = 'Name="opa" EntryPoint="OpaNet.Cli.dll" Runner="dotnet"'; Message = "Command Name is 'opa'" }
        @{ Case = 'run by another runner'; Attributes = 'Name="opanet" EntryPoint="OpaNet.Cli.dll" Runner="executable"'; Message = "Command Runner is 'executable'" }
        @{ Case = 'pointing at another entry point'; Attributes = 'Name="opanet" EntryPoint="Other.dll" Runner="dotnet"'; Message = "Command EntryPoint is 'Other.dll'" }
    ) {
        param($Case, $Attributes, $Message)
        New-Package $script:Dir 'OpaNet' @{ 'lib/net10.0/OpaNet.dll' = 'x' }
        New-Package $script:Dir 'OpaNet.Cli' @{
            'tools/net10.0/any/OpaNet.Cli.dll' = 'x'
            'tools/net10.0/any/DotnetToolSettings.xml' = (New-ToolSettings $Attributes)
        }

        $result = Invoke-Verify $script:Dir

        $result.ExitCode | Should -Be 1
        $result.Log | Should -Match ([regex]::Escape($Message))
    }

    It 'fails when an expected package is missing or an unexpected one is present' {
        New-GoodSet $script:Dir
        New-Package $script:Dir 'Stray' @{ 'lib/net10.0/Stray.dll' = 'x' }

        $result = Invoke-Verify $script:Dir 'OpaNet,OpaNet.Cli,OpaNet.Bundles'

        $result.ExitCode | Should -Be 1
        $result.Log | Should -Match "No package for expected id 'OpaNet.Bundles'"
        $result.Log | Should -Match "Unexpected package 'Stray'"
    }

    It 'fails an empty packages directory' {
        $result = Invoke-Verify $script:Dir

        $result.ExitCode | Should -Be 1
        $result.Log | Should -Match 'No .nupkg found'
    }
}
