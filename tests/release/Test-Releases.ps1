#Requires -Version 7.2
# Run with pwsh from any working directory. No credentials or network required.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = [IO.Path]::GetFullPath("$PSScriptRoot/../..")
$null = & "$root/.github/scripts/Verify-Channel.ps1"
$temp = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath([IO.Path]::GetTempPath()))
$name = 'wheel-release-test-' + [Guid]::NewGuid().ToString('N')
$fixture = Join-Path $temp $name
$null = New-Item -ItemType Directory -Path $fixture
try {
    $null = New-Item -ItemType Directory -Path "$fixture/.github/scripts" -Force
    foreach ($path in 'release-public.xml','updater.sha256','scripts/Verify-Channel.ps1',
        'scripts/Publish-Release.ps1','scripts/Publish-Development.ps1',
        'scripts/New-PlayerInstaller.ps1','scripts/PlayerInstaller.template.cmd') {
        [IO.File]::Copy("$root/.github/$path","$fixture/.github/$path")
    }
    $null = New-Item -ItemType Directory -Path "$fixture/channel"
    foreach ($file in 'HEAD.txt','Wheel-Tuning-Latest.zip','Wheel-Tuning-Update.exe') {
        [IO.File]::Copy("$root/channel/$file","$fixture/channel/$file")
    }
    # Each child process changes only its own environment and mocks the CLI.
    foreach ($suite in 'Malformed','Stable','Development') {
        & pwsh -NoLogo -NoProfile -NonInteractive -File "$PSScriptRoot/$suite.ps1" -Fixture $fixture
        if ($LASTEXITCODE) { throw "$suite release tests failed." }
    }
} finally {
    $dir = [IO.DirectoryInfo]::new($fixture)
    if ($dir.Exists -and $dir.Parent.FullName -ceq $temp -and $dir.Name -ceq $name -and
        !($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        $dir.Delete($true)
    }
}
