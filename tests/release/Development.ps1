param([Parameter(Mandatory)][string]$Fixture)
. "$PSScriptRoot/Fixture.ps1"
$scriptFile = "$Fixture/.github/scripts/Publish-Development.ps1"
$mock.Tag = "build-$releaseVersion-$env:GITHUB_SHA"
$mock.Published = 0

function gh {
    $global:LASTEXITCODE = 0
    $call = $args -join ' '
    if ($call -ceq "api repos/ExampleOrg/WheelTuning/git/matching-refs/tags/$($mock.Tag)") {
        return ConvertTo-Json -InputObject $mock.Refs -Depth 6 -Compress
    }
    if ($call -ceq 'release list --repo ExampleOrg/WheelTuning --limit 1 --exclude-drafts --json tagName') {
        return '[{"tagName":"v1.0.0"}]'
    }
    Assert-Case ($args[0] -ceq 'release' -and $args[2] -ceq $mock.Tag -and
        $args -ccontains '--repo' -and $args -ccontains $env:GITHUB_REPOSITORY) 'commit-specific prerelease tag'
    switch ($args[1]) {
        'view' {
            if (!$mock.Release) { $global:LASTEXITCODE = 1; return }
            return ConvertTo-Json -InputObject $mock.Release -Depth 6 -Compress
        }
        'create' {
            Assert-Case (!$mock.Release -and $args -contains '--draft' -and $args -contains '--prerelease' -and
                $args -contains '--latest=false' -and $call.Contains("--target $env:GITHUB_SHA")) 'create only pinned preview draft'
            $mock.Release = @{ isDraft = $true; isPrerelease = $true; targetCommitish = $env:GITHUB_SHA; assets = @() }
            $mock.Writes++
            return
        }
        'upload' {
            Assert-Case ($mock.Release.isDraft -and $args -notcontains '--clobber') 'only upload missing draft files'
            $asset = Read-Upload $args[3]
            if ($mock.Uploads -eq $mock.FailAt) { $global:LASTEXITCODE = 1; return }
            $mock.Release.assets += @($asset)
            return
        }
        'edit' {
            Assert-Case ($mock.Release.isDraft -and $mock.Release.assets.Count -eq 6 -and
                $call -ceq "release edit $($mock.Tag) --repo $env:GITHUB_REPOSITORY --draft=false --prerelease --latest=false") 'publish as prerelease only'
            $mock.Release.isDraft = $false
            $mock.Refs = @(New-TestTag $env:GITHUB_SHA)
            $mock.Published++
            $mock.Writes++
            return
        }
        default { throw "Unexpected mock gh command $call" }
    }
}

function Invoke-Prerelease {
    try { & $scriptFile }
    finally {
        # Approximate a new hosted runner per attempt without retaining
        # several extracted copies of the Windows runtime between tests.
        foreach ($dir in $folder.EnumerateDirectories('preview-*')) {
            if ($dir.Name -cnotmatch '^preview-[0-9a-f]{32}$' -or $dir.Parent.FullName -cne $folder.FullName -or
                ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected preview staging directory.' }
            foreach ($file in $dir.EnumerateFiles()) {
                if ($file.Name -cnotin $expectedAssets) { throw 'Unexpected development artifact.' }
                $file.Delete()
            }
            $dir.Delete()
        }
    }
}

$env:GITHUB_REF = 'refs/heads/master'
Assert-Rejected { Invoke-Prerelease } 'development branch push'
$env:GITHUB_REF = 'refs/heads/develop'
$mock.Refs = @(New-TestTag ('b' * 40))
Assert-Rejected { Invoke-Prerelease } 'conflicting development tag'
Assert-Case ($mock.Writes -eq 0) 'no changes on master or conflicting Git tag'
$mock.Refs = @()
$mock.FailAt = 3
Assert-Rejected { Invoke-Prerelease } 'Prerelease upload failed'
Assert-Case ($mock.Release.isDraft -and $mock.Release.assets.Count -eq 2) 'recoverable interrupted development upload'
$mock.FailAt = 0
Invoke-Prerelease
Assert-Case ($mock.Published -eq 1 -and $mock.Uploads -eq 7 -and $mock.Release.assets.Count -eq 6) 'resumed six verified assets'

$before = $mock.Writes
Invoke-Prerelease
$mock.Release.targetCommitish = 'a' * 40
Assert-Rejected { Invoke-Prerelease } 'already belongs to another release'
$mock.Release.targetCommitish = $env:GITHUB_SHA
$mock.Release.isPrerelease = $false
Assert-Rejected { Invoke-Prerelease } 'already belongs to another release'
$mock.Release.isPrerelease = $true
$mock.Release.assets[5].digest = 'sha256:' + ('0' * 64)
Assert-Rejected { Invoke-Prerelease } 'asset differs'
$mock.Release.assets = @($mock.Release.assets[0..4])
Assert-Rejected { Invoke-Prerelease } 'prerelease is incomplete'
Assert-Case ($mock.Writes -eq $before -and $mock.Published -eq 1) 'reruns never altered a published tag'
Write-Host "PASS $($mock.Checks) mock development release checks."
