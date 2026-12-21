#Requires -Version 7.4
param([string]$Exe = (Join-Path $PSScriptRoot '../publish/win-x64/SharePointDiff.exe'))

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$exePath = (Resolve-Path -LiteralPath $Exe).Path
$run = Join-Path (Split-Path $PSScriptRoot -Parent) ('tmp/cli-smoke-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($run) | Out-Null
$previousSettings = $env:SPDIFF_SETTINGS_PATH
$env:SPDIFF_SETTINGS_PATH = Join-Path $run 'preferences.json' # only the folder is used

function Assert-Check([bool]$Passed, [string]$Name) {
    if (-not $Passed) { throw "CLI smoke failed: $Name" }
    Write-Host "PASS $Name"
}

try {
    $binary = [IO.File]::ReadAllBytes($exePath)
    $pe = [BitConverter]::ToInt32($binary, 0x3c)
    Assert-Check ([BitConverter]::ToUInt16($binary, $pe + 24 + 68) -eq 3) 'published EXE uses console subsystem'
    $manifest = [Text.Encoding]::ASCII.GetString($binary)
    Assert-Check ($manifest.Contains('<consoleAllocationPolicy') -and $manifest.Contains('>detached</consoleAllocationPolicy>')) 'Explorer console policy is embedded'
    # The single-file EXE holds this manifest more than once (apphost and bundled DLL); every copy must carry the file version.
    $identities = @([regex]::Matches($manifest, 'assemblyIdentity version="([0-9.]+)" name="SharePointDiff\.App"') | ForEach-Object { $_.Groups[1].Value })
    $fileVersion = (Get-Item -LiteralPath $exePath).VersionInfo.FileVersion
    Assert-Check ($identities.Count -gt 0 -and @($identities | Where-Object { $_ -ne $fileVersion }).Count -eq 0) "embedded manifest version matches $fileVersion"

    $usage = & $exePath --help | Out-String
    Assert-Check ($LASTEXITCODE -eq 0 -and $usage.Contains('compare') -and $usage -notmatch '[^\x00-\x7f]') 'PowerShell help is English ASCII'
    $usage = & $exePath | Out-String
    Assert-Check ($LASTEXITCODE -eq 0 -and $usage.Contains('Usage:')) 'no arguments and piped output show console help'

    $name = 'Hồ sơ thử 東京'
    $client = '11111111-1111-1111-1111-111111111111'
    $added = & $exePath profile add $name --tenant contoso.onmicrosoft.com --client-id $client --format json | ConvertFrom-Json -AsHashtable
    Assert-Check ($LASTEXITCODE -eq 0 -and $added.data.name -ceq $name) 'PowerShell passes Unicode arguments with spaces'
    & $exePath profile add Other --tenant contoso.onmicrosoft.com --client-id $client | Out-Null
    Assert-Check ($LASTEXITCODE -eq 0) 'create a second profile'
    & $exePath profile use Other | Out-Null
    Assert-Check ($LASTEXITCODE -eq 0) 'choose a default profile'
    $profilesFile = Join-Path $run 'profile-list-output.json'
    & $exePath profile list --format json > $profilesFile
    $raw = Get-Content -LiteralPath $profilesFile -Raw
    $listed = $raw | ConvertFrom-Json -AsHashtable
    Assert-Check ($LASTEXITCODE -eq 0 -and $raw -notmatch '[^\x00-\x7f]' -and $listed.schemaVersion -eq 1 -and
        ($listed.data | Where-Object isDefault).profile.name -ceq 'Other' -and $listed.data[0].profile.name -ceq $name) 'JSON redirects cleanly and preserves Unicode'

    $bad = & $exePath compare --unknown --format json | ConvertFrom-Json -AsHashtable
    Assert-Check ($LASTEXITCODE -eq 2 -and $bad.exitCode -eq 2 -and $bad.error.code -eq 'InvalidArguments') 'PowerShell waits for CLI and receives the exit code'
    $ask = & $exePath apply --overwrite ask --format json | ConvertFrom-Json -AsHashtable
    Assert-Check ($LASTEXITCODE -eq 2 -and $ask.error.reason.Contains('interactive terminal')) 'piped apply cannot ask for approval or open sign-in'

    Push-Location -LiteralPath (Split-Path -Parent $exePath)
    try {
        # .\ works even where NoDefaultCurrentDirectoryInExePath stops CMD from searching the current folder.
        $cmdOutput = @(cmd.exe /d /v:on /c '.\SharePointDiff.exe compare --unknown --format json & echo Exit=!errorlevel!')
        $cmdResult = $cmdOutput[0] | ConvertFrom-Json -AsHashtable
        Assert-Check ($cmdResult.error.code -eq 'InvalidArguments' -and $cmdOutput[-1] -eq 'Exit=2') 'CMD waits and sets ERRORLEVEL'
    } finally { Pop-Location }

    $mirror = Join-Path $run 'Thư mục thử'
    [IO.Directory]::CreateDirectory($mirror) | Out-Null
    $noSession = & $exePath libraries --site https://contoso.sharepoint.com/sites/Test --root $mirror --non-interactive --format json | ConvertFrom-Json -AsHashtable
    Assert-Check ($LASTEXITCODE -eq 3 -and $noSession.error.code -eq 'SignInRequired') 'headless execution returns sign-in required with an empty token cache'
    Assert-Check (Test-Path -LiteralPath $noSession.error.log -PathType Leaf) 'sign-in error reports its diagnostic log'
    Write-Host "Output: $run"
} finally {
    $env:SPDIFF_SETTINGS_PATH = $previousSettings
}
