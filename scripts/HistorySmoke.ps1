#Requires -Version 7.4
param([Parameter(Mandatory)][string]$Exe)
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $Exe).Path
$repo = Split-Path -Parent $PSScriptRoot
$run = Join-Path $repo ('tmp/history-smoke-' + [Guid]::NewGuid().ToString('N'))
$binary = [IO.Directory]::CreateDirectory((Join-Path $run 'application')).FullName
$exePath = Join-Path $binary 'SharePointDiff.exe'
Copy-Item -LiteralPath $source -Destination $exePath
$folder = [IO.Directory]::CreateDirectory((Join-Path $run 'catalogs')).FullName
$mirror = [IO.Directory]::CreateDirectory((Join-Path $run 'mirror')).FullName
$profile = @{ Name = 'Kỹ thuật'; TenantId = 'contoso.onmicrosoft.com'; ClientId = '11111111-1111-1111-1111-111111111111'; Id = [Guid]::NewGuid() }
$entry = @{ Id = [Guid]::NewGuid(); Site = 'https://contoso.sharepoint.com/sites/test'; Root = $mirror; ProfileId = $profile.Id; Visited = [DateTimeOffset]::UtcNow.ToString('o')
    Libraries = @(@{ Id = 'a'; Title = 'Thiết kế' }, @{ Id = 'b'; Title = 'Meetings' }); Included = @('a','b') }
$profiles = Join-Path $folder 'profiles.json'
$history = Join-Path $folder 'history.json'
$legacy = Join-Path $folder 'settings.json'
@{ Profiles = @($profile); SiteUrl = $entry.Site; LocalRoot = $mirror } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $legacy -Encoding utf8NoBOM
[IO.Directory]::CreateDirectory((Join-Path $folder 'msal')) | Out-Null
$extraction = Join-Path $run 'bundle'
# Opening the window (and its technical-information window) must not create, rewrite or repair any catalog file.
function Get-CatalogState { (Get-ChildItem -LiteralPath $folder -Recurse -Force | ForEach-Object { [IO.Path]::GetRelativePath($folder, $_.FullName) + '|' + $_.Length + '|' + $_.LastWriteTimeUtc.Ticks } | Sort-Object) -join ';' }
# $Also: a further condition on the check file.
function Invoke-Window($Name, $ProfileCount, $HistoryCount, $Issues, [scriptblock]$Also = { $true }) {
    $state = Get-CatalogState
    $output = Join-Path $run $Name
    $process = Start-Process -FilePath $exePath -ArgumentList @('--gui','--ui-smoke',('"' + $output + '"')) -WindowStyle Hidden -PassThru -Environment @{
        SPDIFF_SETTINGS_PATH = Join-Path $folder 'preferences.json'
        DOTNET_BUNDLE_EXTRACT_BASE_DIR = $extraction
    }
    if (-not $process.WaitForExit(60000)) { $process.Kill($true); throw "$Name timed out" }
    $result = Get-Content -LiteralPath (Join-Path $output 'history-checks.json') -Raw | ConvertFrom-Json
    if ($process.ExitCode -ne 0 -or !$result.Passed -or $result.Profiles -ne $ProfileCount -or $result.History -ne $HistoryCount -or
        $result.Issues.Count -ne $Issues -or $result.CompareEnabledAfterOpen -or
        ($HistoryCount -gt 0 -and ($result.Site -ne $entry.Site -or $result.Root -ne $mirror)) -or
        ($HistoryCount -eq 0 -and ($result.Site -or $result.Root)) -or
        ($ProfileCount -eq 0 -and $result.SelectedProfile -ne -1) -or !(& $Also $result) -or
        !$result.BundledCoreLibrary -or !$result.WpfNative.StartsWith(($extraction + '\'), [StringComparison]::OrdinalIgnoreCase)) {
        throw ("$Name failed. " + ($result | ConvertTo-Json))
    }
    if ((Get-CatalogState) -ne $state) { throw "$Name changed the catalogs folder" }
    Write-Host "PASS $Name (bundled .NET/WPF, profiles=$ProfileCount, history=$HistoryCount, issues=$Issues)"
}
Invoke-Window 'empty' 0 0 0
if ((Test-Path -LiteralPath $profiles) -or (Test-Path -LiteralPath $history)) { throw 'Opening the window created catalogs' }
@{ Version=1; DefaultId=$profile.Id; Profiles=@($profile) } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $profiles -Encoding utf8NoBOM
Invoke-Window 'profiles-only' 1 0 0
@{ Version=1; Entries=@($entry) } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $history -Encoding utf8NoBOM
Invoke-Window 'both' 1 1 0
Move-Item -LiteralPath $profiles -Destination (Join-Path $folder 'saved-profiles.json')
Invoke-Window 'history-only' 0 1 0
Set-Content -LiteralPath $profiles -Value '{broken' -Encoding utf8NoBOM
Invoke-Window 'damaged-profiles' 0 1 1
Move-Item -LiteralPath $profiles -Destination (Join-Path $folder 'invalid-profiles.json')
Move-Item -LiteralPath (Join-Path $folder 'saved-profiles.json') -Destination $profiles
$rules = Join-Path $folder 'skip-folders.json'
Set-Content -LiteralPath $rules -Value '{broken' -Encoding utf8NoBOM
Invoke-Window 'damaged-rules' 1 1 1 { param($r) $r.FallbackAfterCompare }
Remove-Item -LiteralPath $rules
# The Compare of the last run left a data folder beside the mirror. The only profile is not the one this connection was made with.
$entry.ProfileId = [Guid]::NewGuid()
@{ Version=1; Entries=@($entry) } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $history -Encoding utf8NoBOM
Invoke-Window 'other-profile' 1 1 0 { param($r) $r.SelectedProfile -eq -1 -and $r.ProfileChoice -and $r.ReportsFolder -and $r.LastChecked }
Set-Content -LiteralPath $history -Value '{broken' -Encoding utf8NoBOM
Invoke-Window 'damaged-history' 1 0 1
$writers = [IO.Directory]::CreateDirectory((Join-Path $run 'writers')).FullName
$state = [IO.Directory]::CreateDirectory((Join-Path $writers 'catalogs')).FullName
$isolated = @{ SPDIFF_SETTINGS_PATH = Join-Path $state 'preferences.json' }
[IO.File]::WriteAllText((Join-Path $writers 'exercise-profile-save'), '')
function Wait-Marker($Name) {
    $deadline = [datetime]::UtcNow.AddSeconds(15)
    while (!(Test-Path -LiteralPath (Join-Path $writers $Name))) {
        if ([datetime]::UtcNow -gt $deadline) { throw "Writer timed out waiting for $Name" }
        Start-Sleep -Milliseconds 25
    }
}
$desktop = Start-Process $exePath -ArgumentList @('--gui','--ui-smoke',('"' + $writers + '"')) -WindowStyle Hidden -PassThru -Environment $isolated
try {
    Wait-Marker 'ready'
    $lease = [IO.File]::Open((Join-Path $state 'profiles.json.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
    try {
        [IO.File]::WriteAllText((Join-Path $writers 'go'), '')
        Wait-Marker 'saving'
        $cli = Start-Process $exePath -ArgumentList @('profile','add','CLI','--tenant','contoso.onmicrosoft.com','--client-id',$profile.ClientId) -WindowStyle Hidden -PassThru -Environment $isolated
        Start-Sleep -Milliseconds 150
    } finally { $lease.Dispose() }
    if (!$cli.WaitForExit(15000) -or $cli.ExitCode -ne 0 -or !$desktop.WaitForExit(15000) -or $desktop.ExitCode -ne 0) { throw 'Concurrent writer failed' }
    $names = (Get-Content (Join-Path $state 'profiles.json') -Raw | ConvertFrom-Json).Profiles.Name
    if ($names.Count -ne 2 -or $names -notcontains 'CLI' -or $names -notcontains 'Desktop writer') { throw 'Concurrent writes lost a profile' }
    Write-Host 'PASS concurrent desktop and CLI profile save'
} finally { if (!$desktop.HasExited) { $desktop.Kill($true) } }
if (@(Get-ChildItem -LiteralPath $binary -File).Count -ne 1) { throw 'Unexpected files beside the executable' }
Write-Host "Evidence: $run"
