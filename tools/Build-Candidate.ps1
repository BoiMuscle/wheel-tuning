#Requires -Version 7.2
<#
.SYNOPSIS
Build and sign the next local Wheel Tuning release on the Windows publisher PC.
.EXAMPLE
pwsh -NoProfile -File .\tools\Build-Candidate.ps1 -Version 1.4.1
.NOTES
Requires a .NET 6 SDK, the installed game with generated interop assemblies,
and the existing signing key. Does not touch the game, run Git, or publish.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Version,
    [string]$GameDir,
    [string]$DotNet = 'dotnet',
    [string]$ScratchRoot
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Use 64-bit PowerShell 7 on the Windows publisher PC.' }
if ($Version -cnotmatch '\A(0|[1-9][0-9]{0,4})(\.(0|[1-9][0-9]{0,4})){2}\z' -or
    @($Version.Split('.') | Where-Object { [int]$_ -gt 65534 }).Count) { throw 'Use x.y.z with components from 0 through 65534.' }
$root = Split-Path -Parent $PSScriptRoot
. "$PSScriptRoot/SourceRecord.ps1"
$verify = "$root/.github/scripts/Verify-Channel.ps1"
$approved = & $verify
$old = $approved.Version
if ([version]$Version -le [version]$old) { throw "Choose a version higher than the signed $old. Published versions are immutable." }
$prefix = "Wheel-Tuning-$Version"
$artifacts = @("$prefix.zip", "$prefix-Setup.exe", "$prefix-Uninstall.exe")
foreach ($name in $artifacts) {
    if (Test-Path -LiteralPath "$root/outputs/$name") { throw "An output for $Version already exists. Check the version before building." }
}
$dotnetPath = (Get-Command $DotNet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'Install the Windows .NET Framework 4.8 developer tools.' }
if (!$ScratchRoot) {
    $ScratchRoot = "$root/work"
    # The regression suite also tests the *legacy* Framework host. Keep
    # its fixture path short before moving a game into a deep Steam library.
    if ($ScratchRoot.Length -gt 65) { $ScratchRoot = [IO.Path]::GetTempPath() }
}
$base = [IO.Path]::TrimEndingDirectorySeparator((Resolve-Path -LiteralPath $ScratchRoot).ProviderPath)
$id = 'wc-' + [Guid]::NewGuid().ToString('N').Substring(0,10)
$stage = (New-Item -ItemType Directory -Path (Join-Path $base $id)).FullName
$work = "$stage/work"
$products = "$stage/outputs"
$channel = "$stage/channel"
$utf8 = [Text.UTF8Encoding]::new($false)
$changes = [ordered]@{}
$envBefore = @{}
$previousLocation = Get-Location

function Get-CandidateHash([string]$File) { (Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash }
function Copy-CandidateFile([string]$From,[string]$To) {
    if ([IO.File]::GetAttributes($From) -band [IO.FileAttributes]::ReparsePoint) { throw "Refusing linked input $From" }
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($To))
    [IO.File]::Copy($From,$To,$false)
}
function Invoke-CandidateSdk {
    & $dotnetPath @args
    if ($LASTEXITCODE) { throw "SDK command failed with exit code $LASTEXITCODE." }
}
function Update-CandidateSource([string]$Relative,[string]$Find,[string]$Replacement) {
    $name = "work/$Relative"
    $path = "$stage/$name"
    $text = [IO.File]::ReadAllText($path)
    if (!$text.Contains($Find)) { throw "Missing version or digest in $Relative. Check the current source against the channel." }
    if (!$changes.Contains($name)) { $changes[$name] = Get-CandidateHash $path }
    [IO.File]::WriteAllText($path, $text.Replace($Find,$Replacement), $utf8)
}
function Get-SetupResource([Reflection.Assembly]$Package,[string]$Name) {
    $reader = $Package.GetManifestResourceStream($Name)
    if (!$reader) { throw "Missing embedded resource $Name." }
    $bytes = [IO.MemoryStream]::new()
    try { $reader.CopyTo($bytes); return ,$bytes.ToArray() }
    finally { $reader.Dispose(); $bytes.Dispose() }
}

try {
    $sourceAtStart = Get-ProductFingerprint $root
    $prior = & $verify -Stage "$stage/prior"
    if ($prior.Version -cne $old) { throw 'Channel changed before the build.' }
    $previous = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$stage/prior/Wheel-Tuning-$old-Setup.exe"))
    if (!$GameDir) {
        $find = $previous.GetType('WheelSetup.SteamGame',$true).GetMethod('Find',[Reflection.BindingFlags]'Static,NonPublic')
        $GameDir = $find.Invoke($null,$null)
    }
    if (!$GameDir -or !(Test-Path -LiteralPath "$GameDir/MelonLoader/Il2CppAssemblies/Assembly-CSharp.dll")) {
        throw 'Pass -GameDir pointing to over the hill after launching once with MelonLoader 0.7.3 installed.'
    }
    $GameDir = (Resolve-Path -LiteralPath $GameDir).ProviderPath
    foreach ($name in 'HEAD.txt','Wheel-Tuning-Latest.zip','Wheel-Tuning-Update.exe') {
        Copy-CandidateFile "$stage/prior/$name" "$channel/$name"
        if ($name -ne 'Wheel-Tuning-Update.exe') { $changes["channel/$name"] = Get-CandidateHash "$channel/$name" }
    }
    $changes['release/source.json'] = Get-CandidateHash "$root/release/source.json"
    foreach ($path in '.github/release-public.xml','.github/updater.sha256','.github/scripts/Verify-Channel.ps1') {
        Copy-CandidateFile "$root/$path" "$stage/$path"
    }
    foreach ($project in 'WheelTuning','WheelTests','WheelProxyHost','WheelHostEcho','WheelSetup','WheelUninstall','WheelGitHub') {
        foreach ($sub in $project,"$project/tests") {
            $dir = "$root/work/$sub"
            if (!(Test-Path -LiteralPath $dir -PathType Container)) { continue }
            foreach ($file in Get-ChildItem -LiteralPath $dir -File) {
                if ($file.Extension -in '.cs','.csproj','.ps1','.manifest','.tsv','.ico','.md','.xml','.sha256') {
                    Copy-CandidateFile $file.FullName "$work/$sub/$($file.Name)"
                }
            }
        }
    }
    # Extract only the two original, hash-pinned redistributables from the
    # signature-checked setup. No download and no private game files in the ZIP.
    $payloads = @{
        'MelonLoader.x64.zip' = '5B2B2F3D1CD42B59EC886C5BDC2663EDAE87A0097A4F4A8F58C0965A99DDA416'
        'dotnet-runtime-win-x64.zip' = 'C077CCC342C5571CEB7A3C06D1DFBC99B989ED5A6E0F3A0B0B450531C1259615'
    }
    [void][IO.Directory]::CreateDirectory("$work/WheelSetup/payload")
    foreach ($name in $payloads.Keys) {
        $path = "$work/WheelSetup/payload/$name"
        [IO.File]::WriteAllBytes($path,(Get-SetupResource $previous $name))
        if ((Get-CandidateHash $path) -cne $payloads[$name]) { throw "Unexpected dependency $name." }
    }
    $priorHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData((Get-SetupResource $previous 'WheelTuning.dll')))
    foreach ($name in 'WheelTuning/WheelTuning.csproj','WheelTuning/WheelTuningMod.cs','WheelTuning/README.md',
            'WheelSetup/Setup.cs','WheelSetup/Build.ps1','WheelSetup/setup.manifest','WheelSetup/TestSetup.ps1',
            'WheelSetup/tests/SetupTests.cs','WheelUninstall/Build.ps1','WheelUninstall/UninstallWindow.cs',
            'WheelUninstall/TestUninstall.ps1','WheelUninstall/tests/UninstallTests.cs','WheelGitHub/Build.ps1') {
        Update-CandidateSource $name $old $Version
    }
    # Only update the current assertions. The historical 1.3.0 fixtures stay fixed.
    foreach ($pair in @(@('WheelSetup/tests/SetupTests.cs',','),@('WheelUninstall/tests/UninstallTests.cs',', '))) {
        $sep = $pair[1]
        Update-CandidateSource $pair[0] (('new Version(' + ($old.Split('.') -join $sep)) + $sep + '0)') (('new Version(' + ($Version.Split('.') -join $sep)) + $sep + '0)')
    }

    Set-Location -LiteralPath $stage
    foreach ($name in 'DOTNET_CLI_HOME','DOTNET_CLI_TELEMETRY_OPTOUT','DOTNET_NOLOGO','TEMP','TMP') {
        $envBefore[$name] = [Environment]::GetEnvironmentVariable($name,'Process')
    }
    $env:DOTNET_CLI_HOME=$stage
    $env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
    $env:DOTNET_NOLOGO='1'
    $env:TEMP=$stage
    $env:TMP=$stage
    $sdks = @(Invoke-CandidateSdk --list-sdks | Where-Object { $_ -match '^6\.0\.\d+ ' } | ForEach-Object { [version]$_.Split(' ')[0] })
    if (!$sdks.Count) { throw 'Install the x64 .NET 6 SDK or supply its dotnet.exe with -DotNet.' }
    $sdk = ($sdks | Sort-Object -Descending | Select-Object -First 1).ToString()
    [IO.File]::WriteAllText("$stage/global.json",(@{sdk=@{version=$sdk}} | ConvertTo-Json),$utf8)
    [void][IO.Directory]::CreateDirectory("$stage/offline")
    [void][IO.Directory]::CreateDirectory($products)
    $modRoot = (Get-Item -LiteralPath "$work/WheelTuning").FullName
    foreach ($project in 'WheelTests','WheelProxyHost','WheelTuning') {
        Invoke-CandidateSdk restore "$work/$project" --source "$stage/offline" "-p:GameDir=$GameDir"
    }
    Invoke-CandidateSdk run --project "$work/WheelTests" -c Release --no-restore
    Invoke-CandidateSdk run --project "$work/WheelProxyHost" -c Release --no-restore -- --selftest
    Invoke-CandidateSdk build $modRoot -c Release --no-restore "-p:GameDir=$GameDir" "-p:PathMap=$modRoot=/_/WheelTuning" '-p:Deterministic=true'
    $dll = "$modRoot/bin/Release/net6.0/WheelTuning.dll"
    $dllHash = Get-CandidateHash $dll
    if ([Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString() -cne "$Version.0") { throw 'Incorrect built DLL version.' }
    foreach ($name in 'WheelSetup/Build.ps1','WheelSetup/InstallCore.cs') { Update-CandidateSource $name $priorHash $dllHash }
    $zip = [IO.Compression.ZipFile]::Open("$products/$prefix.zip",[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($pair in @(@($dll,'Mods/WheelTuning.dll'),@("$modRoot/README.md",'README.md'),@("$modRoot/TRACTION.md",'TRACTION.md'))) {
            $entry = $zip.CreateEntry($pair[1])
            $entry.LastWriteTime = [DateTimeOffset]'2026-01-01T00:00:00Z'
            $stream = $entry.Open()
            try { $stream.Write([IO.File]::ReadAllBytes($pair[0])) } finally { $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
    foreach ($tool in 'Setup','Uninstall') {
        & "$work/Wheel$tool/Build.ps1" | Out-Host
        Copy-CandidateFile "$work/Wheel$tool/build/$prefix-$tool.exe" "$products/$prefix-$tool.exe"
    }
    $setup = "$products/$prefix-Setup.exe"
    $remove = "$products/$prefix-Uninstall.exe"
    & "$work/WheelSetup/TestSetup.ps1" -Exe $setup
    & "$work/WheelUninstall/TestUninstall.ps1" -Exe $remove -Setup $setup
    & "$work/WheelUninstall/TestUninstall.ps1" -Exe $remove -Setup $setup -LongOnly -LegacyHost

    # Keep the verified updater byte-for-byte. Only the local staging tool is compiled.
    $gitTools = (Get-Item -LiteralPath "$work/WheelGitHub").FullName
    $updater = "$gitTools/build/Wheel-Tuning-Update.exe"
    Copy-CandidateFile "$channel/Wheel-Tuning-Update.exe" $updater
    $pin = [IO.File]::ReadAllText("$gitTools/updater.sha256").Trim()
    if ((Get-CandidateHash $updater) -cne $pin -or
        [IO.File]::ReadAllText("$gitTools/release-public.xml").Trim() -cne [IO.File]::ReadAllText("$stage/.github/release-public.xml").Trim()) {
        throw 'The publisher and channel trust pins disagree.'
    }
    $fixtureRoot = (New-Item -ItemType Directory -Path "$gitTools/qa-local").FullName
    $fixture = Join-Path $fixtureRoot 'Fixture.exe'
    & $compiler /nologo /langversion:5 /target:exe /platform:x64 /define:FIXTURE /r:System.IO.Compression.dll "/out:$fixture" "$gitTools\Fixture.cs" "$gitTools\Channel.cs" "$gitTools\Transport.cs"
    if ($LASTEXITCODE) { throw 'Cannot build the channel regression fixture.' }
    & $fixture $products $updater pull
    if ($LASTEXITCODE) { throw 'Offline channel test failed.' }

    Write-SourceRecord $stage $Version $dll
    & "$gitTools/Stage.ps1" -Outputs $products -Channel $channel
    $verified = & "$stage/.github/scripts/Verify-Channel.ps1" -Stage "$stage/verified"
    if ($verified.Version -cne $Version) { throw 'Unexpected signed version.' }
    $signedSetup = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$stage/verified/$prefix-Setup.exe"))
    Test-SourceRecord $stage $Version (Get-SetupResource $signedSetup 'WheelTuning.dll')
    if ((Get-CandidateHash "$channel/Wheel-Tuning-Update.exe") -cne $pin) { throw 'The updater changed.' }

    # Do not overwrite edits made while the regression fixtures were running.
    $current = & $verify
    if ($current.Version -cne $old -or (Get-ProductFingerprint $root) -cne $sourceAtStart) { throw 'The channel or product changed during the build.' }
    foreach ($path in $changes.Keys) {
        if ((Get-CandidateHash "$root/$path") -cne $changes[$path]) { throw "Concurrent edit to $path. Candidate not applied." }
    }
    foreach ($name in $artifacts) { Copy-CandidateFile "$products/$name" "$root/outputs/$name" }
    # Commit the signed HEAD last. Keep exact originals for rollback within
    # the checkout, even when the scratch directory is on another volume.
    $paths = @($changes.Keys | Where-Object { $_ -notlike 'channel/*' }) + @('channel/Wheel-Tuning-Latest.zip','channel/HEAD.txt')
    $done = [Collections.Generic.List[string]]::new()
    # The channel verifier requires exactly three entries. Rollback copies
    # must stay outside channel/, on the same volume as the checkout.
    $rollback = (New-Item -ItemType Directory -Path "$root/outputs/$id").FullName
    try {
        foreach ($path in $paths) {
            $dest = "$root/$path"
            $temp = "$rollback/new"
            Copy-CandidateFile "$stage/$path" $temp
            if ((Get-CandidateHash $dest) -cne $changes[$path]) { throw "Concurrent edit to $path." }
            [IO.File]::Replace($temp,$dest,"$rollback/$($done.Count).bak")
            $done.Add($path)
        }
        $final = & $verify
        Test-SourceRecord $root $final.Version (Get-SetupResource $signedSetup 'WheelTuning.dll')
    } catch {
        for ($i=$done.Count-1; $i -ge 0; $i--) {
            $path = $done[$i]
            $dest = "$root/$path"
            if ((Get-CandidateHash $dest) -ceq (Get-CandidateHash "$stage/$path")) {
                [IO.File]::Move("$rollback/$i.bak",$dest,$true)
            }
        }
        throw
    }
    for ($i=0; $i -lt $done.Count; $i++) { [IO.File]::Delete("$rollback/$i.bak") }
    [IO.Directory]::Delete($rollback,$false)
    Write-Output "Verified Wheel Tuning $Version locally. Mod SHA-256 $dllHash"
    Write-Output 'Review work/, release/source.json and channel/ on the feature branch. No Git operations were performed.'
} finally {
    Set-Location -LiteralPath $previousLocation.Path
    foreach ($name in $envBefore.Keys) { [Environment]::SetEnvironmentVariable($name,$envBefore[$name],'Process') }
    $resolved = (Resolve-Path -LiteralPath $stage).ProviderPath
    if ([IO.Path]::GetDirectoryName($resolved) -eq $base -and [IO.Path]::GetFileName($resolved) -ceq $id -and
        !([IO.File]::GetAttributes($resolved) -band [IO.FileAttributes]::ReparsePoint)) {
        [IO.Directory]::Delete($resolved,$true)
    }
}
