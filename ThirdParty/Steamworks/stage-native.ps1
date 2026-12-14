[CmdletBinding()]
param(
    [string]$SourceArchive,
    [string]$NativeRoot = $env:LUMORA_NATIVE_ROOT
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($NativeRoot)) {
    $NativeRoot = Join-Path $PSScriptRoot '../../../LumoraBuildCache/native'
}
$NativeRoot = [IO.Path]::GetFullPath($NativeRoot)
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..')).TrimEnd('\', '/')
if ($NativeRoot.TrimEnd('\', '/') -eq $repo -or $NativeRoot.StartsWith($repo + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Steam native files belong in an external cache.'
}
$commit = 'a2fc889ab2672981ec3e6225d551d86ce6923121'
$url = 'https://codeload.github.com/rlabrecque/Steamworks.NET/zip/' + $commit
$archiveHash = 'EDA466E6A0D7AA488DC77988F01604C79169B33E5EAFCE37328B1D70BE207327'
$hash = '025A42FE02A40411429BC6AFA7FF0092547408B03BF57D89DA68413FAED80176'

# newer SDKs dropped getters this binding calls during init; keep the release pair together - xlinka
if ([string]::IsNullOrWhiteSpace($SourceArchive)) {
    $SourceArchive = Join-Path $NativeRoot ('steamworks/downloads/Steamworks.NET-' + $commit + '.zip')
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($SourceArchive)) | Out-Null
    if (!(Test-Path -LiteralPath $SourceArchive)) {
        $temporary = $SourceArchive + '.part'
        Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $temporary
        if ((Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash -ne $archiveHash) { throw 'Steamworks.NET archive checksum mismatch.' }
        Move-Item -LiteralPath $temporary -Destination $SourceArchive
    }
}
if ((Get-FileHash -LiteralPath $SourceArchive -Algorithm SHA256).Hash -ne $archiveHash) { throw 'Steamworks.NET archive checksum mismatch.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($SourceArchive)
try {
    $entry = $archive.GetEntry('Steamworks.NET-' + $commit + '/com.rlabrecque.steamworks.net/Plugins/steam_api.bundle/Contents/MacOS/libsteam_api.dylib')
    if ($null -eq $entry -or $entry.Length -ne 610384) { throw 'Matching Mac Steam library is missing from the archive.' }
    $inputStream = $entry.Open()
    $outputStream = [IO.MemoryStream]::new()
    try { $inputStream.CopyTo($outputStream); $bytes = $outputStream.ToArray() }
    finally { $inputStream.Dispose(); $outputStream.Dispose() }
}
finally { $archive.Dispose() }
$sha = [Security.Cryptography.SHA256]::Create()
try { $actual = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '') }
finally { $sha.Dispose() }
if ($actual -ne $hash) { throw 'Mac Steam library checksum mismatch.' }

function Read-BigEndianUInt32([byte[]]$Data, [int]$Offset) {
    if ($Offset -lt 0 -or $Offset -gt $Data.Length - 4) { throw 'Truncated Mach-O header.' }
    return [uint32]([uint32]$Data[$Offset] * 16777216 + [uint32]$Data[$Offset + 1] * 65536 +
        [uint32]$Data[$Offset + 2] * 256 + [uint32]$Data[$Offset + 3])
}

if ((Read-BigEndianUInt32 $bytes 0) -ne [uint32]3405691582) {
    throw 'Expected a universal Mac Steam library containing x86_64 and arm64.'
}
$count = Read-BigEndianUInt32 $bytes 4
if ($count -lt 2 -or $count -gt 16) { throw 'Invalid Mach-O architecture count.' }
$architectures = @{}
for ($index = 0; $index -lt $count; $index++) {
    $header = 8 + $index * 20
    $cpu = Read-BigEndianUInt32 $bytes $header
    $offset = Read-BigEndianUInt32 $bytes ($header + 8)
    $size = Read-BigEndianUInt32 $bytes ($header + 12)
    if ($size -lt 32 -or $offset -gt $bytes.Length - $size -or
        [BitConverter]::ToUInt32($bytes, $offset) -notin @([uint32]4277009102, [uint32]4277009103) -or
        [BitConverter]::ToUInt32($bytes, $offset + 4) -ne $cpu) {
        throw 'Invalid Mach-O architecture slice.'
    }
    $architectures[$cpu] = $true
}
if (!$architectures.ContainsKey([uint32]16777223) -or !$architectures.ContainsKey([uint32]16777228)) {
    throw 'The Mac Steam library must contain both x86_64 and arm64.'
}

foreach ($rid in @('osx-x64', 'osx-arm64')) {
    $directory = Join-Path $NativeRoot ('steamworks/' + $rid)
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    $destination = Join-Path $directory 'libsteam_api.dylib'
    if (Test-Path -LiteralPath $destination) {
        $previousHash = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash
        if ($previousHash -ne $hash) {
            throw "Refusing to replace a different Steam library: $destination"
        }
    }
    if (!(Test-Path -LiteralPath $destination) -or (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne $hash) {
        $temporary = $destination + '.part'
        $stream = [IO.File]::Open($temporary, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
        try { $stream.Write($bytes, 0, $bytes.Length) }
        finally { $stream.Dispose() }
        if ((Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash -ne $hash) { throw "Steam library copy verification failed: $temporary" }
        Move-Item -LiteralPath $temporary -Destination $destination -Force
    }
    $manifest = [ordered]@{ rid = $rid; release = '2024.8.0'; commit = $commit; source_url = $url; archive_sha256 = $archiveHash; native_sha256 = $hash }
    [IO.File]::WriteAllText((Join-Path $directory 'manifest.json'), ($manifest | ConvertTo-Json) + "`n", [Text.UTF8Encoding]::new($false))
    Write-Output "$rid $hash $destination"
}
