[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$shared = Join-Path (Split-Path -Parent $root) 'WheelSetup'
$build = Join-Path $root 'build'
New-Item -ItemType Directory -Path $build -Force | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$catalog = Join-Path $root 'WheelPayload.tsv'
if ((Get-FileHash -LiteralPath $catalog).Hash -ne '0901C2EDA2C10265BDB1F8BC3CF7CA42143399FC98B8CC524E8ACC42D14C2978') {
    throw 'Uninstaller file catalog differs from the verified 1.6.1 release files.'
}
$manifest = Join-Path $build 'uninstall.manifest'
$xml = [IO.File]::ReadAllText((Join-Path $shared 'setup.manifest')).Replace('WheelTuning.Setup','WheelTuning.Uninstall')
$xml = $xml.Replace('</windowsSettings>','<longPathAware xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">true</longPathAware></windowsSettings>')
[IO.File]::WriteAllText($manifest,$xml)
$exe = Join-Path $build 'Wheel-Tuning-1.6.1-Uninstall.exe'
$argsCsc = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/langversion:5', '/utf8output',
    '/warnaserror+', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.IO.Compression.dll',
    '/r:System.IO.Compression.FileSystem.dll', "/out:$exe", "/win32manifest:$manifest",
    "/win32icon:$shared/wheel.ico", "/resource:$catalog,WheelPayload.tsv")
$sources = @((Join-Path $shared 'SteamGame.cs'), (Join-Path $shared 'InstallCore.cs'), (Join-Path $shared 'Dependencies.cs'))
$sources += Get-ChildItem -LiteralPath $root -File -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName }
& $compiler @argsCsc @sources
if ($LASTEXITCODE -ne 0) { throw 'Uninstaller compilation failed.' }
Get-Item -LiteralPath $exe | Select-Object FullName,Length
