#Requires -Version 7.2
# With no arguments this performs local, offline verification only.
[CmdletBinding()]
param([string]$Stage)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath("$PSScriptRoot/../..")
$channel = Join-Path $root 'channel'

function Assert-RegularFile([string]$Path, [long]$Limit) {
    $item = Get-Item -LiteralPath $Path -Force
    if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        $item.Length -le 0 -or $item.Length -gt $Limit) { throw "Invalid file or size at $Path." }
}

function Read-Ascii([string]$Path, [long]$Limit) {
    Assert-RegularFile $Path $Limit
    $text = [Text.Encoding]::Latin1.GetString([IO.File]::ReadAllBytes($Path))
    if ($text -cmatch '[^\x20-\x7e\n]') { throw "Expected ASCII with LF endings at $Path." }
    return $text
}

function Get-Digest([byte[]]$Data) {
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Data))
}

$expected = @('HEAD.txt', 'Wheel-Tuning-Latest.zip', 'Wheel-Tuning-Update.exe')
$folder = Get-Item -LiteralPath $channel -Force
$entries = @(Get-ChildItem -LiteralPath $channel -Force)
if (!$folder.PSIsContainer -or ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
    $entries.Count -ne 3 -or @($entries | Where-Object { $_.Name -cnotin $expected }).Count) {
    throw 'Expected exactly HEAD.txt, Wheel-Tuning-Latest.zip and Wheel-Tuning-Update.exe in channel/.'
}

$manifest = Read-Ascii "$channel/HEAD.txt" 4095
$lines = $manifest.Split("`n")
if ($lines.Length -ne 6 -or $lines[5] -cne '' -or $lines[0] -cne 'Wheel Tuning stable v1' -or
    $lines[1] -cnotmatch '^(0|[1-9][0-9]{0,4})(\.(0|[1-9][0-9]{0,4})){2}$') {
    throw 'Invalid signed manifest format or version.'
}
$version = $lines[1]
foreach ($part in $version.Split('.')) {
    if ([int]$part -gt 65534) { throw 'Version component exceeds 65534.' }
}
$signed = [Text.Encoding]::ASCII.GetBytes(($lines[0..3] -join "`n") + "`n")
$signature = [Convert]::FromBase64String($lines[4])
if ([Convert]::ToBase64String($signature) -cne $lines[4]) { throw 'Noncanonical signature.' }
$key = Join-Path $root '.github/release-public.xml'
$xml = Read-Ascii $key 4096
if ((Get-FileHash -LiteralPath $key -Algorithm SHA256).Hash -cne
    'A98410E9338C4F7FD9DB265DDB11DCE35FC176E7F5A39F4E2213BED2A644FFB2') {
    throw 'Unexpected public release key.'
}
$rsa = [Security.Cryptography.RSA]::Create()
try {
    $rsa.FromXmlString($xml)
    if (!$rsa.VerifyData($signed, $signature, [Security.Cryptography.HashAlgorithmName]::SHA256,
            [Security.Cryptography.RSASignaturePadding]::Pkcs1)) { throw 'Invalid HEAD.txt signature.' }
} finally { $rsa.Dispose() }

$updaterHash = Read-Ascii "$root/.github/updater.sha256" 65
if ($updaterHash -cnotmatch '\A[0-9A-Fa-f]{64}\n?\z') { throw 'Invalid updater hash pin.' }
Assert-RegularFile "$channel/Wheel-Tuning-Update.exe" 8MB
if ((Get-FileHash -LiteralPath "$channel/Wheel-Tuning-Update.exe" -Algorithm SHA256).Hash -ne
    $updaterHash.TrimEnd()) { throw 'Updater does not match .github/updater.sha256.' }

# Match exact names and byte counts before decompressing. Read at most one
# byte beyond the signed size. Never use paths supplied by a ZIP for writes.
$manifestBytes = [Text.Encoding]::ASCII.GetBytes($manifest)
$spec = [ordered]@{
    'HEAD.txt' = @{ Size = $manifestBytes.Length; Hash = Get-Digest $manifestBytes }
}
foreach ($kind in 'Setup', 'Uninstall') {
    $index, $limit = if ($kind -eq 'Setup') { 2, 128MB } else { 3, 8MB }
    if ($lines[$index] -cnotmatch "^$kind ([1-9][0-9]{0,8}) ([0-9A-F]{64})$" -or
        [long]$Matches[1] -gt $limit) { throw "Invalid $kind descriptor." }
    $spec["Wheel-Tuning-$version-$kind.exe"] = @{ Size = [int]$Matches[1]; Hash = $Matches[2] }
}

$archive = Join-Path $channel 'Wheel-Tuning-Latest.zip'
Assert-RegularFile $archive (144MB - 1)
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
$verified = @{}
try {
    if ($zip.Entries.Count -ne 3) { throw 'Expected exactly three ZIP members.' }
    foreach ($member in $zip.Entries) {
        $name = $member.FullName
        if ($name -cnotin $spec.Keys -or $verified.ContainsKey($name) -or
            ($member.ExternalAttributes -band 0x410) -or (($member.ExternalAttributes -shr 16) -band 0xf000) -notin 0, 0x8000) {
            throw 'Unexpected, duplicate or non-file ZIP entry.'
        }
        $file = $spec[$name]
        if ($member.Length -ne $file.Size) { throw "Incorrect size for $name." }
        $reader = [IO.BinaryReader]::new($member.Open())
        try { $data = $reader.ReadBytes($file.Size + 1) } finally { $reader.Dispose() }
        if ($data.Length -ne $file.Size -or (Get-Digest $data) -cne $file.Hash) {
            throw "Hash mismatch for $name."
        }
        $verified[$name] = $data
    }
} finally { $zip.Dispose() }

if ($Stage) {
    $Stage = [IO.Path]::GetFullPath($Stage)
    if (Test-Path -LiteralPath $Stage) { throw 'Release staging path must be new.' }
    $null = New-Item -ItemType Directory -Path $Stage
    foreach ($name in $spec.Keys) { [IO.File]::WriteAllBytes((Join-Path $Stage $name), $verified[$name]) }
    foreach ($name in $expected[1..2]) { [IO.File]::Copy("$channel/$name", "$Stage/$name") }
}
[pscustomobject]@{ Version = $version; Tag = "v$version"; Stage = $Stage }
