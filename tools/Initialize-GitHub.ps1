#Requires -Version 7.2
<#
.SYNOPSIS
Prepare the original Wheel Tuning 1.4.0 checkout and open its first release PR.
.EXAMPLE
pwsh -NoProfile -File tools/Initialize-GitHub.ps1 -PrepareOnly
.EXAMPLE
pwsh -NoProfile -File tools/Initialize-GitHub.ps1 -Repository OWNER/REPO
.EXAMPLE
pwsh -NoProfile -File tools/Initialize-GitHub.ps1 -Repository OWNER/REPO -Create -Visibility private
.NOTES
Run in the complete initial GitHub project snapshot. Local preparation uses
Git and PowerShell 7.2+. It creates two local commits with a generic project
identity. Use -AuthorName and -AuthorEmail together for an explicit identity.
Git's global preferences are untouched. The current branch is release/1.4.0.

Online mode needs gh auth login for github.com with repository administration,
workflow and push access. Use a new or empty repository. Retry on this same
checkout. Once creation succeeds, omit -Create and -Visibility. Only the two
original branch tips and their generated CI refs are allowed. The master push
contains pipeline scaffolding. Protection must pass before the release
branch is pushed. This script does not force-push or merge a pull request.
#>
[CmdletBinding(DefaultParameterSetName='Online')]
param(
    [Parameter(Mandatory,ParameterSetName='Local')][switch]$PrepareOnly,
    [Parameter(Mandatory,ParameterSetName='Online')]
    [ValidatePattern('\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_.-]{1,100}\z')][string]$Repository,
    [Parameter(ParameterSetName='Online')][switch]$Create,
    [Parameter(ParameterSetName='Online')][ValidateSet('private','public')][string]$Visibility,
    [ValidatePattern('\A[^<>\r\n]{1,100}\z')][string]$AuthorName='Wheel Tuning contributors',
    [ValidatePattern('\A[^<>\s@]+@[^<>\s@]+\z')][string]$AuthorEmail='wheel-tuning@release.invalid'
)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
if (!$PrepareOnly -and (!$Repository -or $Repository -match '/\.{1,2}$' -or $Repository -match '\.git$')) { throw 'Supply owner/repository without a URL or .git suffix.' }
if ([bool]$Create -ne [bool]$Visibility) { throw 'Specify both -Create and -Visibility private or public for a new repository. Omit both for an existing one.' }
if ($PSBoundParameters.ContainsKey('AuthorName') -ne $PSBoundParameters.ContainsKey('AuthorEmail')) { throw 'Pass both author fields, or neither.' }
$root=[IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$branch='release/1.4.0'
# Fixed allowlist for the initial release. Never stage an entire directory.
$bootstrap=@(
    '.gitattributes'
    '.github/pull_request_template.md'
    '.github/release-public.xml'
    '.github/scripts/New-PlayerInstaller.ps1'
    '.github/scripts/PlayerInstaller.template.cmd'
    '.github/scripts/Publish-Development.ps1'
    '.github/scripts/Publish-Release.ps1'
    '.github/scripts/Test-PlayerInstaller.ps1'
    '.github/scripts/Test-ProjectCI.ps1'
    '.github/scripts/Verify-Channel.ps1'
    '.github/updater.sha256'
    '.github/workflows/development.yml'
    '.github/workflows/publish.yml'
    '.github/workflows/validate.yml'
    '.gitignore'
    'README.md'
    'tools/Protect-Master.ps1'
    'tools/Initialize-GitHub.ps1'
)
$release=@(
    'channel/HEAD.txt'
    'channel/Wheel-Tuning-Latest.zip'
    'channel/Wheel-Tuning-Update.exe'
    'release/source.json'
    'tests/release/Development.ps1'
    'tests/release/Fixture.ps1'
    'tests/release/Malformed.ps1'
    'tests/release/Stable.ps1'
    'tests/release/Test-Releases.ps1'
    'tools/Build-Candidate.ps1'
    'tools/SourceRecord.ps1'
    'work/WheelGitHub/Build.ps1'
    'work/WheelGitHub/Channel.cs'
    'work/WheelGitHub/Fixture.cs'
    'work/WheelGitHub/New-Key.ps1'
    'work/WheelGitHub/README.md'
    'work/WheelGitHub/Stage.cs'
    'work/WheelGitHub/Stage.ps1'
    'work/WheelGitHub/Test-Channel.ps1'
    'work/WheelGitHub/Transport.cs'
    'work/WheelGitHub/Window.cs'
    'work/WheelGitHub/release-public.xml'
    'work/WheelGitHub/updater.sha256'
    'work/WheelHostEcho/HostSnapshot.cs'
    'work/WheelProxyHost/Program.cs'
    'work/WheelProxyHost/WheelProxyHost.csproj'
    'work/WheelSetup/Build.ps1'
    'work/WheelSetup/Dependencies.cs'
    'work/WheelSetup/InstallCore.cs'
    'work/WheelSetup/Setup.cs'
    'work/WheelSetup/SteamGame.cs'
    'work/WheelSetup/TestSetup.ps1'
    'work/WheelSetup/payload/DEPENDENCIES.md'
    'work/WheelSetup/setup.manifest'
    'work/WheelSetup/tests/LegacyFixture.cs'
    'work/WheelSetup/tests/SetupTests.cs'
    'work/WheelSetup/wheel.ico'
    'work/WheelTests/BillingTests.cs'
    'work/WheelTests/PreviewTests.cs'
    'work/WheelTests/Program.cs'
    'work/WheelTests/TractionTests.cs'
    'work/WheelTests/WheelTests.csproj'
    'work/WheelTests/WireTests.cs'
    'work/WheelTuning/MechanicShop.cs'
    'work/WheelTuning/MechanicTarp.cs'
    'work/WheelTuning/PreviewFit.cs'
    'work/WheelTuning/README.md'
    'work/WheelTuning/TRACTION.md'
    'work/WheelTuning/WheelBilling.cs'
    'work/WheelTuning/WheelGeometry.cs'
    'work/WheelTuning/WheelNetwork.cs'
    'work/WheelTuning/WheelPanel.cs'
    'work/WheelTuning/WheelPreview.cs'
    'work/WheelTuning/WheelSettings.cs'
    'work/WheelTuning/WheelTraction.cs'
    'work/WheelTuning/WheelTuning.csproj'
    'work/WheelTuning/WheelTuningMod.cs'
    'work/WheelTuning/WheelWire.cs'
    'work/WheelUninstall/Build.ps1'
    'work/WheelUninstall/README.md'
    'work/WheelUninstall/TestUninstall.ps1'
    'work/WheelUninstall/UninstallCore.cs'
    'work/WheelUninstall/UninstallWindow.cs'
    'work/WheelUninstall/Update-FileCatalog.ps1'
    'work/WheelUninstall/WheelPayload.tsv'
    'work/WheelUninstall/tests/TireShopFixture.cs'
    'work/WheelUninstall/tests/UninstallTests.cs'
)
$all=$bootstrap+$release

function Invoke-WheelGit {
    $answer=@(& git -C $root -c 'credential.helper=' -c 'credential.helper=!gh auth git-credential' @args 2>$null)
    if ($LASTEXITCODE) { throw "Git operation '$($args[0])' failed. Check the source, access and workflow permissions." }
    $answer
}
function Invoke-WheelHub {
    $answer=@(& gh @args 2>&1)
    if ($LASTEXITCODE) { throw "GitHub operation '$($args[0])' failed. Check gh auth status and repository permissions." }
    $answer
}
function Get-WheelRepository {
    $data=Invoke-WheelHub api "repos/$Repository" | ConvertFrom-Json
    if ($data.full_name -ne $Repository -or !$data.permissions.admin -or !$data.permissions.push -or $data.archived -or $data.disabled) {
        throw 'The exact repository must be writable with administrator access.'
    }
    $data
}
function Confirm-WheelSnapshot {
    foreach ($relative in $all) {
        $full=$root
        foreach ($component in $relative.Split('/')) {
            $full=Join-Path $full $component
            if ([IO.File]::GetAttributes($full) -band [IO.FileAttributes]::ReparsePoint) { throw "Linked input rejected at $relative." }
        }
        if (![IO.File]::Exists($full)) { throw "Missing snapshot input $relative." }
        if ($relative -notmatch '\.(zip|ico|exe)$') {
            $text=[IO.File]::ReadAllText($full)
            if ($text -match '(?i)([a-z]:[\\/]+users[\\/]|-----BEGIN [A-Z ]*PRIVATE KEY-----|\b(?:ghp_|github_pat_|sk-proj-)[A-Za-z0-9_-]{20,}|(?<![a-f0-9])7656119[0-9]{10}(?![a-f0-9]))') {
                throw "Review possible personal information or credentials in $relative."
            }
        }
    }
    $checked=& "$root/.github/scripts/Verify-Channel.ps1"
    if ($checked.Version -cne '1.4.0') { throw 'Use the original 1.4.0 project to initialize this channel.' }
    . "$root/tools/SourceRecord.ps1"
    $archive=[IO.Compression.ZipFile]::OpenRead("$root/channel/Wheel-Tuning-Latest.zip")
    try {
        $stream=$archive.GetEntry('Wheel-Tuning-1.4.0-Setup.exe').Open()
        $image=[IO.MemoryStream]::new()
        try { $stream.CopyTo($image); $setup=[Reflection.Assembly]::Load($image.ToArray()) }
        finally { $stream.Dispose(); $image.Dispose() }
    } finally { $archive.Dispose() }
    $payload=$setup.GetManifestResourceStream('WheelTuning.dll')
    $mod=[IO.MemoryStream]::new()
    try { $payload.CopyTo($mod); Test-SourceRecord $root '1.4.0' $mod.ToArray() }
    finally { $payload.Dispose(); $mod.Dispose() }
}

function Initialize-WheelHistory {
    if (!(Test-Path -LiteralPath "$root/.git")) { Invoke-WheelGit init -b master | Out-Null }
    if (!(Test-Path -LiteralPath "$root/.git" -PathType Container) -or
        ([IO.File]::GetAttributes("$root/.git") -band [IO.FileAttributes]::ReparsePoint) -or
        [IO.Path]::GetFullPath((Invoke-WheelGit rev-parse --show-toplevel)) -ne $root) {
        throw 'Use a standalone repository in the extracted project folder.'
    }
    $refs=@(Invoke-WheelGit for-each-ref '--format=%(refname)' refs/heads refs/tags)
    if ($refs.Count -and ($refs.Count -ne 2 -or $refs -cnotcontains 'refs/heads/master' -or $refs -cnotcontains "refs/heads/$branch")) {
        throw 'This checkout already has other history. Use a fresh project snapshot or the original prepared checkout.'
    }
    if ((!$refs.Count -and @(Invoke-WheelGit ls-files --cached).Count) -or
        ($refs.Count -and @(Invoke-WheelGit status --porcelain --untracked-files=no).Count)) {
        throw 'Existing staged files or tracked edits found. Preserve them and use a clean copy.'
    }
    if ($refs.Count -and (Invoke-WheelGit symbolic-ref HEAD) -cne "refs/heads/$branch") {
        throw "To resume, use the checkout left on $branch."
    }
    $index=Join-Path "$root/.git" ("wt-"+[Guid]::NewGuid().ToString('N')+".index")
    try {
        $env:GIT_INDEX_FILE=$index
        Invoke-WheelGit read-tree --empty
        Invoke-WheelGit add -- @bootstrap
        $baseTree=Invoke-WheelGit write-tree
        Invoke-WheelGit add -- @release
        $releaseTree=Invoke-WheelGit write-tree
        if (Compare-Object -CaseSensitive -ReferenceObject $all -DifferenceObject @(Invoke-WheelGit ls-files --cached)) { throw 'Unexpected staged files.' }
    } finally {
        $env:GIT_INDEX_FILE=$null
        if ([IO.File]::Exists($index)) { [IO.File]::Delete($index) }
    }
    if ($refs.Count) {
        $master=Invoke-WheelGit rev-parse refs/heads/master
        $candidate=Invoke-WheelGit rev-parse "refs/heads/$branch"
        if ((Invoke-WheelGit rev-list --count $candidate) -ne '2' -or (Invoke-WheelGit rev-parse "$candidate^") -ne $master -or
            (Invoke-WheelGit rev-parse "$master^{tree}") -ne $baseTree -or (Invoke-WheelGit rev-parse "$candidate^{tree}") -ne $releaseTree) {
            throw 'This history differs from the two reviewed bootstrap commits. Nothing was pushed.'
        }
    } else {
        $master=Invoke-WheelGit commit-tree $baseTree -m 'Bootstrap Wheel Tuning pull request workflows'
        $candidate=Invoke-WheelGit commit-tree $releaseTree -p $master -m 'Release Wheel Tuning 1.4.0'
        # git update-ref reads LF-delimited commands, including on Windows.
        $request=@('start',"create refs/heads/master $master","create refs/heads/$branch $candidate",'prepare','commit','') -join [char]10
        $options=[Diagnostics.ProcessStartInfo]::new((Get-Command git -CommandType Application | Select-Object -First 1).Source,'update-ref --stdin')
        $options.WorkingDirectory=$root
        $options.UseShellExecute=$false
        $options.RedirectStandardInput=$true
        $options.RedirectStandardOutput=$true
        $options.StandardInputEncoding=[Text.Encoding]::ASCII
        $options.CreateNoWindow=$true
        $proc=[Diagnostics.Process]::Start($options)
        try {
            $proc.StandardInput.Write($request)
            $proc.StandardInput.Close()
            $proc.WaitForExit()
            if ($proc.ExitCode) { throw 'Could not create both initial branches. Inspect the local repository.' }
        } finally { $proc.Dispose() }
        Invoke-WheelGit symbolic-ref HEAD "refs/heads/$branch"
        Invoke-WheelGit read-tree $candidate
    }
    if (@(Invoke-WheelGit status --porcelain --untracked-files=no).Count) { throw 'Local files changed while preparing the repository.' }
    [pscustomobject]@{Master=$master;Candidate=$candidate}
}

function Initialize-WheelRemote($commits) {
    $url="https://github.com/$Repository.git"
    $remotes=@(Invoke-WheelGit remote)
    if ($remotes.Count -and ($remotes.Count -ne 1 -or $remotes[0] -cne 'origin' -or
        (@(Invoke-WheelGit remote get-url --all origin) -join '|') -ne $url -or
        (@(Invoke-WheelGit remote get-url --push --all origin) -join '|') -ne $url)) {
        throw 'Existing Git remotes do not match the designated HTTPS origin. No remote settings were replaced.'
    }
    if ((Invoke-WheelGit ls-remote --get-url $url) -ne $url) { throw 'Git URL rewriting would change the designated target.' }
    $owner=$Repository.Split('/')[0]
    $login=Invoke-WheelHub api user --jq .login
    if (!$login) { throw 'Run gh auth login for github.com first.' }
    if ($Create) {
        if ($login -ne $owner) {
            $membership=Invoke-WheelHub api "user/memberships/orgs/$owner" | ConvertFrom-Json
            if ($membership.state -ne 'active' -or $membership.role -ne 'admin') { throw 'Create under your own account or an organization you administer.' }
        }
        $prior=@(& gh api "repos/$Repository" 2>&1)
        if (!$LASTEXITCODE) { throw 'This repository exists. Omit -Create and -Visibility to use an eligible empty target.' }
        if (($prior -join ' ') -notmatch '\b404\b') { throw 'Could not verify that this GitHub project name is available.' }
        Invoke-WheelHub repo create $Repository ("--"+$Visibility.ToLowerInvariant()) | Out-Host
    }
    $info=Get-WheelRepository
    if ($Create -and $info.visibility -ne $Visibility) { throw 'Unexpected repository visibility. No content was pushed.' }
    $master=$commits.Master
    $candidate=$commits.Candidate
    $refs=@(Invoke-WheelGit ls-remote --refs $url)
    $masterRow="$master" + [char]9 + "refs/heads/master"
    $releaseRow="$candidate" + [char]9 + "refs/heads/$branch"
    # On a later retry GitHub may advertise its synthetic PR refs and
    # development tag. Permit these only alongside both exact local tips.
    if ($refs -ccontains $masterRow -and $refs -ccontains $releaseRow) {
        $devRow="$candidate" + [char]9 + "refs/tags/build-1.4.0-$candidate"
        $refs=@($refs | Where-Object { $_ -cne $devRow -and $_ -cnotmatch '^[0-9a-f]{40}\trefs/pull/[0-9]+/(head|merge)$' })
    }
    if ($refs.Count -and ($refs -cnotcontains $masterRow -or @($refs | Where-Object { $_ -cnotin @($masterRow,$releaseRow) }).Count)) {
        throw 'GitHub already has other branches, tags or commits. No content was pushed or replaced.'
    }
    if (!$refs.Count -and (Invoke-WheelHub repo view $Repository --json isEmpty --jq .isEmpty) -cne 'true') {
        throw 'GitHub did not confirm an empty repository.'
    }
    if (!$remotes.Count) { Invoke-WheelGit remote add origin $url }
    if (!$refs.Count) {
        Invoke-WheelGit push --no-follow-tags origin "$($master):refs/heads/master"
    }
    $info=Get-WheelRepository
    if ($info.default_branch -cne 'master') {
        Invoke-WheelHub api --method PATCH "repos/$Repository" -f default_branch=master --silent
    }
    & "$root/tools/Protect-Master.ps1" -Repository $Repository | Out-Host
    if ($refs -cnotcontains $releaseRow) {
        Invoke-WheelGit push --no-follow-tags origin "$($candidate):refs/heads/$branch"
    }
    Invoke-WheelGit fetch --no-tags origin 'refs/heads/master:refs/remotes/origin/master' "refs/heads/$($branch):refs/remotes/origin/$branch"
    Invoke-WheelGit branch --set-upstream-to=origin/master master | Out-Null
    Invoke-WheelGit branch "--set-upstream-to=origin/$branch" $branch | Out-Null
    $query="repos/$Repository/pulls?state=all&base=master&head=$owner%3Arelease%2F1.4.0"
    $found=@(Invoke-WheelHub api $query | ConvertFrom-Json | ForEach-Object { $_ })
    if ($found.Count) {
        if ($found.Count -ne 1 -or $found[0].state -ne 'open' -or $found[0].head.sha -ne $candidate) {
            throw 'Review the existing release pull request manually. No additional pull request was opened.'
        }
        return $found[0].html_url
    }
    $pr=Invoke-WheelHub api --method POST "repos/$Repository/pulls" -f 'title=Release Wheel Tuning 1.4.0' -f "head=$branch" -f base=master -f 'body=Review the signed Windows release, source and tests. Merge only after required CI succeeds.' | ConvertFrom-Json
    if ($pr.state -ne 'open' -or $pr.head.sha -ne $candidate) { throw 'GitHub did not confirm the expected pull request.' }
    $pr.html_url
}

foreach ($name in 'GIT_DIR','GIT_WORK_TREE','GIT_INDEX_FILE','GIT_OBJECT_DIRECTORY','GIT_COMMON_DIR') {
    if ([Environment]::GetEnvironmentVariable($name)) { throw "Unset $name and use a standalone project checkout." }
}
$before=@{}
try {
    $envChanges=@{GIT_AUTHOR_NAME=$AuthorName;GIT_COMMITTER_NAME=$AuthorName;GIT_AUTHOR_EMAIL=$AuthorEmail;GIT_COMMITTER_EMAIL=$AuthorEmail;GH_HOST='github.com';GIT_TERMINAL_PROMPT='0'}
    foreach ($name in $envChanges.Keys) {
        $before[$name]=[Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name,$envChanges[$name])
    }
    Confirm-WheelSnapshot
    $commits=Initialize-WheelHistory
    Write-Output "Prepared master $($commits.Master) and $branch $($commits.Candidate)."
    if (!$PrepareOnly) { Initialize-WheelRemote $commits }
} finally {
    foreach ($name in $before.Keys) {
        if ($null -eq $before[$name]) { Remove-Item -LiteralPath "Env:$name" -ErrorAction SilentlyContinue }
        else { [Environment]::SetEnvironmentVariable($name,$before[$name]) }
    }
}
