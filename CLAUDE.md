# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository. It describes v1.5.0.

## What this is

A Windows app (.NET 10, C#) that compares a local folder against SharePoint Online libraries by hash. One self-contained `SharePointDiff.exe` holds the WPF window, the tray agent and an English ASCII command line. It downloads missing files and, if the user chooses, replaces local files that differ. The WPF UI is bilingual: Vietnamese (default) and English. `README.md` is the user guide, in both languages. `docs/Verification.md` records what has been tested and what has not. `CHANGELOG.md` lists the versions.

## Commands

SDK is pinned by `global.json` (10.0.302, latestFeature roll-forward, no previews). Run from the repo root:

```powershell
dotnet restore SharePointDiff.sln --locked-mode
dotnet build SharePointDiff.sln -c Release --no-restore
dotnet test tests\SharePointDiff.Tests -c Release --no-build
dotnet test tests\SharePointDiff.Tests --filter "FullyQualifiedName~SyncSafetyTests.BackupFailureKeepsOriginal"
dotnet publish src\SharePointDiff.App -c Release -r win-x64 --self-contained true -o publish\win-x64
```

- `scripts\Publish.ps1` (PowerShell 7.4) runs locked restore, build, test and a self-contained single-file publish into `publish\win-x64`. It then copies `README.md`, `LICENSE`, `THIRD-PARTY-NOTICES.md`, `docs\` and `samples\` there and appends the notices of the bundled .NET runtime (it fails if they are missing). Pass `-SkipTests` to skip the tests.
- `scripts\Smoke.ps1 -Exe <published exe>` (PowerShell 7.4) runs the four demo smoke runs (main window, tray agent, fatal main, fatal tray) with isolated settings under `tmp\smoke-<guid>`, checks exit codes, logs and check files, and fails if the redirected settings folder holds anything but the fatal runs' `error-*.txt` (catalogs, `.lock` leases, `msal\`, other logs), or if the default app data, the HKCU Run value, the demo root or the watched `*_SPDiff` folders changed. Run it only with the real app and tray closed (it snapshots `%LOCALAPPDATA%\SharePointDiff`), and publish to `tmp\` for it rather than over a working `publish\win-x64`.
- `scripts\CliSmoke.ps1 -Exe <published exe>` (7.4) checks the console subsystem, ASCII help and JSON, Unicode arguments, exit codes in PowerShell and CMD, `SignInRequired` with an empty token cache and that every embedded `SharePointDiff.App` manifest version equals the file version, under `tmp\cli-smoke-<guid>`.
- `scripts\HistorySmoke.ps1 -Exe <published exe>` (7.4, `-Exe` is mandatory) opens the real window (and the technical information window) with empty, partial, complete and damaged catalogs, fails if the catalogs folder changes, checks that no HTTP request is made and that the .NET/WPF runtime comes from the bundle, then saves profiles from the window and the CLI at the same time, under `tmp\history-smoke-<guid>`. It needs the self-contained single-file build. Run all three before a release.
- `.github/workflows/verify-windows-package.yml` (manual) downloads a released ZIP, checks its SHA-256 and runs the three suites on a runner with the shared .NET runtimes hidden.
- `scripts\Package.ps1` (PowerShell 7.4) runs `Publish.ps1` and then builds `dist\v<version>\`: `SharePointDiff-<version>-win-x64.zip`, a standalone `SharePointDiff.exe`, `SHA256SUMS.txt` (both files) and `RELEASE.md` (the release notes plus the file sizes):
  - The version comes from `<Version>` in `src/SharePointDiff.App/SharePointDiff.App.csproj`.
  - It requires `docs/releases/v<version>.md`.
  - Before publishing it refuses an existing ZIP for that version and an `app.manifest` `assemblyIdentity` version other than `<Version>` + `.0`.
  - It packages only an explicit allowlist: the EXE, `README.md`, `LICENSE`, `THIRD-PARTY-NOTICES.md`, `docs/Verification.md`, `samples/settings.example.json` and that version's release notes. Relative links from `README.md` or `Verification.md` to any other repo file are dead inside the ZIP.
- NuGet uses lock files (`RestorePackagesWithLockFile`), and `Publish.ps1` restores with `--locked-mode`. After changing a package version, run a normal `dotnet restore` so the `packages.lock.json` files are regenerated, and commit them.
- Do not enable trimming for WPF.

Entry point: `Program.cs` opens the desktop app when the first argument is `--gui`, `--agent`, `--demo`, `--ui-smoke` or `--fatal-smoke`, or when there are no arguments, the process does not share a console (started from Explorer) and output is not redirected. Everything else goes to `SharePointDiff.Cli`; with no arguments in a terminal or with redirected output it prints help. Use `--gui` to open the window from a shell.

CLI: `profile list|add|use`, `libraries`, `compare`, `apply` (`<command> --help` lists the options).

- Text output is English ASCII with `\uXXXX` escapes. `--format json` prints one object with `schemaVersion`, `command`, `exitCode`, `data`, `message`, `reportDirectory`, `error`, `permissions`.
- Exit codes: 0 done; 10 `compare --exit-code` found entries that do not match (local-only files included); 2 bad arguments or configuration; 3 sign-in or access; 4 finished with issues, skipped or unverified files; 5 other expected failure, or an apply that had to stop (3 if it stopped for sign-in); 130 cancelled; 1 programming fault.
- `--non-interactive`, or redirected input/output, disables the browser and prompts (`--overwrite ask` is then exit 2). The default overwrite mode is `keep` (only adds missing files).
- Omitted `--site`/`--root` come independently from the newest `history.json` entry; with a saved profile, `libraries`/`compare`/`apply` without `--plan` record the connection as the newest entry.
- `compare --save-plan FILE` / `apply --plan FILE` pin the site, folder identity, account, libraries, versions and local hashes. Entries that changed are skipped, never re-planned, and new candidates are never added.

Desktop flags, used with the published exe:

- `--demo` loads 10,000 synthetic rows with no network access.
- `--demo --ui-smoke <dir>` writes screenshots and `ui-checks.json` to `<dir>`. Without `--demo`, `--gui --ui-smoke <dir>` opens the real window on the catalogs in the folder of `SPDIFF_SETTINGS_PATH`, fails if any HTTP request is made and writes `history-checks.json`; it exits 3 if that variable is not set. Use it through `HistorySmoke.ps1`.
- `--demo --fatal-smoke` throws on purpose to test fatal error handling, and must exit with code 1.
- `--agent` starts the per-user tray agent (normally from the HKCU Run value the app writes). `--demo --agent` shows the synthetic prompt; `--demo --agent --ui-smoke <dir>` writes `agent-checks.json` and card screenshots (the agent smoke is demo-only); `--demo --agent --fatal-smoke tray` throws from a tray menu click and must exit 1. The `--ui-smoke` runs exit 0 on pass, 3 on fail.
- Screenshots rendered by the smoke runs can come out blank in a non-interactive session (VisualBrush capture); the JSON checks still run. Look at the card yourself with `--demo --agent`.

Environment variables:

- `SPDIFF_SETTINGS_PATH`: only the folder of this file path is used; the file name is ignored. `preferences.json`, `profiles.json`, `history.json` (and their `.lock` files), `logs\` and the `msal\` token cache are read and written there instead of `%LOCALAPPDATA%\SharePointDiff`. While it is set the app never writes the startup Run value.
- `SPDIFF_TEST_ROOT` redirects where tests create their temp mirrors.
- `SPDIFF_PROBE_PATH` overrides the `SharePointDiff.Probe.dll` used by `CrashRecoveryTests` (default: the Probe build output for the same configuration).

Git: in a working copy whose `.git` folder belongs to a different Windows account, plain `git` fails with "dubious ownership" unless the account's global config lists the repo under `safe.directory`. Do not change global Git config; the per-command override always works (use the working copy's own path):

```bash
git -c safe.directory=<path-to-working-copy> status
```

## Architecture

There are five projects.

- `SharePointDiff.Core` (net10.0) holds all the logic.
- `SharePointDiff.Cli` (net10.0 library) parses arguments, selects files, saves and re-checks plans, and prints text or JSON. It references only Core and is bundled into the App EXE.
- `SharePointDiff.App` (net10.0-windows, WPF, console subsystem) is a thin MVVM shell plus `Program.cs`, which routes to WPF or the CLI.
- `SharePointDiff.Tests` (xUnit) references Core and Cli, never App. App code has no unit tests; the UI is exercised through the smoke scripts.
- `SharePointDiff.Probe` (tests, net10.0 exe) is built with the tests. `CrashRecoveryTests` starts it with `--crash <guid>\mirror <stage>` and it kills itself at a `SyncEngine.Checkpoint`. Its `--live*` modes sign in to a real site: never run them without an explicit request.

Core exposes internals to Tests and Probe only.

### The Core pipeline

Scan, then plan, then apply.

1. **`IRemoteReader`** (`Models.cs`) is the seam for everything remote.
   - `SharePointReader` is the real implementation. `RemoteDelta.cs` reads each library from two Graph feeds, `drives/{id}/root/delta` (files, hashes) and `sites/{id}/lists/{id}/items/delta` (metadata-only edits). SharePoint REST `_api/web/lists...` supplies libraries, the field schema, item counts and item metadata (`FieldValuesAsText`): only the changed items on an incremental read, all items on a full read, after a schema change or when more than 100 changed. Content comes from `drives/{id}/items/{id}/content`. `ReadFileAsync` reads one file for a targeted comparison.
   - Delta state is saved per library under `remote-state/` and reused only when the account and granted scopes, site, library, drive, folder and query key all match. An expired or inconsistent cursor or a count mismatch causes exactly one full read; a missing list delta (404/405) falls back to a full read and is remembered. State is saved only for a library read without issues and with complete metadata. Token providers without `CacheIdentity` always do a full read. `ScanOptions.ReadAllRemote` forces one.
   - `PagesAsync` and `DeltaAsync` check every `nextLink` and `deltaLink` for HTTPS origin and API path before a token is sent to it (`InvalidPagingLink`, `InvalidDeltaLink`). The uncached drive-delta loop in `GetInventoryAsync` checks only the host. Use the same validation when adding a paged call.
   - It uses three HttpClients (`HttpTransport`), all with `AllowAutoRedirect = false`, so the bearer token never reaches the download host: `api` (authenticated JSON, compressed), `contentRequest` (authenticated `/content` request, `identity` encoding) and `content` (download host, no token). Redirects on the download host are followed by hand (at most 5, HTTPS port 443 only). If Graph answers `/content` with the bytes themselves, they are read from that response without Range.
   - On 429 or 5xx it retries up to 5 times, honoring `Retry-After` (otherwise 2, 4, 8… s). The wait is shared by all workers per host (`ServiceCooldown`); a wait longer than `RetryWaitBudget` (15 min; the agent passes its remaining budget) is `RetryLater`, never an early retry, and stops an apply. A failed connection to Graph or SharePoint is retried 3 times. On 401 it retries once with a force-refreshed token. The limit for response headers and for an API body is `RequestTimeout` (2 min), not counting sign-in.
   - Download resilience: every attempt asks `/content` for a fresh URL and resumes with Range from the `.partial` length; a read idle for `StallTimeout` (60 s) is `DownloadStalled`, a network read error is `DownloadInterrupted`, header/body timeouts are `RequestTimeout`, exhausted 429/5xx is `ServiceUnavailable`; these (plus `AuthNetworkFailed`) are retried up to `ResumeAttempts` (8). Only the network read is classified: local write failures propagate and are never retried. A partial resumes when size and QuickXorHash match (ETag only when a hash is missing). The waits between attempts start at 5 s and double up to 60 s. `Content-Length`, `Content-Range` and the 416 total are checked before the body is read, and at most one byte past the expected end is read. `DownloadSizeMismatch` and `InvalidDownload` are not retried and delete the `.partial.json` state, so those bytes are never resumed; 404/410 from the download host is `RemoteMissing`. All timers and waits use the injectable `Time` (`TimeProvider`).
   - Auth failures (`SignInRequired`, `TokenCacheUnavailable`, `AuthenticationFailed`, `AuthNetworkFailed`) abort `GetInventoryAsync`; other per-library failures stay library-level issues.
   - Tests use `FakeRemote` in `tests/.../Fixtures.cs`, `FakeSharePoint` (real reader, in-memory Graph/REST) in `DownloadResilienceTests.cs`, and `FakeTimeProvider`.
2. **`DiffService.ScanAsync`** does the following (holding the mirror-level `WorkspaceLock`, `<LocalRoot>_SPDiff/mirror.lock`; a second scan/apply gets `WorkspaceBusy`):
   - Walks only the root folders of the selected libraries plus loose root files, recording reparse points as `LinkBlocked` instead of following them, and leftover `*.spdiff-<guid>.tmp` as `StaleInstallTemp` (Error entry, never planned or deleted).
   - Gets QuickXorHash and SHA-256 for every local file through `LocalHashCache`. On a fixed NTFS drive a file whose identity (volume, file ID, size, creation, write and change time) is unchanged reuses its saved hash (`HashBasis.Saved`); anything else, or `ScanOptions.RehashAllLocal`, is read in a single pass (`FileHashing`). Hashing throws `FileChanged` if the file changes while it is being read. A manual scan uses 2–4 workers on a fixed NTFS drive without seek penalty (SSD) and 1 otherwise; the logon check always uses 1. Saved hashes only speed up the scan: apply and retention always re-read the bytes.
   - Matches local and remote by `SafePaths.Key`: NFC-normalized, upper-invariant, with `/` separators.
   - Assigns each entry a `DiffStatus` (a missing remote hash is tested before size, so an existing file without a SharePoint hash is always `Unverified`) and finds reuse candidates with the same size and QuickXorHash: local files first, then recorded backups, then cached bytes.
   - `ScanResult.Installed` (`[JsonIgnore]`) carries `InstalledDigest` (Sha256 + SharePoint hash) of every manifest record when a full scan ends; `Classify`, `Summarize` and `LocallyChangedKeys` use it, so nothing loads the manifest again to classify (the window, the agent check, "Compare this file again" via `MergeLocallyChanged`).
   - **Never downloads content.** The order is: remote inventory, manifest open and journal replay, hash cache, local walk. `report: false` (the logon check) skips the `scan.json`, `diff.csv` and `metadata.csv` run folder; manifest matches and the hash cache are still saved. `remote-snapshot.json` is rewritten only when the inventory changed, had issues, was a forced full read, has no `SnapshotFingerprint`, or its fingerprint does not match the file on disk (this repairs a snapshot left behind by a failed or cancelled scan).
   - `CompareFilesAsync` re-checks only the named files (**Compare this file again** in the window; `--file`/`--files-from` in the CLI without `--full-remote`). Its result has `IsPartial = true`, so an apply based on it never runs retention.
   - `ConnectWithWarningsAsync` (`ConnectAsync` returns only its libraries) lists libraries under the lock and merges `library-mappings.json` (`LibraryMappingStore`). A library ID keeps its first folder, even when the library is renamed or temporarily invisible; only a manual edit of the file changes it. Two IDs claiming one folder is `LibraryFolderCollision`; a damaged or contradictory file is `LibraryMappingsInvalid`. Neither rewrites the file. `LibraryMappingHistory` compares the mapping with the manifest, the delta state and, if those give no hint, the scan reports in the 20 newest run folders, and returns warnings about earlier folders; a warning never blocks a comparison.
   - `CheckAsync` is the logon check. The agent passes the library IDs pinned in `preferences.json`; a pinned library that is not listed is `PinnedLibraryMissing`. Without pinned IDs it falls back to `library-selection.json` (`AgentNotReady` if missing or damaged). A null pin is `BackgroundCheckOff` (`CatalogStore.Resolve`); Sync on a card whose pin changed is `PinnedTargetChanged` (`CatalogStore.EnsureSamePin`). It connects first (auth fails before hashing), scans only those libraries, then runs `Summarize`. `SyncAll` = every MissingLocal + every difference (`AllDifferences`). `Classify` labels differences Pristine/Revert/Conflict/Unknown against `installed-manifest.json`.
3. **`DiffService.Plan`** is pure.
   - Missing files are included only when they are selected.
   - Differences are included according to `OverwriteMode`. `AllDifferences` deliberately ignores both the selection and the UI filter.
   - `Unverified`, `LocalOnly` and `Error` entries are never planned.
4. **`SyncEngine.ApplyAsync`** takes `WorkspaceLock`, optionally checks the mirror identity (`expectedRootIdentity`, saved CLI plans), creates the run and writes `plan.json`, checks disk space (distinct contents for the cache + every install + backups, else `DiskFull`), opens `ManifestSession` (replays unmerged commit journals), reserves commit sequence numbers, reloads the field schemas (`PrepareApplyAsync`), reserves backup sequence numbers, then runs at most 2 transfers at a time. `TransferOneAsync` is a chain of re-verification steps, and the order matters:
   1. Reject ineligible entries and incomplete metadata. A new file must still be absent; a file to replace must still have the scanned size and mtime.
   2. If the scan had no remote hash, read the Graph item now and accept a newly published hash only for the same version. Still no hash: a replacement fails with `NotEligible`; a new file may continue and ends as `DownloadedUnverified`.
   3. Under the per-content cache lock, copy a stamped cache entry into the install temp `<dest>.spdiff-<guid>.tmp` (next to the destination) and compare it with the remote hash and the stamp. On a miss: re-read the Graph item unless step 2 just did (`BeforeDownload`), copy the reuse source or download into `.partial`, verify size and QuickXorHash (bad bytes are moved aside as `.partial.invalid_<guid>`), move it to the cache, copy cache to install temp, then write the `.verified.json` stamp.
   4. Read the install temp back and compare its hashes (`Staging`).
   5. `RefreshAsync` (Graph state, REST metadata, Graph state again) and `RemoteFileVersion.EnsureSame` (`BeforeCommit`). The fresh metadata is what gets recorded. This is the only full refresh.
   6. Replacement only: open a guard handle on the destination (`FileShare.Read | Delete`), copy the backup through that handle (`FileMode.CreateNew`), compare it with the scanned hashes, read the backup back, and write `backup-meta/`.
   7. Replacement only: re-hash the live destination path and check it is still the guarded object. Reserve `replaced/<guid>.bin`.
   8. Re-check the directory chain and write the `intents/` record.
   9. Enter `CommitGate`, check cancellation for the last time, then `File.Replace(temp, dest, replaced/…)`, or `File.Move` without overwrite for a new file.
   10. Replacement only: check that the displaced file is the guarded one; otherwise `CommitPathConflict`, with both copies kept and no rollback. Then set the timestamps, re-hash the installed file, write the `committed/` journal, update the manifest in memory, delete `replaced/…`, and leave the gate.

   Steps after the swap use `CancellationToken.None`. Do not make them cancellable. The install temp is deleted only if the swap was never attempted.

   Details: backup records go to `runs/<run>/backup-meta/<StableId(rel)>.json` (`BackupRecord`, written with `WriteNewAsync`) with a `BackupSequence` number reserved under the lock; v1.0 adjacent `*.metadata.json` sidecars are never read. Cache stamps carry `LibraryId`. `CommitGate` covers the swap, verification and journal so sign-out can wait for them. A `DownloadSizeMismatch` raised by the reader triggers one Graph re-read and becomes `RemoteChanged` if the source moved. An unrequested `OperationCanceledException` becomes a per-file `RequestTimeout`. `SignInRequired`, `ManifestWriteFailed`, `MetadataStoreCorrupt`, `RetryLater` and `DiskFull` stop the whole run once (`StopReason`). After the results and CSVs, `Retention.PruneAsync` runs only if the scan was not partial and the run was neither cancelled nor stopped (see Invariants).

   `ManifestSession` (opened under the lock by scan and apply) owns `installed-manifest.json` (`FormatVersion` 2, `LastSequence`, `Records`). Each commit first writes `runs/<run>/committed/<id>.json` with a number from `commit-sequence.json`, then updates memory; the manifest file is checkpointed at most once a minute (`CheckpointInterval`) or after `CheckpointCommits` (2,000) changes, and at the end. `Records` is a `ManifestRecords` (its own type), so the serializer streams it; never type it as `Dictionary<string, InstalledRecord>`, which the legacy `ManifestDictionaryConverter` (v1 reads only) would buffer whole in memory. The next open replays journals newer than `LastSequence`. An `intents/` record without a `committed/` one is reported once as `InterruptedCommit` and written to `recovery-reviewed.json`; nothing is restored automatically. A v1 manifest is first copied byte for byte to `installed-manifest.json.v1.backup`. Field schemas are stored once in `schemas/<sha256>.json` and referenced by `SchemaRef`; a missing or damaged schema stops a manifest or journal read with `MetadataStoreCorrupt`, while saved delta state falls back to a full read.

### Error model

- Expected failures are thrown as `OperationException(code, path)`. `IOException`, `UnauthorizedAccessException` and `HttpRequestException` are also treated as expected.
- During apply, expected failures become a per-file `"Error"` result plus `runs/<run>/errors/*.json`. Expected failures outside a single file (for example `WorkspaceBusy`, `DiskFull` before the first transfer, or `ManifestWriteFailed` at the final checkpoint) are thrown by `ApplyAsync` itself.
- **Any other exception is a programming fault.** The engine cancels all work, including queued downloads, and rethrows. `App.xaml.cs` logs it, shows `ErrorDialog`, and calls `Shutdown(1)`. `CommandLine.RunAsync` logs it, prints the error and exits 1; that catch is the process boundary, not a place to continue. Do not add catch-all handlers that let processing continue; tests in `RegressionTests` enforce this.
- `OperationException.Diagnostic` (`TransferDiagnostic`) carries sizes, hashes, HTTP status and `SourceChange`s into results, reports, the CLI and `TransferMessages`.
- The UI looks up each code as the resource key `"Error" + Code`. A new code therefore needs an `ErrorXxx` string (see Localization); `ResourceTests` extracts codes from the Core and App source and fails on a missing one. Also add the code to `Explain` and, if it is not exit code 5, to `ExitFor` in `src/SharePointDiff.Cli/CommandLine.cs`; no test checks that. A new `TransferDiagnostic` stage needs a `Stage<Name>` key and a new `RemoteFileVersion` field a `Changed<Field>` key; no xUnit test checks those either.

### Data layout

`Workspace` puts all app data in a sibling folder, `<LocalRoot>_SPDiff/<StableId(siteUrl)>/`, never inside the mirror. It holds:

- `cache/`: `<id>.bin` with `.verified.json`, `.partial` with `.partial.json`, and rejected downloads as `.partial.invalid_<guid>`
- `installed-manifest.json` (v2; written only for verified local content), `installed-manifest.json.v1.backup`, `commit-sequence.json`, `backup-sequence.json`
- `schemas/<sha256>.json` (immutable, content-addressed)
- `remote-snapshot.json` (the last inventory; starts with `SnapshotFingerprint` when the read was complete), `remote-selection.json`, `remote-state/<id>/` (`cursor.json`, `snapshots/<generation>.json`, `list-delta-unavailable.json`)
- `local-hash-cache.json`, `last-scan-io.json`, `last-idle-check.json`
- `library-mappings.json`, `library-mapping-warnings.json`, `library-selection.json` (Known/Included ids from the last clean Compare in the main window)
- `runs/<timestamp_id>/` for a scan: `scan.json`, `diff.csv`, `metadata.csv`
- `runs/<timestamp_id>/` for an apply: `plan.json`, `journal-range.json`, `backups/`, `backup-meta/`, `intents/`, `replaced/`, `committed/`, `errors/`, `results.json`, `results.csv`, `remote-metadata.csv`, `io.json`, `summary.txt` (window and agent only), `prune-plan.json`, `pruned.json`, `recovery-reviewed.json`
- `cli-skipped.json` (saved-plan items the CLI skipped) in the apply run, or in the scan run when nothing was applied
- Next to them, `<LocalRoot>_SPDiff/mirror.lock` (shared by every site mirrored into the folder; held by connect, scan, targeted compare, apply and the idle check).

All JSON is written atomically by `JsonFiles.WriteAsync` (temp file, flush, move); `compact: true` (`MachineOptions`) is used for the manifest, `remote-snapshot.json`, remote-state snapshots, `local-hash-cache.json`, `committed/` and `intents/`. `JsonFiles.Read` parses UTF-8 files of `StreamReadThreshold` (1 MiB) or more from the stream (through a UTF-8 transcoding stream, so invalid bytes become U+FFFD exactly as on the small-file text path; files with a UTF-16/UTF-32 byte-order mark keep the text path); never read a large file with `File.ReadAllText`. `ManifestSession` reads the manifest, journals, intents and counters through `ReadStore`, which turns a `JsonException` into `MetadataStoreCorrupt`, and drops JSON-null records on load. CSV cells are prefixed to block Excel formula injection.

### App

- MVVM is hand-rolled in `Infrastructure.cs` (`Observable`, `RelayCommand`, `AsyncCommand`); there is no MVVM library.
- `ViewModels.cs` holds `MainViewModel`, `FileRow` and `LibraryRow`; `HistoryViewModel.cs` is the other half of `MainViewModel` (catalogs, opening and removing connections) and `HistoryWindow` is its dialog (also legacy import and catalog repair). Scans and applies run through `Task.Run`, and progress is throttled by `ThrottledProgress`.
- `IdleVerifier` re-reads 8 MiB blocks of the most recent mirror after 5 minutes without input (Core `LocalScrubber`; at most 2% of the data per day, never more than 1 GiB, at least one block). It pauses as soon as the user or another operation is active. It only reads the mirror; a saved hash that no longer matches is dropped, so the next Compare reads that file again.
- `PermissionMessages` explains granted and rejected scopes; `TransferMessages` formats `TransferDiagnostic`.
- Settings menu (⚙, header, outside the `NotBusy` areas) → `TechnicalInfoWindow` (`TechnicalInfoViewModel.cs`): modeless, one per main window, samples once a second while visible (`K32GetProcessMemoryInfo`, `GC.GetGCMemoryInfo`, `IoMetrics.Running()` for the operation in progress). It only reads `FileInfo` of a few `_SPDiff` files (never `runs\` or `cache\`), uses `Workspace.DataRootFor` (the `Workspace` constructor creates folders), and touches no file in demo. The main window footer no longer shows `HashSummary`/`IoSummary`/`BackupNotice` (the latter is the Apply tooltip).
- File list columns sort by `SortMemberPath` (`StatusRank`, `LocalBytes`, `RemoteBytes`), not by the displayed text.
- Settings are three versioned files written through `CatalogStore` (`ConnectionCatalog.cs`): `preferences.json` (`Preferences`: language, agent delay, idle check, `Target` = the pinned history entry and library ids), `profiles.json` (`ProfileCatalog`, default by id) and `history.json` (`ConnectionHistory`: site + folder + profile, known libraries, saved group `Included`). `EditAsync` re-reads under a `<file>.lock` lease (`SettingsBusy` after about 2 s) and validates before writing, so the window, agent and CLI can write at the same time; always edit through it. A damaged file is `SettingsRead` and is never overwritten; `RecoverAsync` (user click only) keeps a `.bak` copy. Opening the app creates none of these files.
- `UserSettings` is only the pre-1.4.0 `settings.json` format. `LegacyImport` reads it, or `cauhinh.json`, when the user chooses the file in the history window; nothing is imported automatically. `samples/settings.example.json` uses this legacy format. `.gitignore` does not cover the three new files, so keep redirected settings under `tmp/`.
- Auth: `BrowserAuthentication.Shared(profile, SettingsStore.TokenCacheDirectory)` gives one MSAL client per profile per process with a DPAPI (CurrentUser) persisted cache (`msal/msal-<id>.cache`). `.Background` never opens a browser (`SignInRequired`); `.Interactive` may, and is used only from user clicks. Persistence fails closed: `TokenScopes.IsReadOnly` (allowlist of read-only `scp` values) must pass for every token, otherwise the helper is unregistered and the file deleted (`PersistenceBlocked`, deletion retried). `SignInAsync([Graph, site authority])` is called first by Connect, by the tray's Sign in action and by the CLI (silently with `--non-interactive`). It fails with `SignInAccountChanged` if the two resources return different accounts and deletes the file unless both were seen read-only. The agent's own check never calls it: it uses `.Background` directly. The CLI creates its own `BrowserAuthentication` on the same cache folder and pins the account for the whole command. `CacheIdentity` (account + granted scopes) binds the saved delta state; `AccountIdentity` binds saved CLI plans.
- Tray agent (`Agent.cs`, `AgentCard.cs`): `SingleInstance` (mutex per settings path; a second launch without `--agent` asks the owner to show the window), `StartupRegistration` (HKCU Run value, `StartupApproved` read only), `ProcessMode` (background priority for the logon scan), `TrayIcons` (drawn at run time), `TrayAgent` (WinForms `NotifyIcon` only; every handler just posts to the WPF dispatcher; `Fire` is `async void` so faults reach the fatal handler; expected failures end on a Problem card). `AgentCheckRunner` (Core) waits up to 15 min for a local network interface (no probe request), retries transient failures after 1, 2, 5, 10 and 15 min within 60 min, and classifies the result; "Check now" does not wait or retry. The agent always checks the target pinned in `preferences.json` (`CatalogStore.Resolve`), not the last opened connection, and Sync is refused if the pin changed since the check. On `LibraryFolderCollision` or `LibraryMappingsInvalid` it drops a pending plan. The CLI does not take `SingleInstance`; `mirror.lock` and the settings leases protect it. `App.xaml.cs` disposes the tray before the fatal dialog so no ghost icon is left.

### Localization

- XAML binds strings with `{Binding L[Key]}` against `LocalizationService`. Switching language raises `Item[]`.
- The resx generator is disabled, so there is no `Strings.Designer.cs` and strings are looked up by key.
- There are three resx files: `Strings.resx` (neutral fallback, identical to en-US, enforced by `ResourceTests.NeutralResxValuesEqualEnUs`), `Strings.en-US.resx` and `Strings.vi-VN.resx`. Add or rename keys in **all three**.
- `ResourcesHaveIdenticalKeysAndFormatParameters` (`HashAndDiffTests`) checks that the en-US and vi-VN files have the same keys and the same `{n}` placeholders. `ResourceTests` checks the neutral file against en-US, every key referenced literally in App code and XAML, and every error code found in Core and App. `NeutralResxValuesEqualEnUs` also requires every neutral value to equal en-US and en-US to contain no Vietnamese letters, so change an English string in both `Strings.en-US.resx` and `Strings.resx`.
- The CLI is English only; its text is hard-coded in `src/SharePointDiff.Cli` (mostly `CommandLine.cs`).

## Invariants that changes must preserve

These are product promises made in the README. Run the whole suite after touching them; the main guards are `SyncSafetyTests`, `RegressionTests`, `RetentionTests`, `TransferOptimizationTests`, `CrashRecoveryTests`, `ManifestOptimizationTests`, `HashCacheTests`, `LibraryMappingTests`, `RemoteDeltaTests`, `AgentCheckTests`, `ConnectionCatalogTests`, `CliTests`, and `OfflineEndToEndTests` in `DownloadResilienceTests.cs` (GET only, no token to the download host).

- Only read from SharePoint: GET requests only, with no uploads and no metadata writes.
- Never move or delete local-only files.
- Every overwrite needs a SHA-256-verified backup first.
- Retention (the only automatic deletion of backups and cached content; in the app's own data folder, never in the mirror): per file, backups whose bytes equal a previously verified SharePoint version (`InstalledMetadata.Sha256 == Hashes.Sha256` and `SharePointHash == Hashes.QuickXorHash`) are kept for the newest 3 distinct versions; older and duplicate ones are deleted after `prune-plan.json` is written and the backup is re-hashed. Backups of local edits, unknown origin, no SharePoint hash, unfinished runs or interrupted replacements, the current run's backups and legacy sidecars are never deleted. Cache entries are deleted only when not referenced by the manifest or the scan and their stamp's library was read completely; a `.partial` without its state file is removed whenever this cleanup runs. Nothing is cleaned after a partial (targeted) scan or a cancelled, stopped or faulted run. Other automatic deletions touch only disposable files the app created itself, for example delta generations older than the previous one, `agent-*.json` logs beyond the newest 60, its own unused `*.spdiff-<guid>.tmp` staging file, and `replaced/<guid>.bin` after a journaled commit (the verified backup stays).
- The background agent never writes to the mirror before the user clicks Sync, and never opens a browser on its own.
- Never embed metadata into file bytes.
- Mirror roots must not be a drive root, a symlink or a junction. `SafePaths` blocks traversal, reserved Windows names and case or Unicode collisions; it reports them as errors and never renames anything.

Added since v1.1.0:

- A saved hash never authorizes a replacement or a deletion; the actual bytes are re-read first.
- An existing file is never replaced when SharePoint gives no content hash.
- The `committed/` journal is written before the manifest. Recovery only replays durable commits and reports interrupted ones; it never restores over user files.
- A library ID keeps its folder. Damaged or conflicting mappings stop the connection and are never rewritten.
- A token is sent only to `graph.microsoft.com` or a `*.sharepoint.com` host, never to the download host. Saved delta links and paging links are validated before use.
- A saved CLI plan never gains items and never runs against another account or folder. `--non-interactive` never opens a browser.
- Opening the window, the history or the technical information window makes no network request and creates no settings file. A damaged settings file is never overwritten without a backup.
- Large JSON is never materialized whole: no whole-file string reads above the stream threshold, no non-streaming converter over the manifest records (`LargeIndentedManifestIsStreamedAndReadBack`, `CheckpointStreamsTheManifestInsteadOfBuildingItInMemory`).

## Conventions

- The style is set by `.editorconfig` and `.gitattributes`:
  - UTF-8 with CRLF line endings. `.gitattributes` keeps `*.yml` as LF, but `.editorconfig` has no such exception, so check the workflow file after editing it.
  - 4-space indent; 2 spaces for csproj, props, xaml, resx and json.
  - In the Git index, text is stored as LF (`i/lf w/crlf`), which is expected.
- Existing C# is dense: file-scoped namespaces, primary constructors, records grouped in `Models.cs`, and many statements per line. Match the style of the surrounding code.
- User-facing docs (`README.md`, `CHANGELOG.md`, `docs/Verification.md`, `docs/releases/*.md`) are bilingual VI/EN; update both languages together. `Verification.md` and the release notes quote test counts (549 cases in v1.5.0), so add the new count to the section of the version being released and leave the counts of older versions as they are. A release also needs a `CHANGELOG.md` row, `docs/releases/v<version>.md`, the new `<Version>` and the same version in `src/SharePointDiff.App/app.manifest` (`<Version>.0`; `AppManifestVersionMatchesProjectVersion` checks it).
- Dated records, each in one language: `docs/Bao-cao-ra-soat-2026-12-15.md` (code review of 1.4.0, Vietnamese), `docs/Bao-cao-kiem-thu-1.4.1.md` (test report, Vietnamese), `docs/design/tray-agent-design.md` (design of v1.1.0, English). Only the status note at the top may be updated for later versions; do not use the body as a description of current behavior.
- Files written by scripts: keep CRLF (`.gitattributes`). Python's text mode turns CRLF into LF on read, so open files with `newline=''` or in binary mode.
- Commits use the conventional style, normally without a scope: `feat: …`, `fix: …`, `perf: …`, `test: …`, `docs: …`, `build: …`.
- The folders above a working copy may hold real project records (with their own `AGENTS.md`). Never point tests, `--ui-smoke` output or a mirror root at real project folders, and never run Connect, Compare, Sync or the agent against them; end-to-end checks use the TEST site and a mirror under `tmp\`. Keep scratch output in `tmp/`, which is gitignored along with `publish/` and `dist/`.
