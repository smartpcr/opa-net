# -----------------------------------------------------------------------
# <copyright file="e2e-opt-in.Tests.ps1" company="Microsoft Corp.">
#     Copyright (c) Microsoft Corp. All rights reserved.
# </copyright>
# -----------------------------------------------------------------------

# Regression test for tests/OpaNet.E2E.Tests/E2EOptIn.targets (Pester 5; story harness:IMPLEMENT-E2E-USING- Stage 5.7,
# D-28 (1), (8) (d)). A one-test MSTest canary under TestDrive: imports exactly the target OpaNet.E2E.Tests uses, so the
# opt-in is proved without starting OpaNet.E2E.Tests. The canary restores only from the NuGet global packages folder
# that `dotnet restore OpaNet.sln` filled, so a missing package fails the test instead of reaching the network.
#   pwsh -c "Invoke-Pester scripts/tests/e2e-opt-in.Tests.ps1 -Output Detailed"
# CI runs this file on the Release/ubuntu leg of build.yml, beside finalize-closing-pr.Tests.ps1.

BeforeAll {
    $script:RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..' '..')).Path
    $script:Targets = Join-Path $script:RepoRoot 'tests' 'OpaNet.E2E.Tests' 'E2EOptIn.targets'
    $script:Utf8 = [System.Text.UTF8Encoding]::new($false)
    $script:TrxNamespace = @{ t = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }

    function Write-Text([string] $Path, [string] $Text) {
        [void] (New-Item -ItemType Directory -Path (Split-Path -Parent $Path) -Force)
        [System.IO.File]::WriteAllText($Path, $Text, $script:Utf8)
    }

    # Runs dotnet with the canary's directory as working directory; OpaNetRunE2E never comes from the environment
    # (D-28 (8) (c)): the child's environment drops it, so a variable set on the runner cannot turn the default run
    # into an opted-in one.
    function Invoke-Dotnet([string[]] $Arguments) {
        $info = [System.Diagnostics.ProcessStartInfo]::new('dotnet')
        foreach ($argument in $Arguments) { $info.ArgumentList.Add($argument) }
        foreach ($key in @($info.Environment.Keys | Where-Object { $_ -ieq 'OpaNetRunE2E' })) { [void] $info.Environment.Remove($key) }
        $info.WorkingDirectory = $script:Canary
        $info.RedirectStandardOutput = $true
        $info.RedirectStandardError = $true
        $info.UseShellExecute = $false
        $process = [System.Diagnostics.Process]::Start($info)
        $stderr = $process.StandardError.ReadToEndAsync()
        $stdout = $process.StandardOutput.ReadToEnd()
        $process.WaitForExit()
        return [pscustomobject]@{ ExitCode = $process.ExitCode; Output = $stdout + $stderr.Result; Command = "dotnet $($Arguments -join ' ')" }
    }

    function Get-TrxFiles([string] $Directory) {
        if (-not (Test-Path -LiteralPath $Directory)) { return , @() }
        return , @(Get-ChildItem -LiteralPath $Directory -Filter '*.trx' -File -Recurse)
    }

    $packages = [xml] (Get-Content -LiteralPath (Join-Path $script:RepoRoot 'Directory.Packages.props') -Raw)
    $script:Versions = @{}
    foreach ($id in 'Microsoft.NET.Test.Sdk', 'MSTest.TestAdapter', 'MSTest.TestFramework') {
        $entry = @($packages.SelectNodes("//PackageVersion[@Include='$id']"))
        if ($entry.Count -ne 1) { throw "Directory.Packages.props has $($entry.Count) PackageVersion entries for $id, expected one." }
        $script:Versions[$id] = $entry[0].GetAttribute('Version')
    }

    $locals = @(& dotnet nuget locals global-packages --list 2>&1 | ForEach-Object { "$_" })
    $match = $locals | ForEach-Object { [regex]::Match($_, '^\s*global-packages:\s*(?<path>.+?)\s*$') } | Where-Object Success | Select-Object -First 1
    if ($null -eq $match) { throw "'dotnet nuget locals global-packages --list' printed no folder: $($locals -join "`n")" }
    $script:GlobalPackages = $match.Groups['path'].Value

    # Empty Directory.Build.* and Directory.Packages.props stop MSBuild from importing any file above TestDrive:.
    $root = (Resolve-Path 'TestDrive:\').ProviderPath
    foreach ($name in 'Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props') {
        Write-Text (Join-Path $root $name) "<Project />`n"
    }

    $script:Canary = Join-Path $root 'OptInCanary'
    Write-Text (Join-Path $script:Canary 'OptInCanary.csproj') @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <IsTestProject>true</IsTestProject>
    <IsPackable>false</IsPackable>
    <ImplicitUsings>disable</ImplicitUsings>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="$($script:Versions['Microsoft.NET.Test.Sdk'])" />
    <PackageReference Include="MSTest.TestAdapter" Version="$($script:Versions['MSTest.TestAdapter'])" />
    <PackageReference Include="MSTest.TestFramework" Version="$($script:Versions['MSTest.TestFramework'])" />
  </ItemGroup>
  <Import Project="$([System.Security.SecurityElement]::Escape($script:Targets))" />
</Project>
"@
    Write-Text (Join-Path $script:Canary 'CanaryTests.cs') @'
namespace OptInCanary
{
    using Microsoft.VisualStudio.TestTools.UnitTesting;

    [TestClass]
    public sealed class CanaryTests
    {
        [TestMethod]
        public void Runs() => Assert.IsTrue(true);
    }
}
'@

    $restore = Invoke-Dotnet @('restore', 'OptInCanary.csproj', '--source', $script:GlobalPackages, '-nodeReuse:false')
    if ($restore.ExitCode -ne 0) { throw "$($restore.Command) exited $($restore.ExitCode):`n$($restore.Output)" }
    $build = Invoke-Dotnet @('build', 'OptInCanary.csproj', '--no-restore', '-nodeReuse:false')
    if ($build.ExitCode -ne 0) { throw "$($build.Command) exited $($build.ExitCode):`n$($build.Output)" }
}

Describe 'E2EOptIn.targets: OpaNet.E2E.Tests runs only when opted in (D-28 (1))' {
    It 'skips the built canary by default: exit 0, the skip message and no TRX' {
        $results = Join-Path $script:Canary 'results-default'

        $run = Invoke-Dotnet @('test', 'OptInCanary.csproj', '--no-build', '--logger', 'trx', '--results-directory', $results, '-nodeReuse:false')

        $run.ExitCode | Should -Be 0 -Because $run.Output
        $run.Output | Should -Match ([regex]::Escape('OptInCanary skipped: pass -p:OpaNetRunE2E=true to run it'))
        (Get-TrxFiles $results).Count | Should -Be 0 -Because $run.Output
    }

    It 'runs the built canary with -p:OpaNetRunE2E=true: exit 0 and one TRX with total 1, passed 1, failed 0' {
        $results = Join-Path $script:Canary 'results-opt-in'

        $run = Invoke-Dotnet @('test', 'OptInCanary.csproj', '--no-build', '-p:OpaNetRunE2E=true', '--logger', 'trx', '--results-directory', $results, '-nodeReuse:false')

        $run.ExitCode | Should -Be 0 -Because $run.Output
        $run.Output | Should -Not -Match 'skipped: pass -p:OpaNetRunE2E=true'
        $trx = Get-TrxFiles $results
        $trx.Count | Should -Be 1 -Because $run.Output
        $counters = (Select-Xml -Xml ([xml] (Get-Content -LiteralPath $trx[0].FullName -Raw)) -XPath '//t:ResultSummary/t:Counters' -Namespace $script:TrxNamespace).Node
        [int] $counters.GetAttribute('total') | Should -Be 1
        [int] $counters.GetAttribute('passed') | Should -Be 1
        [int] $counters.GetAttribute('failed') | Should -Be 0
    }
}
