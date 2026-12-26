#Requires -Version 7.2
[CmdletBinding()]
param([string]$DotNet='dotnet')
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath("$PSScriptRoot/../..")
. "$root/tools/SourceRecord.ps1"
$scratch=Join-Path ([IO.Path]::GetTempPath()) ('wci-'+[Guid]::NewGuid().ToString('N').Substring(0,10))
$stage=Join-Path $scratch 'release'
[void][IO.Directory]::CreateDirectory($scratch)
try {
    $verified=& "$PSScriptRoot/Verify-Channel.ps1" -Stage $stage
    if($env:WHEEL_BASE_COMMIT) {
        if($env:WHEEL_BASE_COMMIT -notmatch '^[0-9a-f]{40}$'){throw 'Invalid PR base commit.'}
        $previous=@(git -C $root ls-tree --name-only $env:WHEEL_BASE_COMMIT -- channel/HEAD.txt)
        if($LASTEXITCODE){throw 'Missing PR base commit.'}
        if($previous.Count){
            $manifest=git -C $root show ($env:WHEEL_BASE_COMMIT+':channel/HEAD.txt')
            if($LASTEXITCODE){throw 'Cannot read the signed candidate on master.'}
            $old=[version]$manifest[1]
            $new=[version]$verified.Version
            if($new -lt $old){throw 'This candidate would roll back the stable version.'}
            if($old -eq $new){
                git -C $root diff --quiet $env:WHEEL_BASE_COMMIT HEAD -- channel/
                if($LASTEXITCODE){throw 'Changed release bytes require a newer version.'}
            }
        }
    }
    $setup=Join-Path $stage "Wheel-Tuning-$($verified.Version)-Setup.exe"
    $uninstall=Join-Path $stage "Wheel-Tuning-$($verified.Version)-Uninstall.exe"
    $script:package=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($setup))
    $stream=$script:package.GetManifestResourceStream('WheelTuning.dll')
    if (!$stream) { throw 'Mod missing from verified installer.' }
    try { $buffer=[IO.MemoryStream]::new(); $stream.CopyTo($buffer); Test-SourceRecord $root $verified.Version $buffer.ToArray() }
    finally { $stream.Dispose(); if($buffer){$buffer.Dispose()} }
    & $DotNet run --project "$root/work/WheelTests" -c Release
    if ($LASTEXITCODE) { throw 'Game logic and traction regression failed.' }
    & $DotNet run --project "$root/work/WheelProxyHost" -c Release -- --selftest
    if ($LASTEXITCODE) { throw 'Two-process co-op test failed.' }
    & "$root/work/WheelSetup/TestSetup.ps1" -Exe $setup
    & "$root/work/WheelUninstall/TestUninstall.ps1" -Exe $uninstall -Setup $setup
    & "$root/work/WheelUninstall/TestUninstall.ps1" -Exe $uninstall -Setup $setup -LongOnly -LegacyHost
    & "$root/work/WheelGitHub/Build.ps1" | Out-Host
    & "$root/work/WheelGitHub/Test-Channel.ps1" -Outputs $stage
    & "$PSScriptRoot/Test-PlayerInstaller.ps1"
    & "$root/tests/release/Test-Releases.ps1"
    Write-Output "Verified source record, game logic, co-op, setup and removal for $($verified.Tag)."
} finally {
    # This exact unique directory was created by this invocation.
    if ([IO.Directory]::Exists($scratch) -and [IO.Path]::GetDirectoryName($scratch) -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())) {
        [IO.Directory]::Delete($scratch,$true)
    }
}
