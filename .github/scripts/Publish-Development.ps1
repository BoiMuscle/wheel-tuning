#Requires -Version 7.2
$ErrorActionPreference='Stop'
if ($env:GITHUB_EVENT_NAME -ne 'push' -or $env:GITHUB_REF -eq 'refs/heads/master' -or
    $env:GITHUB_REF -notlike 'refs/heads/*' -or $env:GITHUB_SHA -notmatch '^[0-9a-f]{40}$') {throw 'Expected a development branch push.'}
$repo=$env:GITHUB_REPOSITORY
$stage=Join-Path $env:RUNNER_TEMP ('preview-'+[Guid]::NewGuid().ToString('N'))
$result=& "$PSScriptRoot/Verify-Channel.ps1" -Stage $stage
$tag='build-'+$result.Version+'-'+$env:GITHUB_SHA
function Assert-DevelopmentTag([switch]$AllowMissing) {
    # GitHub ignores --target when the tag already exists.
    $refs=gh api "repos/$repo/git/matching-refs/tags/$tag"
    if ($LASTEXITCODE) {throw 'Cannot verify development tag.'}
    $exact=@($refs | ConvertFrom-Json | Where-Object { $_.ref -ceq "refs/tags/$tag" })
    if ($AllowMissing -and !$exact.Count) {return}
    if ($exact.Count -ne 1 -or $exact[0].object.type -cne 'commit' -or
        $exact[0].object.sha -cne $env:GITHUB_SHA) {throw 'Missing or conflicting development tag.'}
}
$scriptName='Install-Wheel-Tuning.cmd'
$pin=(Get-FileHash (Join-Path $stage 'Wheel-Tuning-Update.exe')).Hash
& "$PSScriptRoot/New-PlayerInstaller.ps1" -Repository $repo -UpdaterHash $pin -Tag $tag -Output (Join-Path $stage $scriptName)
$files=@(Get-ChildItem $stage -File)
$listing=gh release list --repo $repo --limit 1 --exclude-drafts --json tagName
if ($LASTEXITCODE) { throw 'Cannot read repository releases.' }
Assert-DevelopmentTag -AllowMissing
$prior=$null
$release=gh release view $tag --repo $repo --json isDraft,isPrerelease,targetCommitish,assets 2>$null
if (!$LASTEXITCODE) {
    $prior=$release|ConvertFrom-Json
    if (!$prior.isPrerelease -or $prior.targetCommitish -ne $env:GITHUB_SHA) {throw 'This tag already belongs to another release.'}
    foreach($a in $prior.assets){
        $local=$files|Where-Object Name -CEQ $a.name
        if (!$local -or $a.digest -ne ('sha256:'+(Get-FileHash $local.FullName).Hash.ToLowerInvariant())){throw 'Existing prerelease asset differs.'}
    }
    if (!$prior.isDraft) {
        if ($prior.assets.Count -ne $files.Count){throw 'Published prerelease is incomplete.'}
        Assert-DevelopmentTag
        Write-Output "Verified existing prerelease $tag"; return
    }
} else {
    gh release create $tag --repo $repo --target $env:GITHUB_SHA --title "Development $($result.Version) ($($env:GITHUB_SHA.Substring(0,8)))" --notes 'Tested development build. The versioned Setup installs this build. The one-click player launcher follows stable releases.' --draft --prerelease --latest=false
    if ($LASTEXITCODE) {throw 'Cannot create development draft.'}
}
foreach($f in $files) {
    if ($prior -and @($prior.assets | Where-Object name -CEQ $f.Name).Count) {continue}
    gh release upload $tag $f.FullName --repo $repo
    if ($LASTEXITCODE) {throw 'Prerelease upload failed. Rerun the workflow to resume.'}
}
$uploaded=gh release view $tag --repo $repo --json assets | ConvertFrom-Json
if ($LASTEXITCODE -or $uploaded.assets.Count -ne $files.Count) {throw 'Incomplete upload.'}
foreach ($f in $files) {
    $a=@($uploaded.assets | Where-Object name -CEQ $f.Name)
    if ($a.Count -ne 1 -or $a[0].digest -ne ('sha256:'+(Get-FileHash $f.FullName).Hash.ToLowerInvariant())) {throw "Uploaded asset failed verification: $($f.Name)"}
}
Assert-DevelopmentTag -AllowMissing
gh release edit $tag --repo $repo --draft=false --prerelease --latest=false
if ($LASTEXITCODE) {throw 'Failed to publish development build.'}
Assert-DevelopmentTag
