# Exercise the release asset as Windows PowerShell will interpret it. The
# transport and final process launch are replaced with disposable fixtures.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$scratch=Join-Path ([IO.Path]::GetTempPath()) ('wheel-launcher-'+[guid]::NewGuid().ToString('N'))
$oldLocal=$env:LOCALAPPDATA
try {
    [void][IO.Directory]::CreateDirectory($scratch)
    $env:LOCALAPPDATA=$scratch
    $bytes=[Text.Encoding]::ASCII.GetBytes('updater fixture')
    $sha=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
    $cmd=Join-Path $scratch 'Install-Wheel-Tuning.cmd'
    & "$PSScriptRoot/New-PlayerInstaller.ps1" -Repository 'example/wheels' -Tag 'v1.4.0' -UpdaterHash $sha -Output $cmd
    $text=[IO.File]::ReadAllText($cmd)
    $marker='# WHEEL_'+'POWERSHELL'
    $body=$text.Substring($text.IndexOf($marker)+$marker.Length)
    if($text.Contains('@@') -or $text -match '(?<!\r)\n' -or $text.IndexOf($marker) -ne $text.LastIndexOf($marker)){throw 'Invalid batch wrapper.'}
    $fixtureCode=@'
function Invoke-WebRequest([switch]$UseBasicParsing,$TimeoutSec,$Uri,$OutFile) {
    if($Uri -ne 'https://github.com/example/wheels/releases/download/v1.4.0/Wheel-Tuning-Update.exe'){throw 'wrong bootstrap URL'}
    [IO.File]::WriteAllBytes($OutFile,[Text.Encoding]::ASCII.GetBytes($env:WHEEL_QA_CONTENT))
}
function Start-Process($FilePath,$ArgumentList) {
    if(($ArgumentList -join ' ') -cne '--repo example/wheels --install-latest'){throw 'wrong update arguments'}
    [IO.File]::WriteAllText((Join-Path $env:LOCALAPPDATA 'launch-ok'),[IO.File]::ReadAllText($FilePath))
}
'@
    $ps=Join-Path $scratch 'exercise.ps1'
    [IO.File]::WriteAllText($ps,$fixtureCode+"`r`n"+$body)
    $env:WHEEL_QA_CONTENT='updater fixture'
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $ps
    $markerFile=Join-Path $scratch 'launch-ok'
    if($LASTEXITCODE -ne 0 -or [IO.File]::ReadAllText($markerFile) -ne 'updater fixture'){throw 'First launch failed.'}
    [IO.File]::Delete($markerFile)
    $env:WHEEL_QA_CONTENT='corrupt second download'
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $ps
    if($LASTEXITCODE -ne 0 -or ![IO.File]::Exists($markerFile)){throw 'Cached launch failed.'}
    [IO.File]::Delete($markerFile)
    [IO.File]::WriteAllText((Join-Path $scratch "Wheel Tuning/launcher/$sha/Wheel-Tuning-Update.exe"),'modified')
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $ps
    if($LASTEXITCODE -eq 0 -or [IO.File]::Exists($markerFile)){throw 'A corrupt updater was accepted.'}
    $global:LASTEXITCODE=0 # The fixture above must exit nonzero.
    Write-Output 'Verified generated launcher, cached launch and rejection of altered downloads.'
} finally {
    $env:LOCALAPPDATA=$oldLocal
    Remove-Item Env:WHEEL_QA_CONTENT -ErrorAction SilentlyContinue
    if([IO.Directory]::Exists($scratch) -and [IO.Path]::GetDirectoryName($scratch) -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())){[IO.Directory]::Delete($scratch,$true)}
}
