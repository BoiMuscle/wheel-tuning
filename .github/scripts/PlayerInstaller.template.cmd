@echo off
setlocal
set "WHEEL_TUNING_LAUNCHER=%~f0"
powershell.exe -NoLogo -NoProfile -Command "$s=[IO.File]::ReadAllText($env:WHEEL_TUNING_LAUNCHER); $m='# WHEEL_'+'POWERSHELL'; & ([ScriptBlock]::Create($s.Substring($s.IndexOf($m)+$m.Length)))"
if errorlevel 1 (
  echo.
  pause
  exit /b 1
)
exit /b 0
# WHEEL_POWERSHELL
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
$repo='@@REPO@@'
$bootstrapTag='@@TAG@@'
$pin='@@HASH@@'
$candidate=$null
try {
    [Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
    $cache=Join-Path $env:LOCALAPPDATA ('Wheel Tuning\launcher\'+$pin)
    [void][IO.Directory]::CreateDirectory($cache)
    $location=Join-Path $cache 'repository.txt'
    if (!$repo) {
        if ([IO.File]::Exists($location)) { $repo=[IO.File]::ReadAllText($location).Trim() }
        if (!$repo) { $repo=(Read-Host 'Wheel Tuning GitHub repository URL or owner/name').Trim() }
        $repo=$repo -replace '^https://github\.com/','' -replace '/$','' -replace '\.git$',''
        if($repo -notmatch '^[a-zA-Z0-9-]+/[a-zA-Z0-9_.-]+$' -or $repo.Contains('..')) {throw 'Expected a GitHub repository URL or owner/name.'}
    }
    $file=Join-Path $cache 'Wheel-Tuning-Update.exe'
    $private=$false
    $privateHint=Join-Path $cache ('private-'+$repo.Replace('/','_'))
    if (!(Test-Path -LiteralPath $file -PathType Leaf) -or (Get-FileHash -LiteralPath $file).Hash -ne $pin) {
        $candidate=Join-Path $cache ([Guid]::NewGuid().ToString('N')+'.download')
        $asset='Wheel-Tuning-Update.exe'
        try {
            [void](Invoke-WebRequest -UseBasicParsing -TimeoutSec 45 -Uri "https://github.com/$repo/releases/download/$bootstrapTag/$asset" -OutFile $candidate)
        } catch {
            $gh=Get-Command gh.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
            if (!$gh) { throw 'Could not download the updater. For a private repository, install GitHub CLI and sign in with gh auth login.' }
            & $gh.Source release download $bootstrapTag --repo $repo --pattern $asset --output $candidate --clobber
            if ($LASTEXITCODE -ne 0) { throw 'GitHub could not provide this release. Check your repository access and network.' }
            $private=$true
        }
        if (!(Test-Path -LiteralPath $candidate) -or (Get-FileHash -LiteralPath $candidate).Hash -ne $pin) { throw 'The downloaded updater failed verification. Download the install script from the official release page again.' }
        [IO.File]::Copy($candidate,$file,$true)
        if ($private) {[IO.File]::WriteAllText($privateHint,'1')}
    }
    if ((Get-FileHash -LiteralPath $file).Hash -ne $pin) {throw 'The updater could not be verified.'}
    [IO.File]::WriteAllText($location,$repo)
    $options=@('--repo',$repo,'--install-latest')
    if ($private -or (Test-Path -LiteralPath $privateHint)) { $options+='--private' }
    Start-Process -FilePath $file -ArgumentList $options
} catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
} finally {
    if ($candidate -and [IO.File]::Exists($candidate)) { [IO.File]::Delete($candidate) }
}
