<#
.SYNOPSIS
Tests the released setup and uninstaller in an isolated Windows fixture.
.EXAMPLE
.\TestUninstall.ps1 -Exe C:\package\Wheel-Tuning-1.6.0-Uninstall.exe -Setup C:\package\Wheel-Tuning-1.6.0-Setup.exe
.NOTES
Uses .NET Framework x64, a disposable NTFS directory, and a dummy TireShop
assembly. Neither program's UI nor the real game, Steam or any profile is used.
#>
[CmdletBinding()]
param(
    [string] $Exe = (Join-Path $PSScriptRoot '..\..\outputs\Wheel-Tuning-1.6.0-Uninstall.exe'),
    [string] $Setup = (Join-Path $PSScriptRoot '..\..\outputs\Wheel-Tuning-1.6.0-Setup.exe'),
    [switch] $LongOnly,
    [switch] $LegacyHost
)
$ErrorActionPreference = 'Stop'
$uninstallPackage = (Get-Item -LiteralPath $Exe).FullName
$setupPackage = (Get-Item -LiteralPath $Setup).FullName
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$tests = Join-Path $PSScriptRoot 'tests'
$out = (New-Item -ItemType Directory -Force -Path (Join-Path $tests 'obj')).FullName
$id = 'run-' + [Guid]::NewGuid().ToString('N').Substring(0,12)
# Keep the short side of the move usable by both the original setup and
# a legacy Framework host, even in a nested extracted source tree.
if ((Join-Path $out $id).Length -gt 99) { $out = (Get-Item -LiteralPath $PSScriptRoot).Parent.FullName }
$root = (New-Item -ItemType Directory -Path (Join-Path $out $id)).FullName
$junctions = @()
try {
    $harness = Join-Path $root 'UninstallTests.exe'
    $shop = Join-Path $root 'TireShop.dll'
    & $compiler /nologo /langversion:5 /platform:x64 /target:library "/out:$shop" (Join-Path $tests 'TireShopFixture.cs')
    if ($LASTEXITCODE) { throw 'Could not compile dummy TireShop assembly.' }
    & $compiler /nologo /langversion:5 /platform:x64 /target:exe /r:System.IO.Compression.dll "/out:$harness" (Join-Path $tests 'UninstallTests.cs')
    if ($LASTEXITCODE) { throw 'Could not compile uninstall tests.' }
    $outside = New-Item -ItemType Directory -Path (Join-Path $root 'sentinel')
    foreach ($path in @('linkMods\Mods', 'linkData\UserData\WheelTuning', 'linkLoader\MelonLoader')) {
        $link = Join-Path $root $path
        New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($link)) -Force | Out-Null
        New-Item -ItemType Junction -Path $link -Target $outside.FullName | Out-Null
        $junctions += $link
    }
    $suite = if ($LongOnly) { 'long' } else { 'all' }
    $mode = if ($LegacyHost) { 'legacy' } else { 'production' }
    & $harness $uninstallPackage $setupPackage $suite $mode
    if ($LASTEXITCODE) { throw 'Uninstall tests failed.' }
}
finally {
    # Verify the unique workspace fixture root, then remove junctions themselves
    # before recursive cleanup. All three targets are also inside that fixture.
    $resolved = (Resolve-Path -LiteralPath $root).ProviderPath
    if ([IO.Path]::GetDirectoryName($resolved) -ne $out -or [IO.Path]::GetFileName($resolved) -ne $id -or
        ([IO.File]::GetAttributes($resolved) -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Unexpected fixture root. Aborting cleanup.'
    }
    foreach ($link in $junctions) {
        if ([IO.Directory]::Exists($link) -and ([IO.File]::GetAttributes($link) -band [IO.FileAttributes]::ReparsePoint)) {
            [IO.Directory]::Delete($link, $false)
        }
    }
    [IO.Directory]::Delete($resolved, $true)
}
