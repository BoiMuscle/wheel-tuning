[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$payload = Join-Path (Split-Path -Parent $root) 'WheelSetup/payload'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$rows = New-Object 'System.Collections.Generic.List[string]'
$archives = @(
    @{ Name='MelonLoader.x64.zip'; Prefix=''; Hash='5B2B2F3D1CD42B59EC886C5BDC2663EDAE87A0097A4F4A8F58C0965A99DDA416' },
    @{ Name='dotnet-runtime-win-x64.zip'; Prefix='MelonLoader\Dependencies\dotnet\'; Hash='C077CCC342C5571CEB7A3C06D1DFBC99B989ED5A6E0F3A0B0B450531C1259615' }
)
foreach ($item in $archives) {
    $file = Join-Path $payload $item.Name
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $item.Hash) { throw ('Unexpected archive ' + $item.Name) }
    $archive = [IO.Compression.ZipFile]::OpenRead($file)
    try {
        foreach ($entry in $archive.Entries) {
            if (!$entry.Name) { continue }
            $relative = $item.Prefix + $entry.FullName.Replace('/','\')
            $stream = $entry.Open()
            $algorithm = [Security.Cryptography.SHA256]::Create()
            try { $hash = [BitConverter]::ToString($algorithm.ComputeHash($stream)).Replace('-','') }
            finally { $algorithm.Dispose(); $stream.Dispose() }
            $rows.Add($hash + [char]9 + $relative)
        }
    } finally { $archive.Dispose() }
}
$rows.Sort([StringComparer]::Ordinal)
$out = Join-Path $root 'WheelPayload.tsv'
[IO.File]::WriteAllText($out, [string]::Join([char]10, $rows) + [char]10, [Text.UTF8Encoding]::new($false))
Write-Output ($rows.Count.ToString() + ' files, SHA256 ' + (Get-FileHash -LiteralPath $out).Hash)
