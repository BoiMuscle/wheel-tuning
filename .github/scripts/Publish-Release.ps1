#Requires -Version 7.2
# Run by publish.yml after regression checks for the same commit.
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repo = $env:GITHUB_REPOSITORY
$commit = $env:GITHUB_SHA
if ($env:GITHUB_ACTIONS -cne 'true' -or $env:GITHUB_EVENT_NAME -cnotin 'push','workflow_dispatch' -or
    $env:DEFAULT_BRANCH -cne 'master' -or $env:GITHUB_REF -cne 'refs/heads/master' -or
    !$env:GH_TOKEN -or $repo -cnotmatch '^[a-zA-Z0-9_.-]+/[a-zA-Z0-9_.-]+$' -or
    $commit -cnotmatch '^[0-9a-f]{40}$') { throw 'Use the master release workflow.' }

$checkout = & git -C "$PSScriptRoot/../.." rev-parse HEAD
if ($LASTEXITCODE -ne 0 -or $checkout -cne $commit) { throw 'Wrong release checkout.' }
$base = "repos/$repo"

function Invoke-CheckedGh([string[]]$Command) {
    $output = & gh @Command
    if ($LASTEXITCODE -ne 0) { throw "GitHub CLI failed for $($Command[0]) with code $LASTEXITCODE." }
    return ($output -join "`n")
}

function Invoke-Api([string[]]$Options) {
    $json = Invoke-CheckedGh (@('api') + $Options)
    if ($json) { ConvertFrom-Json -InputObject $json }
}

function Find-Candidate {
    # The release list includes drafts for a caller with write access. Read
    # all pages, even when many more recent develop builds are present.
    $json = Invoke-CheckedGh @('api', '--paginate', '--slurp', "$base/releases?per_page=100")
    $pages = ConvertFrom-Json -InputObject $json -NoEnumerate
    $candidate = $null
    foreach ($page in $pages) {
        foreach ($release in $page) {
            if ($release.tag_name -ceq $tag) {
                if ($candidate -or $release.prerelease) { throw "Ambiguous or pre-release target $tag." }
                $candidate = $release
            }
            if ($release.draft -or $release.prerelease) { continue }
            if ($release.tag_name -cnotmatch '^v?([0-9]+\.[0-9]+\.[0-9]+)$') {
                throw 'Unrecognized stable tag. Cannot confirm release ordering.'
            }
            $existing = [version]$Matches[1]
            if ($existing -gt $version -or ($existing -eq $version -and $release.tag_name -cne $tag)) {
                throw "Refusing to roll back or duplicate stable release $existing."
            }
        }
    }
    return $candidate
}

function Assert-Tag([switch]$AllowMissing, [string]$ExpectedCommit = $commit) {
    $refs = @(Invoke-Api @("$base/git/matching-refs/tags/$tag") |
        Where-Object { $_.ref -ceq "refs/tags/$tag" })
    if (!$refs.Count -and $AllowMissing) { return }
    if ($refs.Count -ne 1 -or $refs[0].object.type -cne 'commit' -or
        $refs[0].object.sha -cne $ExpectedCommit) {
        throw "Missing or conflicting tag $tag."
    }
}

function Assert-AssetSet($Release, [switch]$AllowPartial) {
    $seen = @{}
    foreach ($asset in $Release.assets) {
        if ($asset.name -cnotin $assets.Keys -or $seen.ContainsKey($asset.name)) {
            throw "Unexpected or duplicate asset for $tag."
        }
        $seen[$asset.name] = $true
        if ($AllowPartial -and $Release.draft -and $asset.state -ceq 'starter' -and $asset.size -eq 0) {
            continue
        }
        $file = $assets[$asset.name]
        if ($asset.state -cne 'uploaded' -or $asset.size -ne $file.Size -or $asset.digest -ne $file.Digest) {
            throw "Refusing to replace a different asset $($asset.name)."
        }
    }
    if (!$AllowPartial -and $seen.Count -ne $assets.Count) { throw "Missing release assets for $tag." }
}

function Publish-Stable {
    $release = Find-Candidate
    if ($release -and !$release.draft) {
        Assert-Tag -ExpectedCommit $release.target_commitish
        Assert-AssetSet $release
        Write-Host "$tag is already published with identical assets. No changes."
        return
    }
    Assert-Tag -AllowMissing
    if (!$release) {
        $notes = "Download Install-Wheel-Tuning.cmd for automatic installation or use Wheel-Tuning-$version-Setup.exe for an offline install. Close over the hill first. Keep Wheel-Tuning-Update.exe to check for future updates."
        $release = Invoke-Api @('--method','POST',"$base/releases",
            '-f',"tag_name=$tag",'-f',"target_commitish=$commit",'-F','draft=true','-F','prerelease=false',
            '-f',"name=Wheel Tuning $version",'-f',"body=$notes")
    }
    if (!$release.draft -or $release.prerelease -or $release.tag_name -cne $tag -or
        $release.target_commitish -cne $commit) { throw "Conflicting draft for $tag." }
    $id = [long]$release.id
    Assert-AssetSet $release -AllowPartial
    foreach ($name in $assets.Keys) {
        $found = @($release.assets | Where-Object { $_.name -ceq $name })
        if ($found.Count) {
            if ($found[0].state -ceq 'uploaded') { continue }
            # A failed GitHub upload can reserve a zero-byte "starter" name.
            # Only discard this empty reservation while the release is a draft.
            $fresh = Invoke-Api @("$base/releases/$id")
            if (!$fresh.draft -or $fresh.tag_name -cne $tag -or $fresh.target_commitish -cne $commit) {
                throw 'Draft changed during retry.'
            }
            $assetId = [long]$found[0].id
            $stub = @($fresh.assets | Where-Object { $_.id -eq $assetId -and $_.name -ceq $name })
            if ($stub.Count -ne 1 -or $stub[0].state -cne 'starter' -or $stub[0].size -ne 0) {
                throw 'Upload reservation changed.'
            }
            $null = Invoke-Api @('--method','DELETE',"$base/releases/assets/$assetId")
        }
        $null = Invoke-CheckedGh @('release','upload',$tag,$assets[$name].Path,'--repo',$repo)
    }

    # Never edit a published release. Recheck ordering, draft ownership,
    # exact asset digests and the tag immediately before publication.
    $ready = Find-Candidate
    if (!$ready -or !$ready.draft -or $ready.id -ne $id -or $ready.target_commitish -cne $commit) {
        throw 'Release changed during upload.'
    }
    Assert-AssetSet $ready
    Assert-Tag -AllowMissing
    # GitHub creates an absent tag at target_commitish when publishing.
    $published = Invoke-Api @('--method','PATCH',"$base/releases/$id",
        '-f',"target_commitish=$commit",'-F','draft=false','-F','prerelease=false','-f','make_latest=true')
    if ($published.draft -or $published.prerelease -or $published.tag_name -cne $tag) {
        throw 'Unexpected published release state.'
    }
    Assert-Tag
    Assert-AssetSet $published
    Write-Host "Published $tag from $commit."
}

$stage = Join-Path ([IO.Path]::GetTempPath()) ('wheel-release-' + [guid]::NewGuid().ToString('N'))
$verified = $null
try {
    $verified = & "$PSScriptRoot/Verify-Channel.ps1" -Stage $stage
    $version = [version]$verified.Version
    $tag = $verified.Tag
    $pin = (Get-FileHash -LiteralPath "$stage/Wheel-Tuning-Update.exe" -Algorithm SHA256).Hash
    $scriptFile = Join-Path $stage 'Install-Wheel-Tuning.cmd'
    $null = & "$PSScriptRoot/New-PlayerInstaller.ps1" -Repository $repo -UpdaterHash $pin -Tag $tag -Output $scriptFile
    $assets = [ordered]@{}
    foreach ($name in 'HEAD.txt','Wheel-Tuning-Latest.zip','Wheel-Tuning-Update.exe',
        "Wheel-Tuning-$version-Setup.exe","Wheel-Tuning-$version-Uninstall.exe",'Install-Wheel-Tuning.cmd') {
        $item = Get-Item -LiteralPath (Join-Path $stage $name) -Force
        if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or !$item.Length) {
            throw "Invalid staged asset $name."
        }
        $sha = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash
        $assets[$name] = @{ Path = $item.FullName; Size = $item.Length; Digest = "sha256:$sha" }
    }
    Publish-Stable
} finally {
    if ($verified -and $verified.Stage -ceq $stage -and [IO.Directory]::Exists($stage)) {
        foreach ($file in [IO.Directory]::EnumerateFiles($stage)) { [IO.File]::Delete($file) }
        [IO.Directory]::Delete($stage)
    }
}
