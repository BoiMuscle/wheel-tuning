[CmdletBinding()]
param([Parameter(Mandatory=$true)] [string]$Outputs, [Parameter(Mandatory=$true)] [string]$Channel)
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$output=(Resolve-Path -LiteralPath $Outputs).Path
$target=(Resolve-Path -LiteralPath $Channel).Path
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe=Join-Path $root 'build\Stage.exe'
$update=Join-Path $root 'build\Wheel-Tuning-Update.exe'
& $compiler /nologo /langversion:5 /target:exe /platform:x64 /define:PUBLISHER /r:System.IO.Compression.dll "/out:$exe" "/resource:$root\release-public.xml,release-public.xml" "/resource:$update,Wheel-Tuning-Update.exe" "$root\Stage.cs" "$root\Channel.cs" "$root\Transport.cs"
if ($LASTEXITCODE) { throw 'Local publishing helper failed to build.' }
& $exe $output $target
if ($LASTEXITCODE) { throw 'Failed to stage the release.' }
