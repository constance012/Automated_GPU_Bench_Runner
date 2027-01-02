# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

GpuBenchRunner: a Windows-only C# .NET 8 WinForms tool for a GPU refurbishing bench. It runs GPU-Z, FurMark 2,
OCCT (VRAM) and Unigine Heaven one after another, screenshots each result window to PNG with a per-step filename
template into a brand or model subfolder; the TeraBox desktop client's folder backup uploads them. Requirements,
decisions and the milestone plan live in the spec doc linked from README.md
(https://claude.ai/artifact/QDyfBCRrwBRFeF9fwSXv2D); check it before implementing a step.

Milestones: M0 scaffold (done) → M1 GPU-Z + FurMark 2 + step runner + watchdog + Cancel + staging (done, `v0.1.0`) → M2 OCCT + Heaven (done, `v0.2.0`) → M3 start the TeraBox client (done, `v0.3.0`; fix `v0.3.1`) → M4 inventory spreadsheet (done, `v1.0.0`; fix `v1.0.1`) → v1.1.0 MSI Afterburner OSD labels (done, `v1.1.0`) → v1.2.0 sound alerts (done, `v1.2.0`) → v1.3.0 Steam game benchmark step (done, `v1.3.0`) → v1.3.1 quality of life (done, `v1.3.1`) → v1.4.0 driver install and runner updates (done, `v1.4.0`) → v1.4.1 remove only the current card's driver (in progress).

## Git workflow

`develop` is the default branch. Changes land only through pull requests (0 approvals required — single
maintainer); never commit to `develop` directly, branch off it for every change.

The repo is public since 2026-12-28 and the GitHub ruleset "Protect develop" guards `develop`: a pull request (0 approvals)
for every change, no force pushes, no deletion, no bypass. Locally `.githooks/pre-push` also refuses any push, force push or deletion targeting `develop`. It needs
`git config core.hooksPath .githooks` once per clone. Do not bypass it (`--no-verify`, `ALLOW_PROTECTED_PUSH=1`)
unless the user explicitly asks.

| What | Format | Example |
|------|--------|---------|
| Branch | `type/what-are-we-addressing` | `feat/implement-core-logic-to-interact-with-OCCT` |
| Commit subject | `type(scope): message` | `feat(capture): add DWM frame bounds fallback` |
| PR title (base `develop`) | `TYPE-what-are-we-addressing` | `FEATURE-implement-OCCT-interaction-core-logic` |

Types: `feat` `fix` `docs` `test` `refactor` `chore` `build` `ci` `perf`. In PR titles they are spelled
`FEATURE` `FIX` `DOCS` `TEST` `REFACTOR` `CHORE` `BUILD` `CI` `PERF`. Words are hyphen-separated and lowercase,
except acronyms (OCCT, GPU) may stay uppercase. Commit scopes name the area touched, e.g. `naming`, `capture`,
`config`, `app`, `upload`, `tests`, `readme`, `claude`.

Every PR is assigned to `constance012`. Labels come from the PR's commits: count the commit types and add the
labels of the 3 most frequent (fewer if the PR has fewer types; ties keep the order the types first appear).
Labels: `feature` (for `feat`), `fix`, `docs`, `test`, `refactor`, `chore`, `build`, `ci`, `perf`. Re-check
them if commits are added before merging. `duplicate` / `invalid` / `wontfix` are only for PRs closed unmerged.

Merge with a normal merge commit so every branch commit is kept (no squash, no rebase). The merge commit subject
is exactly `Merge branch '<branch-name>' into 'develop'`. Delete the branch after merging.

```bash
git switch develop && git pull
git switch -c feat/implement-gpuz-step
gh pr create --base develop --title "FEATURE-implement-GPU-Z-step" --assignee constance012 --label feature,test --fill
gh pr merge <N> --merge --delete-branch --subject "Merge branch 'feat/implement-gpuz-step' into 'develop'"
```

## Commands

The machine may only have SDK 9; projects target `net8.0`/`net8.0-windows`,
so `dotnet new <template> -f net8.0` fails — write csproj files by hand instead.

```bash
dotnet build GpuBenchRunner.sln
dotnet test GpuBenchRunner.sln
dotnet test tests/GpuBenchRunner.Core.Tests --filter "FullyQualifiedName~FileNameBuilderTests"
dotnet test tests/GpuBenchRunner.Core.Tests --filter "FullyQualifiedName~FileNameBuilderTests.Empty_suffix_leaves_no_trailing_separator"
dotnet run --project src/GpuBenchRunner.App
.\publish.ps1 -Version 0.1.0        # tests, then artifacts\GpuBenchRunner-v0.1.0-win-x64.zip
```

Live tests (`tests/.../Live/`) are skipped unless enabled; they drive the real tool and must run elevated, e.g.
`$env:GPUBENCHRUNNER_LIVE_OCCT = 'I:\Tools\OCCT\OCCT.exe'; dotnet test --filter LiveOcct` from an admin shell. The
OCCT one opens OCCT 1100 px wide so the hardware bar overflows, checks the step's scroll reaches the right end, and
restores OCCT.config.json; it never starts a stress test.

The app's manifest is `requireAdministrator` (GPU-Z needs admin), so every launch shows a UAC prompt the user must
approve, and a non-elevated Claude session cannot type into or click the elevated window (UIPI). Screenshots of it
still work. The test host is not DPI aware, so live tests run their body on a thread made PerMonitorV2
(`DpiAwareness.UsePerMonitorV2OnThisThread`). For a live test, ask the user to fill the form and press Start. Never
put test settings in the user's `%LocalAppData%\GpuBenchRunner` (their real tool paths and history live there): set `GPUBENCHRUNNER_DATA_DIR` to a
scratch folder holding a test `config.local.json` before launching the runner for a test. The variable does not survive
the UAC prompt when a non-elevated shell starts the exe (the elevated process gets a fresh environment): check the
console's `Config:` line, and have the user start it from an elevated shell with the variable set when it matters.

`Directory.Build.props` sets `TreatWarningsAsErrors`, nullable and implicit usings for every project, so any new
warning breaks the build.

## Architecture

- **GpuBenchRunner.Core** (`net8.0-windows`) holds everything that can be tested without a GPU: naming, config,
  window capture, the job runner (`Jobs/`), GPU-Z dump reading (`GpuZ/`), the temperature watchdog
  (`Monitoring/`), Heaven's arguments and results detection (`Heaven/`), OCCT's config writer and window layout
  (`Occt/`), the inventory sheet (`Inventory/`), MSI Afterburner's OSD labels (`Afterburner/`), the alert sounds (`Sounds/`), Steam and its games (`Steam/`), driver packages and installs (`Drivers/`), the runner's own updates (`Updates/`), and the steps (`Steps/`: `GpuZStep`, `FurMarkStep`, `OcctStep`,
  `HeavenStep`, `GameStep`). `InputSender` (Capture/)
  sends real clicks, keys and scrolls (SendInput) to a window brought to the front.
- **GpuBenchRunner.App** (WinForms, exe `GpuBenchRunner.exe`) owns the form, console and the job's lifetime, and the
  LibreHardwareMonitor temperature source (`Hardware/`, kept out of Core). `ApplicationHighDpiMode=PerMonitorV2`
  in its csproj is what makes captures use physical pixels — don't remove it.
  `app.ico` (16x16 pixel art at 16–256 px, nearest-neighbour multiples) is the exe icon (`ApplicationIcon`) and is
  embedded for the form, since the exe's own icon only yields 32 px. Under the Card box a `TabControl` holds the
  Steps tab (header + `StepRow`s + their options lines; selected at start), the Tools tab (TeraBox, Afterburner,
  inventory sheet, Sound, Runner updates rows) and the Driver tab (`MainForm.Driver.cs`), all on the same 9-column `GridTable`;
  `FitTabs` sizes the tabs to the tallest tab's content (on load, DPI change and resize) and the console row takes the
  rest. New tool rows go on the Tools tab.
- **GpuBenchRunner.Upload** (`net8.0`) holds `TeraBoxClient` and `IUploader` (unused): the TeraBox desktop client's
  folder backup does the upload and the app only starts the client (`teraBox.clientExePath`). No Playwright/web upload.
  TeraBox is `terabox.exe` (launcher) + `teraboxunite.exe` (app); it counts as running when a process from the client's
  folder named like the launcher runs, except helpers (`TeraBoxWebService.exe` starts at Windows sign-in without the
  client). The elevated runner starts it through `explorer.exe "<path>"` so it runs as the signed-in user, not admin.
  The form starts it on launch, when its path is chosen and after each passed job, waits up to 30 s for it, checks it
  every 15 s without starting it, and shows the state on the TeraBox row; a missing or stopped client is a console
  warning, never a job failure. The row's Open button (greyed out with no path or while a job runs, so TeraBox never
  covers a benchmark) starts the client, or launches it again when it runs: TeraBox stays single-instance and shows
  its existing window, even from the tray (`TeraBoxClient.OpenAsync`).
- **Inventory sheet** (Core `Inventory/`, M4): `GoogleServiceAccount` signs in from the JSON key (RS256 JWT → token,
  cached; key in `%LocalAppData%\GpuBenchRunner\google-service-account.json` or `inventory.serviceAccountKeyPath`,
  never in the repo), `GoogleSheetsApi` (`ISheetsApi`) calls Sheets REST v4 directly (no Google SDK; values read
  `UNFORMATTED_VALUE` so checkboxes are TRUE/FALSE, written `RAW`), `InventorySheet` finds columns by header name
  (`inventory.columns`, row `headerRow` of `sheetName`) and cards by Card ID (first match + count), `InventoryResults.From(JobResult)`
  holds the write rules (null on Cancel; passed ticks, failed unticks, not run is left; Cleaned? always; Stable? and
  Overall Condition only when gpuz, occt and heaven were all in the job), and `InventoryService` re-finds the row by
  Card ID at write time and tries transient errors 3 times. The form keeps unwritten results for its Write results
  button and asks before discarding them (Load, Start, close). The spreadsheet ID is only in `config.local.json`.
  Card ID suggestions: every read of the tab raises `InventoryService.CardsRead` with `InventorySheet.ListCards()`
  (`CardSummary`: ID, model, condition; blank IDs skipped, duplicates once), which the form shows and saves to
  `inventory-cards.json` (`CardListCache`, keyed by spreadsheet ID and tab). `CardSuggestions.Match` finds the text
  anywhere in the ID, ignoring case, starts-with first, 12 at most. The App's `SuggestionList<T>` is an owner-drawn
  ListBox laid over the form (WinForms autocomplete only matches prefixes); picking only fills the box, Load or a
  second Enter loads. Brand, Model, Variant and Suffix use the same list over their `form-history.json` values (most
  recent first; their own autocomplete is off, the drop-down button still lists them all). Refreshed at startup, on a new sheet link, after every job (unless the write just read the
  sheet) and by the Refresh button.
- **MSI Afterburner OSD** (Core `Afterburner/`, v1.1.0): after every GPU-Z detection, while the form's MSI Afterburner
  row is ticked (`afterburner.enabled`, `afterburner.exePath`; `MainForm.Afterburner.cs`), `AfterburnerLabels.For` names
  the graphs (one GPU: `GPU temperature`, `GPU usage`, `Core clock`, `Power`, `GPU voltage`, `Memory usage`,
  `Memory clock`; several: `GPUn temperature` ... `GPUn memory clock`, checked on 4.6.6) with the model from GPU-Z
  (`SuggestModel`) and the memory type without its maker, numbered with several GPUs, every GPU line before every
  memory line. `AfterburnerGpu.FromGpuZ` takes GPU-Z's discrete GPUs in PCI bus order as GPU1, GPU2.
  `AfterburnerConfigFile` (Latin-1, CRLF kept, every other line untouched) sets `Group=` in `[Source <name>]` and moves
  those graphs, all ticked (`+`), to the top of `[Settings] Sources=`; only graphs `Sources=` lists are touched (sections of
  removed GPUs stay). The names follow GPU-Z's GPU count; Afterburner's list may also hold an earlier card's graphs
  (after a swap), which stay below ours, `+`/`-` kept. Our unticked graphs (`-`: Afterburner unticks some after a swap even
  when the new card has the sensor) are ticked and reported. Afterburner only rewrites `Sources=` on Apply in its
  properties, so after a swap to another GPU count it still lists the old names (`GPU temperature` for `GPU1 temperature`):
  ours are then added (`AfterburnerLabels.GraphOf` matches the same graph across counts) with a copy of the old graph's
  section when they have none, and reported; a
  listed graph without a section is reported, and only a list with none of our graphs under any name changes nothing. Afterburner only reads the file at start (a live edit reaches its properties dialog, not the OSD; no API
  applies it), so `AfterburnerService` closes it (`AfterburnerProcess`: WM_CLOSE to its hidden MFC main window titled
  "MSI Afterburner", never a kill, which could leave a software fan curve's last speed), re-reads and edits the file,
  copies the old one to `MSIAfterburner.cfg.bak` in the data folder, and starts it directly (elevated, it needs admin).
  Nothing is closed or written when the graphs already match. Problems are console warnings, never job failures.
  The row's Open button (`AfterburnerProcess.OpenAsync`, greyed out with no path, during a job or a relabel) launches
  the exe again, which makes a running Afterburner show its window; one not running is started, and launched once
  more if it stays hidden in the tray ("Start minimized"). The row's Relabel button (greyed out like Open) labels now with
  the Model box's model for every GPU (`AfterburnerGpu.WithModel`; GPU-Z names some old AMD cards by series, "HD 6800
  Series"), ticked or not; it needs a detection for the GPU count and memory types, and the next detection relabels with
  GPU-Z's name.
- **Sound alerts** (Core `Sounds/`, v1.2.0; App `Audio/`, `MainForm.Sounds.cs`): `AlertSounds` holds each sound as
  `Note`s (start, length, glide, harmonics, bell decay) around 0.6–3 kHz; `SoundSynth` renders them mono 44.1 kHz with a
  4 ms fade in and 12 ms fade out and normalizes every sound to `Peak` (-1 dBFS). `AlertPlayer` renders them once in the
  background, plays one at a time (`ISoundOutput`), scales by volume ((v/100)²), and repeats the end-of-job sound
  (`ForJob`: passed; failed, OCCT VRAM errors included; watchdog abort = siren; Cancel = none) every
  `jobEndRepeatSeconds`/`abortRepeatSeconds` until `Acknowledge` or `repeatMinutes`. The form acknowledges on any click
  or key in it (`AcknowledgeFilter`, an `IMessageFilter`) and at Start. The watchdog's `TemperatureWarningEvent` (once per
  job, with its console warning) plays the beeps; a sheet write plays the soft chime; the Game step's `GameReadyEvent` plays GameReady. `WasapiSoundOutput` (NAudio.Wasapi,
  shared mode) looks the device up for every sound, resamples to the device's mix format and spreads mono to its
  channels. The bench's sound goes to the TV over the tested card's HDMI audio, so `sounds.outputDevice` is the name
  without the driver in brackets (`AudioDeviceNames.WithoutDriver`) and is matched again behind every card; missing →
  console warning at startup and before a job, Windows' default plays. `SoundSampleExport` (skipped unless
  `GPUBENCHRUNNER_SOUND_SAMPLES` names a full path) writes the WAVs to try on the bench.
- **Game benchmark** (Core `Steam/`, `Steps/GameStep.cs`, v1.3.0; App `MainForm.Game.cs`): the optional fifth step
  (`optional: true`, off by default) runs Tomb Raider (2013), Rise or Shadow of the Tomb Raider (`SteamGames`: short
  name `TR2013`/`RotTR`/`SotTR` = the `game` option and `{game}` token, app ID, exe, HKCU graphics key). Its `exePath` is
  Steam's exe (`SteamLibrary.FindSteamExe`, from `HKCU\Software\Valve\Steam`); games are found through
  `libraryfolders.vdf` + `appmanifest_<id>.acf` (`Vdf` parser). Launch: `SteamClient.EnsureOfflineAsync` (already
  `WantsOfflineMode` 1 → only start Steam; else `steam.exe -shutdown`, wait, `SteamLoginUsers.SetOffline` on the
  MostRecent account, backup `loginusers.vdf.bak` in the data folder, `steam.exe -silent`, wait for its
  `ActiveProcess\pid` (its `ActiveUser` stays 0 offline) plus 15 s when the runner started it), then the preset (`GamePreset`, saved in `game-presets.json` by the form's Save preset
  from the game's registry key, minus resolution/window/monitor/adapter values) and the resolution drop-down's
  `FullscreenWidth`/`FullscreenHeight` are written, and the exe starts with `-nolauncher` (SotTR also
  `-nodriverwarning`) and `SteamAppId`/`SteamGameId` in its environment, which skips Steam's restart check (without
  it the exe hands itself to Steam, which asks to confirm the argument). Steam runs as administrator on the bench
  (compatibility flag), so the game must too: started unelevated it shows "cannot be started while Steam is not
  running" (a `#32770` dialog, which fails the step with its text). Window up → `GameReadyEvent` → the GameReady
  chime. WaitDone waits for the game's exit (an exit is the normal end, not a crash) up to `durationSeconds` (900),
  then closes it. Capture copies the last `<exe>_yyyy_MM_dd_HH_mm_ss_fff.<ext>` saved since the start from
  Afterburner's `ScreenCaptureFolder` (`AfterburnerScreenshots`, PNG converted) to staging; `ISavedStep.OnSaved`
  deletes the source once moved. Folder `localFolder` (the master folder) + `{game} Benchmark\{brand}` (subfolder
  templates may have several levels), file `{brand}_{model}_{variant}_{suffix}_{game}_Benchmark_{preset}`. An optional
  step's failure (`StepConfig.Optional`) fails only that step: `JobRunner` goes on and moves the others' PNGs; abort
  and Cancel still stop the job. It ticks no sheet column (`ForStep` null) and isn't in `StabilitySteps`. After a job
  that ran it the console says Steam was left offline.
- **Quality of life** (v1.3.1): `PixelReader` (Capture/) copies a frame's pixels once (LockBits), shared per bitmap
  through a `ConditionalWeakTable`, so FurMarkPanel/OcctLayout/HeavenResults no longer call `Bitmap.GetPixel` (2–3×
  faster; a read frame must not be drawn on). The form appears first: `OnLoadedAsync` runs on `Shown` and the sound
  device list fills there (ReadyToRun and an uncompressed single file were measured and not worth it: ~0.1 s for a
  2.3× larger exe). `JobLog` (Jobs/) keeps `logs\<yyyy-MM-dd HH-mm-ss> <card>\log.txt` for the last 10 jobs (fed by
  `ConsoleView.LineWritten` while a job runs); `StepContext.SaveDiagnostic` writes `<step>-<name>.png` there when a check
  gives up (`JobRunner`'s `diagnosticsFolder`). `JobRunner` takes `carried` steps (`CarriedStep`: a failed job's
  passed steps, `Passed` after a run, with the `StepContext` they ran with, so their PNGs keep their names when a setting in
  the file name changes) for Rerun failed: staging isn't cleared and their PNGs move with the rerun's;
  `CanRerun` only for `JobOutcome.Failed`. `StepSets` (Config/) has six ready-made sets plus `step-sets.json`; ticks
  persist as each step's `enabled`. `CardCheck` (GpuZ/) gives the reasons asked at Start (model words compared without
  vendor words or memory sizes; narrower PCIe link). `InventoryService.CoolerChoicesAsync`/`WriteCoolerAsync` read the
  cell's `ONE_OF_LIST` data validation (`ISheetsApi.GetChoicesAsync`, spreadsheets.get with grid data) and write the
  value. `GpuReading` carries `LoadPercent`/`FanRpm`/`FanPercent` and `TemperatureEvent.Readings` every GPU for the
  form's GPU drop-down. `ScreenDimmers.Pause(recordPath)` notes hidden windows in `hidden-dimmers.json`;
  `RestoreAfterCrash` shows them at the next start when the same process still owns them. Lookup (`GpuLookup`, GpuZ/):
  GPU-Z's link is `gpu-z.com/gpu-specs/lookup?gpu=<prefix>-VVVV:DDDD-SSSS:YYYY.<rev>.<memMB>.<clock>.<boost>.<suffix>`
  (vendor:device, subvendor:subsys, `gpurevision`, `memsize`, `clockgpudefault`, `clockgpuboostdefault` from the dump);
  the prefix and suffix are a checksum not in the dump, and without them TechPowerUp lands on its front page (checked),
  so `PressGpuZLookupAsync` starts GPU-Z, selects the discrete card (`GpuZStep.FindCard`), sends `BM_CLICK` to its
  "Lookup" button and closes it; fallback `SearchUrl` (`techpowerup.com/gpu-specs/?q=<model>`, checked). TechPowerUp
  blocks automated fetches (bot check, 403), so don't probe it from a session.
- **Driver install** (v1.4.0; Core `Drivers/`, App `MainForm.Driver.cs`, `driver` config: `dduPath`, `cacheFolder`,
  `installInSafeMode`): on demand from the Driver tab, never a job step. `DisplayAdapters` reads WMI `Win32_VideoController`
  (after DDU a card is "Microsoft Basic Display Adapter" with its PCI ID kept; `Card` skips GPU-Z's integrated names),
  and Winlogon's `AutoAdminLogon` (Autologon; the password is never read). `NvidiaDriverLookup` asks by device ID first
  (`LatestForDeviceAsync`: `gfwsl.geforce.com/…GFEClientContent_NG.getDispDrvrByDevid/<json>`, `dIDa` `1D01_10DE`, `osC`/`osB`
  10.0/19045 with `dch` 1 then 0, then 6.2/9200; 404 = none; checked 2026-12-26), since without a driver Windows and GPU-Z
  only say "Microsoft Basic Display Adapter" (`GpuZCard.HasNoDriver`: never fills the Model or labels Afterburner; the dump's
  `gpuname` GP108 is still right). By name is the second try: product list
  `lookupValueSearch.aspx?TypeID=3` (name → `ParentID` psid + `Value` pfid; GPU-Z's "NVIDIA GeForce …" matched without
  "NVIDIA", laptops only for laptop names) and `AjaxDriverService.php?func=DriverManualLookup` tried as (osID 57 Win10 x64,
  WHQL, DCH), (57, WHQL, standard), (57, any, DCH), (57, any, standard), (28 Win8 x64, WHQL), (28, any); Quadro gets
  the RTX Enterprise driver (no Studio for Quadro). Checked 2026-12-19/20: 309.08 (GeForce 6/7, Win8 only), 342.01
  (GeForce 8–GTX 200), 391.35 (Fermi, standard), 475.14 (Kepler), 582.78 (Maxwell/Pascal/Volta only; `ListDevices.txt`
  "MaxwellVoltaPascalOnly"), 621.47 (Turing–Blackwell), 582.99 (Quadro). `PackageUnpacker` reads NVIDIA's installer as
  a 7-Zip archive behind its self-extractor (SharpCompress 0.50.12, `ArchiveFactory.OpenArchive` at the signature's
  offset; 0.38 has a known advisory and NU1902 fails the build), or a zip; anything else → unpack by hand, add the folder.
  `DriverImport` reads the `Class=Display` `.inf` files (`InfFile`: UTF-16/UTF-8/ANSI, `DriverVer`; a card counts only on a
  models line, the sections `[Manufacturer]` names, whose install section installs something: AMD 22.6.1 points 250
  HD 2000–6000 IDs at `ati2mtag_Legacy`, a null driver with `AddService = ,0x2`; `CardListFormat` makes older caches
  re-read), takes the version
  from `DriverVer` (`DriverVersions.NvidiaRelease`: last digit of part 3 + part 4, 32.0.15.8278 → 582.78), applies
  `PackageTrim` (NVIDIA's NvApp/GFExperience/telemetry/ShadowPlay/… folders and setup.cfg's manifest lines for NvApp's
  licence files; AMD's Raptr/Gaming Evolved) and moves it to `<cache>\nvidia\582.78`; `DriverCache` (`drivers.json`)
  finds the newest package listing a card's hardware ID, remembers lookups (`Latest`) for Start's warning, and deletes a
  package only once a newer one of the same vendor lists all its IDs. Install: package before any restart (Safe Mode has
  no network) → `DriverInstallState` (`driver-install.json` in the data folder) + `ResumeTask` (schtasks ONLOGON, HIGHEST,
  /IT, `--driver-resume`) → `Ddu` (`-Silent -NoSafeModeMsg -PreventWinUpdate -CleanNvidia` or `-CleanAmd`, names from DDU's
  `AppLaunchOptions.vb`; one vendor only, the current card's by its hardware ID (`DriverInstallState.CleanVendor`), since
  v1.4.1: another vendor's installed driver stays; always exits 0; log in `DDU Logs` next to it) → `WindowsBoot.RestartAsync` (shutdown /r /t 10).
  `InstalledDrivers.ToRemoveFor` (v1.4.1) decides first whether there is anything to remove: a card on the basic driver
  with no display `oem*.inf` of its vendor in `C:\Windows\INF` skips DDU, Safe Mode and the restart and installs right away
  (`InstallWithoutDduAsync`, no state file). LibreHardwareMonitor lists GPUs only when it opens, and none without a driver,
  so `RefreshDriverCardAsync` has it look again (`FindGpusAgain`) once the card gets one, else the watchdog stays blind.
  Before DDU `WindowsDriverUpdates.Block` sets `SearchOrderConfig` 0 and the policy `ExcludeWUDriversInQualityUpdate` 1:
  DDU's own flag sets only the first, after its cleaning and rescan (`FrmMain_ContentRendered`), and Windows Update's
  scans ignore it. After an NVIDIA install `pnputil /add-driver` stages the package's `.inf` for any board
  (`InfInfo.ForAnyBoard`, `nv_dispi.inf`): the installer stages only the .inf listing the fitted board (582.78 has 47
  display .infs, 46 of them listing boards by SUBSYS only; a staged copy is ~2.5 GB, so never all of them), so a GT 1030
  swapped for a Titan X got Windows Update's 560.94. AMD's .inf files each list every card, so nothing is staged.
  Safe Mode: `bcdedit /set {current} safeboot minimal` + HKLM RunOnce `*GpuBenchRunner` (scheduled tasks don't run in
  Safe Mode); every start in Safe Mode clears the mark at once and skips the bench's tools. After the restart
  `ResumeDriverInstallAsync` (a global mutex keeps a second runner out) runs `DriverInstaller`: NVIDIA `setup.exe -s
  -noreboot -noeula -clean`, AMD `setup.exe -install`, `__COMPAT_LAYER=WIN8RTM` for a Win8-only package or as a retry,
  then `pnputil /add-driver <inf> /install`; done when WMI reports the package's `DriverVer` for the card. Live test:
  `GPUBENCHRUNNER_LIVE_DRIVER` = an installer or folder (unpacks into a temp cache, installs nothing);
  `GPUBENCHRUNNER_LIVE_NVIDIA=1` asks the device lookup for seven real cards.
- **Runner updates** (v1.4.0; Core `Updates/`, App `MainForm.Updates.cs`, `updates.includeTestBuilds`): only from the Tools
  tab's Runner updates row, never by itself. `BuildVersion` is the exe's informational version (`1.4.0+<commit>`, stamped
  by the SDK). `GitHubReleases` (no sign-in, `GpuBenchRunner` user agent) reads `releases/latest`, or `releases` with test
  builds (tags `vX.Y.Z` and `vX.Y.Z-test`; drafts, other tags and releases without the zip are skipped), and
  `commits/<tag>` with `Accept: application/vnd.github.sha`; offered = a higher version, or the same version from another
  commit. The download is checked against the asset's `digest`, unpacked to `<runner>\update\new`, and its exe must carry the
  release's version. The running exe never swaps itself: a single-file exe loads assemblies from its own path when first
  used, so after a rename it crashes (0xE0434352, checked 2026-12-28). Instead `UpdatePlan.Start` copies the exe to
  `update\helper` and starts it with `--apply-update <plan.json>` (`UpdateWindow`), and the runner closes; `UpdateHelper` waits
  for its exit, swaps the files (`FolderSwap`, exe last, undone on failure), keeps the replaced ones in `previous` (one
  build only; none after a roll back), starts the runner and waits 60 s for a window titled "GpuBenchRunner v…", else
  puts the old files back. It leaves `update\result.json`, which the started runner shows (`FinishUpdateAsync`) before
  deleting `update`. A build with `GpuBenchRunner.dll` beside it (from source) never updates. Live test:
  `GPUBENCHRUNNER_LIVE_UPDATE` = a scratch copy built with an older `-p:Version`, plus `GPUBENCHRUNNER_DATA_DIR`; with
  `__COMPAT_LAYER=RunAsInvoker` it needs no elevation (and a non-elevated session can then click the form).
- **tests/GpuBenchRunner.Core.Tests** (xUnit).

### Step lifecycle

Every benchmark implements `IBenchmarkStep`: `Launch → WaitReady → Start → WaitDone → Capture → Close`.
`JobRunner` runs the checked steps in order, always calls `CloseAsync` (with its own timeout, even after cancel)
and then `KillTrackedProcesses()`. Steps start their tool with `StepProcess.Start` (tracked as the main process)
and set `StepContext.MainWindow`; long waits go through `WaitWatchingAsync`, which calls `ThrowIfCrashed()` every
second (process exited, window gone, WerFault for the PID, or window hung past `windowTimeoutSeconds`). A
`StepCrashedException` or any error fails the job; `JobRunner.Abort(reason)` (watchdog) aborts it and
`JobRunner.Cancel(reason)` (Cancel button, closing the app) cancels it (`JobOutcome.Cancelled`, nothing written to the
sheet); either way the remaining steps are skipped and nothing is moved. `JobResult.Steps` gives each planned step's
`StepResult` (Passed / Failed / NotRun); a step that finishes but calls `StepContext.FailCheck` (OCCT VRAM errors) keeps
its screenshot, shows "Saved, failed" (`StepState.FailedCheck`) and counts as Failed. `StepContext.OutputPath` is the staging path and `FinalPath`
the synced one, both computed from the config and card, so steps never build file names themselves. Every tracked
process is also put in a kill-on-close job object (`ChildProcessGuard`) so the tools die if the runner crashes.

### Naming

`FileNameBuilder` fills `{brand} {model} {variant} {suffix}` (case-insensitive) from `CardInfo`, then splits into
words on anything that is not a letter, digit, `.` or `+`, drops empty words, applies `CaseStyle`, and joins with
`_`. `AsTyped` keeps every word exactly as typed (the operator types `GTX`, `OC` in the case they want; no word
list); `LowerSnake` (GPU-Z only) lowercases everything. Every step's template includes `{suffix}`; a blank suffix
just drops out. `BuildFolderName` builds the `subfolderTemplate` folder (`{brand}` for GPU-Z, `{model}` for the
rest) keeping spaces and case (`GTX 750`). Unknown tokens or unbalanced braces throw `FileNameTemplateException`;
`AppConfig.Validate()` surfaces these before a run.

### Config

`config/config.example.json` is committed, ships next to the exe and holds the defaults. This PC's settings live in
`AppPaths.UserDataDir` (`%LocalAppData%\GpuBenchRunner`, overridable with `GPUBENCHRUNNER_DATA_DIR`):
`config.local.json`, laid over the example by `ConfigLoader.Load(exampleDir, localDir)` (objects merge by key,
`steps` merge by `id`), `form-history.json`, and the default `staging` folder. `AppPaths.MigrateUserFiles` moves
files an older runner left next to the exe, never overwriting. The form writes single keys into
the local file (`SetLocalStepValue` / `SetLocalValue`), never a full snapshot, so example changes still reach
existing installs. The App csproj copies only the example next to the exe under `config/`, and the example
is copied into the test output too. `ConfigExampleTests` asserts the example config validates and produces the
spec output paths (each game's too) — update those tests when changing the example. JSON is camelCase with string enums, and
comments/trailing commas are allowed. `steps` is an ordered list (order = run order), looked up by `id`
(`gpuz`, `furmark`, `occt`, `heaven`, `game`).

### Capture

`WindowFinder` enumerates visible top-level windows and matches titles via `WindowTitleMatcher`
(`Contains`/`Equals`/`Regex`, case-insensitive). `WindowCapture` restores the window, forces it to the foreground
and checks it (`BringToFront`, up to 6 tries in ~2.5 s: `SetForegroundWindow`, then `AttachThreadInput`, then an Alt
tap that lifts the focus lock plus a topmost/not-topmost raise; done when `IsInFront`: it has the focus and
`WindowFromPoint` at its centre and near each corner is the window itself; `StepContext.BringToFront` warns once
when it fails; Heaven's results check re-focuses Heaven before each look, since a covered dialog is never seen), reads `DWMWA_EXTENDED_FRAME_BOUNDS` (no invisible
resize border), clips to the monitor's work area (`ClipToWorkArea`: no taskbar or off-screen strip for
screen-sized windows), waits a settle delay, then `CopyFromScreen`. It captures what is on screen, so 3D apps must
run windowed and unobscured; a borderless window the size of the screen (e.g. FurMark `--title-bar 0`) captures a
stale frame, so don't use that. An existing file is deleted before saving so the extension is always lowercase `.png`
(Windows keeps the old name's case on overwrite). Win32 P/Invoke declarations are centralized in `Capture/NativeMethods.cs`.
Screen dimmers (Dimmer 2.0.1: a WPF window per monitor, extended style layered + transparent + topmost = 0x80028, 56 %
leaves 44 % brightness) darken every `CopyFromScreen`: `ScreenDimmers.IsDimmingOverlay` (those three styles, covering
≥ 90 % of its monitor, another process) finds them and the form hides them (`SW_HIDE`) for the whole job
(`DimmerPause`, shown again with `SW_SHOWNA` in the job's `finally` and on close); hiding them only per capture would
flicker every 2 s during Heaven. Checked on this PC: Dimmer doesn't re-show them by itself.

## Benchmark specifics (from the spec)

- GPU-Z: `-dump file.xml` pre-fills model/VRAM (brand always typed; subvendor ignored); capture only the Graphics
  Card tab of the discrete card (switch away from an iGPU). The dump's `businterface` ("PCIe x16 3.0 @ x8 3.0") gives
  supported vs current lane width (`PcieLink`); fewer lanes than supported → console warning and the suffix gets
  `x8` (`PcieLink.ApplyToSuffix`). PCIe versions are ignored (cards idle at a lower version). Detection runs at
  startup when GPU-Z's path is set, or when that path is first chosen (one at a time). Each run dumps to a new
  `%TEMP%\GpuBenchRunner\gpuz_dump_*.xml` (`GpuZDump.NewDumpPath`), read with write/delete sharing and retried for
  15 s while it is missing, locked or half-written (`LoadWhenReadyAsync`); a lasting lock names its holder
  (`IO/FileLockers`, Restart Manager).
- FurMark 2: `furmark.exe --demo furmark-gl --width 1920 --height 1080` plus `--vsync 0|1` from the step's `vsync`
  (form checkbox, off by default) — no `--max-time`, no benchmark preset; our own
  timer from the first rendered frame, then capture and kill. FurMark's and OCCT's minutes are boxes on their options lines
  (`RunTimer`: whole minutes, 1–999, 10 by default, saved as `durationSeconds`; `AddRunTimer` in `MainForm.cs`), and the
  `{minutes}` token puts them in FurMark's file name. Window title regex `^Geeks3D FurMark 2(\.\d+)+ - `.
  The PNG is only the "Demo monitor" side panel (`FurMarkPanel`): its orange (204,102,0) title bar, searched below the
  client top (the Windows title bar may be orange too), gives the left/right edges and the top (bar excluded); its text
  is plain grey (204,204,204) or white, and the last grey row before a gap of 80 px × scale is the bottom (+8 px; the
  panel's darkened background runs further down). Not found → the whole window is saved with a warning.
- OCCT 17.1.10 (Avalonia; no CLI without an Enterprise license and nothing exposed to UI Automation): `OCCT.exe`
  needs admin and starts `OCCTGUI.exe` (window "OCCT - Stability Testing since 2003"). Before launch the step closes
  any open OCCT and writes `StabilitySchedule.Periods[0]` (TestType Vram, Duration, VramConfig.MemoryInPercent) and a
  1525x900 window into `OCCT.config.json` next to the exe (`OcctConfigFile`). Once the window is up it is set to
  1525x900 × display scale, shrunk to the monitor's usable area when smaller and centred (`WindowCapture.FitWithinWorkArea`;
  never stretched past it: wider windows rearrange the Monitoring page and widen the crop; never maximized, which
  overhangs the screen edges by ~10 px). OCCT's minimum is ~900x705 at 100%: if START would be off screen (175% on
  1080p) the step fails at once. `OcctLayout` positions are `Spot`s measured at 100% scale and anchored to a window edge, corner or centre
  (`Resolve` × `GetDpiForWindow`/96), so they hold at any window size and display scale (checked at 1525x900 100% and
  1920x1020 150%; at 150% OCCT's minimum height makes the window 1057 px, cut off below the screen). When a newer
  OCCT is out, it opens a centred "Update available !" dialog at launch (red (206,37,46) header, grey (48,48,53)
  body): before every click and every pixel check (`Capture`) the step looks for it and clicks Cancel, never Update. Clicks:
  Stability Test → VRAM → START; the free version's pop-up START turns
  from dim (44,83,38) to bright green (79,182,58) after ~10 s and is clicked. After duration + 15 s it opens
  Monitoring, expands the status panel when it is not expanded (expanded = the wide red (206,37,46) Go Back button at
  the panel's bottom; collapsed it is a slim column, at any width), treats the 5th log icon as "finished" and red status dots as
  VRAM errors (still saved, warning logged), scrolls the hardware bar right with tilt-wheel scrolls until
  the scroll thumb (105,105,108, row y 140) touches the track's right end (up to 3 tries; no thumb = bar fits),
  parks the mouse on the title bar (no tooltip) and crops from the bar's last separator (25,26,32; 2 px, 3 px at 150%, possibly a blended edge at 125%) to the right edge, below the 35 px title bar.
  Pixel checks always bring OCCT to the front first. If it never finishes, `occt-not-finished.png` is saved in the
  job's log folder. Test OCCT changes with short runs and low VRAM %.
- Heaven 4.0: `Heaven.exe` (cwd `bin`, `__COMPAT_LAYER=HighDpiAware` so Windows doesn't stretch its 1920x1080 window
  on a scaled display; `StepProcess.HighDpiAwareLayer`) with the args the launcher (`data\launcher\js`) builds: fixed part in the
  step's `args` (windowed, no AA/stereo/multi-monitor), then from the form `-video_mode` (`HeavenSettings.VideoModeArgs`:
  the launcher's 16:9 modes 0–7 = 640x360…2560x1440, any other size `-video_mode -1 -video_width W -video_height H`;
  `resolution` option, 1920x1080 by default), `-video_app` and the `QUALITY_*`/`TESSELLATION_*` extern defines
  (`HeavenSettings`; DirectX 9 forces `TESSELLATION_DISABLED`). Heaven and the Game step share `Config.Resolutions`
  (16:9 from 640x360 to 3840x2160; the small ones are for legacy cards that struggle at 1080p). Window "Unigine Heaven Benchmark 4.0 Basic (Direct3D11)"; 15 s load, F9 via SendInput
  (PostMessage also works), 26 scenes ≈ 4.5 min. `HeavenResults` finds the results dialog by its frame (light edge,
  dark navy (22,37,48) band, slate (48,75,92) panel) scanning out from the centre, at 1.0, then 1.05–1.2, then 0.95–0.3 of those colours (the hue holds, the brightness varies: a 1440p PC behind a Parsec virtual display drew it at ~45 %, band (10,16,21), panel (21,33,40)); the PNG is the dialog + 15 px
  margin, extended up to the top of the 3D view (client area; `cropTop` option) to include the Afterburner overlay.
- Watchdog: LibreHardwareMonitor; warn above 85 °C, abort above 95 °C. It reads the "GPU Core" temperature of every
  GPU except integrated ones (`GpuReadings.Watched`: the iGPU names come from the GPU-Z dump; without a dump Intel GPUs
  are skipped next to NVIDIA/AMD) and acts on the hottest, never an average, so an SLI pair or a dual-GPU card (GTX 690)
  can't hide a hot die. Same-named GPUs are labelled "#1", "#2" (`GpuReadings.Label`); the tile and the messages name
  the hottest and say "hottest of N GPUs". With several discrete GPUs in the dump the form and the GPU-Z screenshot use
  the first one GPU-Z lists, and a console warning says so. Any step crash aborts the whole job and logs in red in the
  console.
- Staging: steps capture into a staging folder outside the synced master folder (`stagingFolder`, default
  `%LocalAppData%\GpuBenchRunner\staging`). The runner moves the PNGs to their final paths only after every checked
  step finishes; a crash, watchdog abort or Cancel moves nothing. The next job clears staging.
- GPU-Z dump: `<gpuz_dump><card>` with `cardname`, `vendor`, `memtype`, `memsize`, `businterface`; a card is integrated
  only when its `memtype` has no GDDR/HBM and its `businterface` names no PCIe/PCI/AGP bus (iGPUs show the system's
  DDR and "N/A"; a DDR3 GT 730 or DDR4 GT 1030 is on PCIe, so discrete). GPU-Z hides the iGPU while a discrete
  card drives the display. FurMark's render window title starts at "0 FPS"; the timer starts at a frame rate > 0.

## Releases

One GitHub release per milestone (`v0.1.0` = M1, `v0.2.0` = M2, `v0.3.0` = M3, `v1.0.0` = M4, `v1.1.0` = Afterburner OSD labels, `v1.2.0` = sound alerts, `v1.3.0` = Steam game benchmark, `v1.4.0` = driver install and runner updates), plus a patch release for a
fix the bench needs before the next milestone (`v0.3.1`: tag on the fix branch's last commit), following the user-level
`github-release` skill: tag on the milestone branch's last commit before it merges into `develop` (never the merge
commit), release title = the tag, changelog in headed sections. The asset is a portable zip
(`GpuBenchRunner-vX.Y.Z-win-x64.zip`) with a self-contained single-file exe plus `config/config.example.json`, `LICENSE` and
`THIRD-PARTY-NOTICES.txt` (add every new package to it); the
user's settings are in `%LocalAppData%`, never in the zip. `publish.ps1` runs the tests and builds the zip; the user tests that exact
zip before it is published, so never rebuild between their test and the upload.

From v1.4.0, once the repo is public, a build to test is a pre-release instead of a draft, so the bench's runner can update
to it. One per version, with the single tag `vX.Y.Z-test`. Commit and push first: the zip must be built from the commit the
tag points at, or the runner offers it forever.

```bash
# first build
git tag v1.5.0-test && git push origin refs/tags/v1.5.0-test
gh release create v1.5.0-test <zip> --verify-tag --prerelease --title "v1.5.0-test" --notes-file <notes.md>
# later builds: the zip first, then the tag, so a runner that checks in between is never offered the old zip as new
gh release upload v1.5.0-test <zip> --clobber && gh release edit v1.5.0-test --notes-file <notes.md>
git tag -f v1.5.0-test && git push -f origin refs/tags/v1.5.0-test
# release: tag as usual, then turn the pre-release into it, keeping the tested zip
git tag -a v1.5.0 -m "v1.5.0" <commit> && git push origin v1.5.0
gh release edit v1.5.0-test --tag v1.5.0 --verify-tag --title "v1.5.0" --prerelease=false --latest
git push origin :refs/tags/v1.5.0-test && git tag -d v1.5.0-test
```

## Never commit

Benchmark executables/installers, driver packages, screenshots or GPU-Z dumps, `config.local.json`, `driver-install.json`, `form-history.json`, `inventory-cards.json`, `game-presets.json`, `step-sets.json`, `hidden-dimmers.json`, job logs, Steam's `loginusers.vdf`, TeraBox
cookies/tokens/Playwright profiles (`.playwright-profile/`). Never copy a real GPU-Z dump into test fixtures; write a
small hand-made sample in the same format instead. `.gitignore` covers these (including global `*.exe`, `*.png`, `*.dll`); PNG test
fixtures must go under `tests/**/Fixtures/` to be un-ignored.
