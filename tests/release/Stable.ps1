param([Parameter(Mandatory)][string]$Fixture)
. "$PSScriptRoot/Fixture.ps1"
$scriptFile = "$Fixture/.github/scripts/Publish-Release.ps1"
$mock.Tag = "v$releaseVersion"
$mock.Newer = "v$(([version]$releaseVersion).Major + 1).0.0"
$mock.Stable = @()
$mock.Interleave = $false

function gh {
    $global:LASTEXITCODE = 0
    $call = $args -join ' '
    if ($args[0] -eq 'release') {
        Assert-Case ($args.Count -eq 6 -and $args[1] -eq 'upload' -and $args[2] -ceq $mock.Tag -and
            $args[4] -eq '--repo' -and $args[5] -ceq $env:GITHUB_REPOSITORY) 'safe draft upload'
        Assert-Case ($mock.Release.draft) 'upload before publication only'
        $asset = Read-Upload $args[3]
        if ($mock.Uploads -eq $mock.FailAt) {
            $asset.size = 0
            $asset.state = 'starter'
            $asset.digest = $null
            $global:LASTEXITCODE = 1
        }
        $mock.Release.assets += @($asset)
        if ($mock.Interleave -and $mock.Release.assets.Count -eq 6) {
            $mock.Stable += @(@{ tag_name = $mock.Newer; prerelease = $false; draft = $false })
        }
        return
    }
    if ($call -ceq 'api --paginate --slurp repos/ExampleOrg/WheelTuning/releases?per_page=100') {
        $pages = @(,@(@{ tag_name = 'build-999'; prerelease = $true; draft = $false }))
        if ($mock.Release) { $pages += ,@($mock.Release) }
        $pages += ,@($mock.Stable)
        return ConvertTo-Json -InputObject $pages -Depth 10 -Compress
    }
    if ($call -ceq "api repos/ExampleOrg/WheelTuning/git/matching-refs/tags/$($mock.Tag)") {
        return ConvertTo-Json -InputObject $mock.Refs -Depth 6 -Compress
    }
    if ($call -clike 'api --method POST repos/ExampleOrg/WheelTuning/releases *') {
        Assert-Case (!$mock.Release -and $args -contains 'draft=true' -and $args -contains "tag_name=$($mock.Tag)" -and
            $args -contains "target_commitish=$env:GITHUB_SHA") 'draft pinned to the current commit'
        $mock.Release = @{ tag_name = $mock.Tag; target_commitish = $env:GITHUB_SHA
            draft = $true; prerelease = $false; id = 1234; assets = @() }
        $mock.Writes++
        return ConvertTo-Json -InputObject $mock.Release -Depth 6 -Compress
    }
    if ($call -ceq 'api repos/ExampleOrg/WheelTuning/releases/1234') {
        return ConvertTo-Json -InputObject $mock.Release -Depth 6 -Compress
    }
    if ($call -clike 'api --method DELETE repos/ExampleOrg/WheelTuning/releases/assets/*') {
        $toDrop = [int](($call -split '/')[-1])
        $asset = $mock.Release.assets | Where-Object id -EQ $toDrop
        Assert-Case ($mock.Release.draft -and $asset.state -eq 'starter' -and !$asset.size) 'only remove empty reservation'
        $mock.Release.assets = @($mock.Release.assets | Where-Object id -NE $toDrop)
        $mock.Writes++
        return
    }
    if ($call -clike 'api --method PATCH repos/ExampleOrg/WheelTuning/releases/1234 *') {
        Assert-Case ($mock.Release.draft -and $mock.Release.assets.Count -eq 6 -and
            $args -contains 'make_latest=true' -and $args -contains 'draft=false' -and
            $args -contains "target_commitish=$env:GITHUB_SHA") 'publish six assets on pinned commit'
        $mock.Release.draft = $false
        $mock.Refs = @(New-TestTag $env:GITHUB_SHA)
        $mock.Writes++
        return ConvertTo-Json -InputObject $mock.Release -Depth 6 -Compress
    }
    throw "Unexpected mock gh command $call"
}

$env:GITHUB_REF = 'refs/heads/develop'
Assert-Rejected { & $scriptFile } 'master release workflow'
$env:GITHUB_REF = 'refs/heads/master'
$mock.Refs = @(New-TestTag ('a' * 40))
Assert-Rejected { & $scriptFile } 'conflicting tag'
$mock.Refs = @()
$mock.Release = @{ tag_name = $mock.Tag; target_commitish = 'a' * 40
    draft = $true; prerelease = $false; id = 1234; assets = @() }
Assert-Rejected { & $scriptFile } 'Conflicting draft'
Assert-Case ($mock.Writes -eq 0) 'no writes from wrong branch, tag or draft'

$mock.Release = $null
$mock.FailAt = 3
Assert-Rejected { & $scriptFile } 'CLI failed'
Assert-Case ($mock.Release.draft -and $mock.Release.assets.Count -eq 3) 'partial draft'
$mock.FailAt = 0
$mock.Interleave = $true
Assert-Rejected { & $scriptFile } 'roll back'
Assert-Case ($mock.Release.draft -and $mock.Release.assets.Count -eq 6) 'concurrent newer version stopped publication'
$mock.Interleave = $false
$mock.Stable = @()
$env:GITHUB_EVENT_NAME = 'workflow_dispatch'
& $scriptFile
Assert-Case (!$mock.Release.draft -and $mock.Uploads -eq 7) 'resume exact six assets and retry starter once'

$before = $mock.Writes
& $scriptFile
$env:GITHUB_SHA = '9' * 40
& $scriptFile
$mock.Release.assets[0].digest = 'sha256:' + ('0' * 64)
Assert-Rejected { & $scriptFile } 'different asset'
$mock.Stable += @(@{ tag_name = $mock.Newer; prerelease = $false; draft = $false })
Assert-Rejected { & $scriptFile } 'roll back'
Assert-Case ($before -eq $mock.Writes) 'published release immutable and idempotent'
Write-Host "PASS $($mock.Checks) mock stable release checks."
