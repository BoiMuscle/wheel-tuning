[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$file = Join-Path $PSScriptRoot 'release-public.xml'
if (Test-Path -LiteralPath $file) { throw 'A trust anchor already exists. Provision a fresh project copy on the new signing PC.' }
$settings = [Security.Cryptography.CspParameters]::new(24)
$settings.KeyContainerName = 'WheelTuning-GitHub-stable-v1'
$settings.Flags = [Security.Cryptography.CspProviderFlags]::UseNonExportableKey
$key = [Security.Cryptography.RSACryptoServiceProvider]::new(3072, $settings)
try {
    $key.PersistKeyInCsp = $true
    if ($key.KeySize -ne 3072 -or $key.CspKeyContainerInfo.Exportable) { throw 'The user signing key is not suitable.' }
    [IO.File]::WriteAllText($file, $key.ToXmlString($false), [Text.Encoding]::ASCII)
    Get-FileHash -LiteralPath $file -Algorithm SHA256
} finally { $key.Dispose() }
