# Common setup in the isolated child process.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$folder = [IO.DirectoryInfo]::new($Fixture)
if (!$folder.Exists -or $folder.Name -cnotmatch '^wheel-release-test-[a-f0-9]{32}$' -or
    $folder.Parent.FullName -cne [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath([IO.Path]::GetTempPath())) -or
    ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Use Test-Releases.ps1.' }

# All git and gh calls must be handled in-process. An unmocked command fails
# locally, even on a runner or workstation with an authenticated GitHub CLI.
$env:PATH = ''
$env:GITHUB_TOKEN = ''
$env:GH_TOKEN = 'offline-fixture'
$env:GITHUB_ACTIONS = 'true'
$env:GITHUB_EVENT_NAME = 'push'
$env:DEFAULT_BRANCH = 'master'
$env:GITHUB_REPOSITORY = 'ExampleOrg/WheelTuning'
$env:GITHUB_SHA = 'f' * 40
$env:RUNNER_TEMP = $Fixture
$global:LASTEXITCODE = 0
$releaseVersion = [IO.File]::ReadAllLines("$Fixture/channel/HEAD.txt")[1]
$expectedAssets = @('HEAD.txt','Wheel-Tuning-Latest.zip','Wheel-Tuning-Update.exe',
    "Wheel-Tuning-$releaseVersion-Setup.exe","Wheel-Tuning-$releaseVersion-Uninstall.exe",
    'Install-Wheel-Tuning.cmd')
$mock = @{
    Checks = 0
    Writes = 0
    Uploads = 0
    FailAt = 0
    Release = $null
    Refs = @()
    Pin = [IO.File]::ReadAllText("$Fixture/.github/updater.sha256").Trim()
}

function Assert-Case([bool]$Test, [string]$Label) {
    if (!$Test) { throw "Failed release check for $Label." }
    $mock.Checks++
}

function Assert-Rejected([scriptblock]$Action, [string]$Reason) {
    $failed = $false
    try { $null = & $Action }
    catch {
        if ($_.Exception.Message -notmatch $Reason) { throw }
        $failed = $true
    }
    Assert-Case $failed "expected rejection matching '$Reason'"
}

function Read-Upload([string]$Path) {
    $item = Get-Item -LiteralPath $Path
    Assert-Case ($item.Name -cin $expectedAssets -and $item.Length -gt 0) "expected nonempty file $($item.Name)"
    Assert-Case ($item.Name -cnotin @($mock.Release.assets | ForEach-Object Name)) 'no duplicate uploads'
    if ($item.Name -ceq 'Install-Wheel-Tuning.cmd') {
        $body = [IO.File]::ReadAllText($Path)
        Assert-Case ($body.Contains($env:GITHUB_REPOSITORY) -and $body.Contains($mock.Tag) -and
            $body.Contains($mock.Pin)) 'installer embeds the repository, exact tag and updater pin'
    }
    $mock.Uploads++
    $mock.Writes++
    return @{
        id = $mock.Uploads
        name = $item.Name
        size = $item.Length
        digest = 'sha256:' + (Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()
        state = 'uploaded'
    }
}

function git {
    Assert-Case (($args -join ' ') -like '* rev-parse HEAD') 'git only used to prove checkout identity'
    $global:LASTEXITCODE = 0
    return $env:GITHUB_SHA
}

function New-TestTag([string]$Sha) {
    return @{ ref = "refs/tags/$($mock.Tag)"; object = @{ sha = $Sha; type = 'commit' } }
}
