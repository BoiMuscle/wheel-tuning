param([Parameter(Mandatory)][string]$Fixture)
. "$PSScriptRoot/Fixture.ps1"
$verify = "$Fixture/.github/scripts/Verify-Channel.ps1"
$head = "$Fixture/channel/HEAD.txt"
$keyFile = "$Fixture/.github/release-public.xml"
$pinFile = "$Fixture/.github/updater.sha256"
$zipPath = "$Fixture/channel/Wheel-Tuning-Latest.zip"
$original = [IO.File]::ReadAllBytes($zipPath)
$official = [IO.File]::ReadAllText($head)

function Test-InvalidText([string]$Path, [string]$Content, [string]$Reason) {
    $before = [IO.File]::ReadAllBytes($Path)
    try {
        [IO.File]::WriteAllText($Path, $Content)
        Assert-Rejected { & $verify } $Reason
    } finally { [IO.File]::WriteAllBytes($Path, $before) }
}

Test-InvalidText $head ($official.Replace("`n","`r`n")) 'ASCII'
Test-InvalidText $head $official.TrimEnd() 'manifest'
Test-InvalidText $head ($official.Replace($releaseVersion, "0$releaseVersion")) 'manifest'
Test-InvalidText $head ($official.Replace($releaseVersion, '65535.4.0')) '65534'
$altered = if ($releaseVersion -ceq '1.5.0') { '1.6.0' } else { '1.5.0' }
Test-InvalidText $head ($official.Replace($releaseVersion, $altered)) 'signature'
Test-InvalidText $head ($official.Replace('Setup ', 'Setup 0')) 'signature'
Test-InvalidText $head ([string][char]0xfeff + $official) 'ASCII'
Test-InvalidText $keyFile ([IO.File]::ReadAllText($keyFile).Replace('AQAB','AQAC')) 'public release key'
Test-InvalidText $pinFile ('a' * 64) 'Updater does not match'
Test-InvalidText $pinFile ('a' * 63) 'Invalid updater hash'
$extra = "$Fixture/channel/other.txt"
try {
    [IO.File]::WriteAllText($extra, 'extra')
    Assert-Rejected { & $verify } 'Expected exactly'
} finally { [IO.File]::Delete($extra) }

function Test-InvalidArchive([string]$Case, [string]$Reason) {
    try {
        $arc = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Update)
        try {
            $name = "Wheel-Tuning-$releaseVersion-Uninstall.exe"
            $item = $arc.GetEntry($name)
            switch ($Case) {
                'symlink'        { $item.ExternalAttributes = -1610612736 }
                'traversal'      { $item.Delete(); $null = $arc.CreateEntry('../Uninstall.exe') }
                'duplicate'      { $item.Delete(); $null = $arc.CreateEntry('HEAD.txt') }
                'bad length'     { $item.Delete(); $null = $arc.CreateEntry($name) }
                'extra entry'    { $null = $arc.CreateEntry('spare') }
                'altered exe'    { $s = $item.Open(); try { $s.WriteByte(0) } finally { $s.Dispose() } }
                'altered header' { $s = $arc.GetEntry('HEAD.txt').Open(); try { $s.WriteByte(0) } finally { $s.Dispose() } }
            }
        } finally { $arc.Dispose() }
        Assert-Rejected { & $verify } $Reason
    } finally { [IO.File]::WriteAllBytes($zipPath, $original) }
}
Test-InvalidArchive 'symlink' 'non-file'
Test-InvalidArchive 'traversal' 'Unexpected'
Test-InvalidArchive 'duplicate' 'duplicate|size'
Test-InvalidArchive 'bad length' 'Incorrect size'
Test-InvalidArchive 'extra entry' 'three ZIP members'
Test-InvalidArchive 'altered exe' 'Hash mismatch'
Test-InvalidArchive 'altered header' 'Hash mismatch'
$null = & $verify
Write-Host "PASS $($mock.Checks) malformed-channel checks and verified the original release."
