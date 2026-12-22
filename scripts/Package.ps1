#Requires -Version 7.4
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
[xml]$project = Get-Content -LiteralPath (Join-Path $root 'src/SharePointDiff.App/SharePointDiff.App.csproj') -Raw
$version = [string]$project.Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$') { throw 'Invalid release version.' }
# The embedded Windows manifest carries the version too (4 parts); a stale value is caught before anything is built.
[xml]$appManifest = Get-Content -LiteralPath (Join-Path $root 'src/SharePointDiff.App/app.manifest') -Raw
$manifestVersion = ($version -split '-')[0] + '.0'
if ($appManifest.assembly.assemblyIdentity.version -ne $manifestVersion) { throw "app.manifest version must be $manifestVersion." }

# Explicit allowlist: never include settings, caches, project records or unrelated publish output.
$files = @('SharePointDiff.exe', 'README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'docs/Verification.md', 'samples/settings.example.json', "docs/releases/v$version.md")
$notes = Join-Path $root "docs/releases/v$version.md"
if (-not (Test-Path -LiteralPath $notes -PathType Leaf)) { throw "Release notes are missing: $notes" }
# The report is embedded in the EXE, so a result that is still missing would be published as missing.
$report = Get-Content -LiteralPath (Join-Path $root 'docs/Verification.md') -Raw
$section = [regex]::Match($report, '(?ms)^## ' + [regex]::Escape($version) + '(?![\w.-]).*?(?=^## |\z)')
if (-not $section.Success) { throw "docs/Verification.md has no section for $version." }
if ($section.Value -cmatch 'PENDING') { throw "docs/Verification.md still has PENDING results for $version." }
$output = Join-Path $root "dist/v$version"
$name = "SharePointDiff-$version-win-x64.zip"
$destination = Join-Path $output $name
# Checked before publishing, so an existing release never causes publish\win-x64 to be rebuilt for nothing.
if (Test-Path -LiteralPath $destination) { throw "Package already exists; review it before rebuilding: $destination" }
& (Join-Path $PSScriptRoot 'Publish.ps1')

$published = Join-Path $root 'publish/win-x64'
foreach ($relative in $files) {
    if (-not (Test-Path -LiteralPath (Join-Path $published $relative) -PathType Leaf)) { throw "Package file is missing: $relative" }
}
[IO.Directory]::CreateDirectory($output) | Out-Null
$temporary = Join-Path $output ('.package-' + [Guid]::NewGuid().ToString('N') + '.tmp')

try {
    $archive = [IO.Compression.ZipFile]::Open($temporary, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($relative in $files) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $published $relative), $relative, [IO.Compression.CompressionLevel]::SmallestSize) | Out-Null
        }
    } finally { $archive.Dispose() }

    $archive = [IO.Compression.ZipFile]::OpenRead($temporary)
    try {
        if ($archive.Entries.Count -ne $files.Count) { throw 'Unexpected package entry count.' }
        $entry = $archive.GetEntry('SharePointDiff.exe')
        $stream = $entry.Open()
        try { $insideHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
        finally { $stream.Dispose() }
        if ($insideHash -ne (Get-FileHash -LiteralPath (Join-Path $published 'SharePointDiff.exe') -Algorithm SHA256).Hash) { throw 'Packaged executable does not match the published build.' }
    } finally { $archive.Dispose() }

    [IO.File]::Move($temporary, $destination)
    $hash = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash.ToLowerInvariant()
    $standalone = Join-Path $output 'SharePointDiff.exe'
    Copy-Item -LiteralPath (Join-Path $published 'SharePointDiff.exe') -Destination $standalone
    $exeHash = (Get-FileHash -LiteralPath $standalone -Algorithm SHA256).Hash.ToLowerInvariant()
    $encoding = [Text.UTF8Encoding]::new($false)
    $newline = [Environment]::NewLine
    [IO.File]::WriteAllText((Join-Path $output 'SHA256SUMS.txt'), "$hash  $name$newline$exeHash  SharePointDiff.exe$newline", $encoding)
    $sizes = "EXE $((Get-Item $standalone).Length) bytes | ZIP $((Get-Item $destination).Length) bytes"
    [IO.File]::WriteAllText((Join-Path $output 'RELEASE.md'), (Get-Content -LiteralPath $notes -Raw) + "$newline$sizes$newline", $encoding)
    Write-Output $destination
    Write-Output (Join-Path $output 'SHA256SUMS.txt')
} finally {
    if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
}
