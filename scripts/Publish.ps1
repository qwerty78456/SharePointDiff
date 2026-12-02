#Requires -Version 7.0
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    dotnet restore SharePointDiff.sln --locked-mode
    if ($LASTEXITCODE -ne 0) { throw 'Dependency restore failed.' }
    dotnet build SharePointDiff.sln -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    if (-not $SkipTests) {
        dotnet test tests/SharePointDiff.Tests -c Release --no-build --no-restore
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed. Nothing published.' }
    }
    dotnet publish src/SharePointDiff.App -c Release -r win-x64 --self-contained true --no-restore -o publish/win-x64
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
    foreach ($document in @('README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md')) {
        Copy-Item -LiteralPath (Join-Path $root $document) -Destination (Join-Path $root "publish/win-x64/$document") -Force
    }
    $assets = Get-Content src/SharePointDiff.App/obj/project.assets.json -Raw | ConvertFrom-Json -AsHashtable
    $dependencies = @($assets.project.frameworks.Values | ForEach-Object { $_.downloadDependencies })
    $runtime = $dependencies | Where-Object name -eq 'Microsoft.NETCore.App.Runtime.win-x64' | Select-Object -First 1
    $version = $runtime.version.Trim('[', ']').Split(',')[0].Trim()
    $notice = $assets.packageFolders.Keys | ForEach-Object {
        Join-Path $_ "microsoft.netcore.app.runtime.win-x64/$version/THIRD-PARTY-NOTICES.TXT"
    } | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
    if (!$notice) { throw "Missing notices for bundled runtime $version." }
    Add-Content -LiteralPath publish/win-x64/THIRD-PARTY-NOTICES.md -Value (Get-Content -LiteralPath $notice -Raw) -Encoding utf8NoBOM
    foreach ($folder in @('docs', 'samples')) {
        Copy-Item -LiteralPath (Join-Path $root $folder) -Destination (Join-Path $root 'publish/win-x64') -Recurse -Force
    }
    Write-Output (Join-Path $root 'publish/win-x64/SharePointDiff.exe')
} finally { Pop-Location }
