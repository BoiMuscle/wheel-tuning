<#
.SYNOPSIS
Runs the installer's compiled code against isolated fake game folders.
.EXAMPLE
.\TestSetup.ps1 -Exe C:\release\Wheel-Tuning-1.9.2-Setup.exe
.NOTES
Uses the Windows .NET Framework compiler. Does not run setup's entry point,
launch a game or prerequisite installer, or change the registry/Steam files.
#>
[CmdletBinding()]
param([Parameter(Mandatory = $true)][string] $Exe)
$ErrorActionPreference = 'Stop'
$package = (Get-Item -LiteralPath $Exe -ErrorAction Stop).FullName
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$tests = Join-Path $PSScriptRoot 'tests'
$out = New-Item -ItemType Directory -Force -Path (Join-Path $tests 'obj')
$harness = Join-Path $out.FullName 'SetupTests.exe'
$older = Join-Path $PSScriptRoot '..\..\outputs\Wheel-Tuning-1.3.0.zip'
$tireShop = Join-Path $PSScriptRoot '..\TireShop-0.8.4\TireShop.dll'
if (-not (Test-Path -LiteralPath $older -PathType Leaf)) {
    $older = Join-Path $out.FullName 'WheelTuning.dll'
    & $compiler /nologo /langversion:5 /platform:x64 /target:library "/out:$older" (Join-Path $tests 'LegacyFixture.cs')
    if ($LASTEXITCODE) { throw 'Failed to compile the legacy mod fixture.' }
}
if (-not (Test-Path -LiteralPath $tireShop -PathType Leaf)) { $tireShop = $harness }
& $compiler /nologo /langversion:5 /platform:x64 /target:exe /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/out:$harness" (Join-Path $tests 'SetupTests.cs')
if ($LASTEXITCODE) { throw 'Failed to compile the setup tests.' }
& $harness $package $older $tireShop
if ($LASTEXITCODE) { throw 'Setup tests failed.' }
