[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$setupRoot = $PSScriptRoot
$workspace = (Get-Item -LiteralPath $setupRoot).Parent.Parent.FullName
$build = Join-Path $setupRoot 'build'
$payload = Join-Path $setupRoot 'payload'
New-Item -ItemType Directory -Path $build -Force | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$release = Join-Path $workspace 'outputs/Wheel-Tuning-1.4.0.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($release)
try {
    $entry = $archive.GetEntry('Mods/WheelTuning.dll')
    if ($null -eq $entry) { throw 'The mod ZIP is missing its DLL.' }
    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,(Join-Path $build 'WheelTuning.dll'),$true)
} finally { $archive.Dispose() }
$modHash = (Get-FileHash -LiteralPath (Join-Path $build 'WheelTuning.dll')).Hash
if ($modHash -ne '5161A562E68942365853B4167E613A9AFC32F27E7E951C3A912C8582683C9727') {
    throw 'The release DLL differs from the tested 1.4.0 build.'
}
$installer = Join-Path $build 'Wheel-Tuning-1.4.0-Setup.exe'
$options = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/langversion:5', '/utf8output',
    '/warnaserror+', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.IO.Compression.dll',
    '/r:System.IO.Compression.FileSystem.dll', "/out:$installer", "/win32manifest:$setupRoot/setup.manifest",
    "/win32icon:$setupRoot/wheel.ico", "/resource:$build/WheelTuning.dll,WheelTuning.dll",
    "/resource:$payload/MelonLoader.x64.zip,MelonLoader.x64.zip",
    "/resource:$payload/dotnet-runtime-win-x64.zip,dotnet-runtime-win-x64.zip")
$modules = 'Setup.cs','Dependencies.cs','SteamGame.cs','InstallCore.cs' | ForEach-Object { Join-Path $setupRoot $_ }
& $compiler @options @modules
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
Get-Item -LiteralPath $installer | Select-Object FullName, Length
