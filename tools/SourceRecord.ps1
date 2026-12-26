function Get-ProductFingerprint([string]$Root) {
    $items = [Collections.Generic.SortedDictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($project in 'WheelTuning','WheelSetup','WheelUninstall') {
        $folder = Join-Path $Root "work/$project"
        foreach ($file in Get-ChildItem -LiteralPath $folder -File) {
            if ($file.Extension -notin '.cs','.csproj','.manifest','.tsv','.ico' -and $file.Name -ne 'Build.ps1') { continue }
            $bytes = if ($file.Extension -eq '.ico') { ,([IO.File]::ReadAllBytes($file.FullName)) } else {
                ,([Text.Encoding]::UTF8.GetBytes([IO.File]::ReadAllText($file.FullName).Replace("`r`n","`n")))
            }
            $items.Add("work/$project/$($file.Name)", [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)))
        }
    }
    $listing = ($items.Keys | ForEach-Object { $items[$_]+'  '+$_ }) -join "`n"
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($listing)))
}
function Get-RecordText([string]$Version,[string]$SourceHash,[string]$ModHash) {
    "Wheel Tuning build record v1`n$Version`n$SourceHash`n$ModHash`n"
}
function Write-SourceRecord([string]$Root,[string]$Version,[string]$DllPath) {
    $settings=[Security.Cryptography.CspParameters]::new(24)
    $settings.KeyContainerName='WheelTuning-GitHub-stable-v1'
    $settings.Flags=[Security.Cryptography.CspProviderFlags]::UseExistingKey
    $key=[Security.Cryptography.RSACryptoServiceProvider]::new($settings)
    try {
        if ($key.ToXmlString($false) -ne [IO.File]::ReadAllText((Join-Path $Root '.github/release-public.xml')).Trim()) {throw 'The signing key does not match this project.'}
        $source=Get-ProductFingerprint $Root
        $dll=(Get-FileHash -LiteralPath $DllPath).Hash
        $raw=Get-RecordText $Version $source $dll
        $signature=[Convert]::ToBase64String($key.SignData([Text.Encoding]::ASCII.GetBytes($raw),'SHA256'))
        $dir=Join-Path $Root 'release'
        [void][IO.Directory]::CreateDirectory($dir)
        $record=[ordered]@{version=$Version;source=$source;mod=$dll;signature=$signature} | ConvertTo-Json
        [IO.File]::WriteAllText((Join-Path $dir 'source.json'),$record+"`n",[Text.UTF8Encoding]::new($false))
    } finally { $key.Dispose() }
}
function Test-SourceRecord([string]$Root,[string]$Version,[byte[]]$DllBytes) {
    $record=Get-Content -Raw -LiteralPath (Join-Path $Root 'release/source.json') | ConvertFrom-Json
    $source=Get-ProductFingerprint $Root
    $dll=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($DllBytes))
    if ($record.version -cne $Version -or $record.source -cne $source -or $record.mod -cne $dll) { throw 'The packaged build does not match this revision. Rebuild the candidate on the game-equipped Windows machine.' }
    $rsa=[Security.Cryptography.RSA]::Create()
    try {
        $rsa.FromXmlString([IO.File]::ReadAllText((Join-Path $Root '.github/release-public.xml')))
        $raw=[Text.Encoding]::ASCII.GetBytes((Get-RecordText $Version $source $dll))
        if (!$rsa.VerifyData($raw,[Convert]::FromBase64String($record.signature),[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)) {throw 'Invalid build record signature.'}
    } finally { $rsa.Dispose() }
}
