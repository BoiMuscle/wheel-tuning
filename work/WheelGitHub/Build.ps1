[CmdletBinding()]
param([string]$ApprovedUpdater)
$ErrorActionPreference = 'Stop'
$root=$PSScriptRoot
$shared=Join-Path (Split-Path -Parent $root) 'WheelSetup'
if (!(Test-Path -LiteralPath (Join-Path $shared 'SteamGame.cs'))) { $shared=Join-Path (Split-Path -Parent $root) 'work\WheelSetup' }
$build=(New-Item -Path (Join-Path $root 'build') -ItemType Directory -Force).FullName
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$anchor=Join-Path $root 'release-public.xml'
if (!(Test-Path -LiteralPath $anchor)) { throw 'Missing release-public.xml. Provision a key on the publisher PC first.' }
$updater=Join-Path $build 'Wheel-Tuning-Update.exe'
foreach ($tool in 'Update','Publish') {
    if ($tool -eq 'Update' -and $ApprovedUpdater) {
        $pin=([IO.File]::ReadAllText((Join-Path $root 'updater.sha256'))).Trim()
        if ((Get-FileHash -LiteralPath $ApprovedUpdater -Algorithm SHA256).Hash -ne $pin) { throw 'Unexpected bootstrap updater.' }
        if ((Resolve-Path -LiteralPath $ApprovedUpdater).Path -ne $updater) {
            Copy-Item -LiteralPath $ApprovedUpdater -Destination $updater -Force
        }
        continue
    }
    $dest=Join-Path $build "Wheel-Tuning-$tool.exe"
    $manifest=Join-Path $build "$tool.manifest"
    $base=[IO.File]::ReadAllText((Join-Path $shared 'setup.manifest'))
    [IO.File]::WriteAllText($manifest, $base.Replace('WheelTuning.Setup',"WheelTuning.$tool").Replace('1.7.0.0','1.0.0.0'))
    $options=@('/nologo','/langversion:5','/target:winexe','/platform:x64','/optimize+','/warnaserror+','/utf8output',
        '/r:System.IO.Compression.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll',
        "/out:$dest","/resource:$anchor,release-public.xml","/win32manifest:$manifest","/win32icon:$shared\wheel.ico")
    if ($tool -eq 'Publish') { $options+='/define:PUBLISHER'; $options+="/resource:$updater,Wheel-Tuning-Update.exe" }
    $files=@("$root\Channel.cs","$root\Transport.cs","$root\Window.cs","$shared\SteamGame.cs")
    & $compiler @options @files
    if ($LASTEXITCODE) { throw "$tool compilation failed." }
    Get-FileHash -LiteralPath $dest -Algorithm SHA256
}
