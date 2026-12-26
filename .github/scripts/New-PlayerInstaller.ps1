[CmdletBinding()]
param([string]$Repository,
      [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$UpdaterHash,
      [Parameter(Mandatory)][string]$Output,
      [string]$Tag,
      [switch]$AskOnFirstUse)
$ErrorActionPreference='Stop'
if ($AskOnFirstUse -and $Repository) {throw 'Specify a repository or AskOnFirstUse.'}
if (!$AskOnFirstUse -and ($Repository -notmatch '^[A-Za-z0-9-]+/[A-Za-z0-9_.-]+$' -or $Repository.Contains('..'))) { throw 'Expected GitHub owner/repository.' }
if (!$Tag) { $Tag='v'+(Get-Content -LiteralPath (Join-Path $PSScriptRoot '../../channel/HEAD.txt'))[1] }
if ($Tag -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$') { throw 'Invalid bootstrap tag.' }
$template=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'PlayerInstaller.template.cmd'))
$script=$template.Replace('@@REPO@@',[string]$Repository).Replace('@@TAG@@',$Tag).Replace('@@HASH@@',$UpdaterHash.ToUpperInvariant())
[IO.File]::WriteAllText([IO.Path]::GetFullPath($Output),($script -replace '\r?\n',"`r`n"),[Text.Encoding]::ASCII)
