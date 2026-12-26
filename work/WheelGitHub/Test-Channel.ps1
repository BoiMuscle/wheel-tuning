[CmdletBinding()]
param([Parameter(Mandatory=$true)] [string]$Outputs,[string]$Previous,[switch]$GitOnly)
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$folder=(Resolve-Path -LiteralPath $Outputs).Path
$updater=Join-Path $root 'build\Wheel-Tuning-Update.exe'
$id='qa-'+[guid]::NewGuid().ToString('N').Substring(0,8)
$qa=(New-Item -ItemType Directory -Path (Join-Path $root $id)).FullName
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$exe=Join-Path $qa 'Fixture.exe'
& $compiler /nologo /langversion:5 /target:exe /platform:x64 /define:FIXTURE /r:System.IO.Compression.dll "/out:$exe" "$root\Fixture.cs" "$root\Channel.cs" "$root\Transport.cs"
if ($LASTEXITCODE) { throw 'Test compilation failed.' }
if (!$GitOnly) {
    $options=@($folder,$updater,'pull')
    if ($Previous) { $options+=(Resolve-Path -LiteralPath $Previous).Path }
    & $exe @options
    if ($LASTEXITCODE) { throw 'Pull tests failed.' }
}
$repo=Join-Path $qa 'clone'
$origin=Join-Path $qa 'bare.git'
function Invoke-LocalGit {
    & git @args
    if ($LASTEXITCODE) { throw 'Local Git fixture failed.' }
}
Invoke-LocalGit init --bare -b master $origin
Invoke-LocalGit init -b master $repo
Invoke-LocalGit -C $repo config user.name 'Local Fixture'
Invoke-LocalGit -C $repo config user.email 'fixture@example.invalid'
Invoke-LocalGit -C $repo config core.autocrlf false
Invoke-LocalGit -C $repo config commit.gpgsign false
[IO.File]::WriteAllText((Join-Path $repo 'README.md'),'baseline')
[IO.File]::WriteAllText((Join-Path $repo '.gitignore'),'.github/')
Invoke-LocalGit -C $repo add README.md .gitignore
Invoke-LocalGit -C $repo commit -m baseline
Invoke-LocalGit -C $repo remote add origin $origin
Invoke-LocalGit -C $repo push -u origin master
$master=Invoke-LocalGit -C $origin rev-parse master
foreach ($branch in 'master','feature/preview') {
    if($branch -ne 'master') {
        Invoke-LocalGit -C $repo checkout -b $branch
        Invoke-LocalGit -C $repo push -u origin $branch
    }
    & $exe $folder $updater git
    if ($LASTEXITCODE) { throw 'Publish test failed.' }
    if ((Invoke-LocalGit -C $origin rev-parse master) -ne $master) {throw 'Publisher changed master.'}
    $target=if ($branch -eq 'master') { (Invoke-LocalGit -C $origin for-each-ref '--format=%(refname:short)' refs/heads/release) } else { $branch }
    $files=@(Invoke-LocalGit -C $origin diff --name-only master $target)
    if (($files -join ' ') -ne 'channel/HEAD.txt channel/Wheel-Tuning-Latest.zip channel/Wheel-Tuning-Update.exe') { throw 'Unexpected release contents.' }
    Write-Output "PASS $target has exactly three signed assets. master did not change."
}
