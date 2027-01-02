# Automated GPU Bench Runner

A Windows tool for a GPU refurbishing bench. It runs a fixed set of benchmarks one by one on the installed card,
screenshots each result window, and saves the PNGs with per-step filename templates into per-step folders (a brand
subfolder for GPU-Z, a model subfolder for the rest). Screenshots wait in a staging folder and only move into the
synced folder once every step has finished, so a crashed or cancelled run uploads nothing. The TeraBox desktop
client's folder backup uploads them.

**Spec:** [GpuBenchRunner — Spec](https://claude.ai/artifact/QDyfBCRrwBRFeF9fwSXv2D)
(shareable doc with every decision; comment there to change requirements).

## Steps

| # | App | How it runs | Example output |
|---|-----|-------------|----------------|
| 1 | GPU-Z | `-dump file.xml` to pre-fill model/VRAM and check the PCIe lanes (warn + suffix `x8` when an x16 card runs narrower), then launch, wait for `TechPowerUp GPU-Z`, capture the Graphics Card tab of the discrete card | `GPU-Z\Galax\gpu_z_galax_gtx_750_slim_oc.png` |
| 2 | FurMark 2 | `furmark.exe --demo furmark-gl --width 1920 --height 1080 --vsync 0` (VSync from a form checkbox), our own timer from the first frame (10 min by default, set on the form), crop of its "Demo monitor" side panel (elapsed time, FPS, GPU temperature, usage, VRAM), kill | `FurMark\GTX 750\Galax_GTX_750_Slim_OC_FurMark_10_Mins.png` |
| 3 | OCCT | VRAM test (100 %, 10 min by default, set on the form) written into `OCCT.config.json`, then clicks and pixel checks on OCCT's window (START, support pop-up, Monitoring panel); crop of the GPU section and status panel | `OCCT\GTX 750\Galax_GTX_750_Slim_OC_OCCT_Vram_Test.png` |
| 4 | Unigine Heaven | `Heaven.exe` with the launcher's args (windowed) plus the form's resolution (1920x1080 by default, down to 640x360 for legacy cards)/API/quality/tessellation, F9, wait for the results dialog, crop of dialog + overlay | `Heaven\GTX 750\Galax_GTX_750_Slim_OC_Stock_Performance.png` |
| 5 | Game benchmark | Optional, off by default: puts Steam in offline mode, writes the chosen graphics preset and resolution into the game's settings, starts Tomb Raider (2013), Rise or Shadow of the Tomb Raider straight into the game, chimes, and waits up to 15 min while you run its benchmark, take an MSI Afterburner screenshot and quit (see [Game benchmark](#game-benchmark)) | `RotTR Benchmark\Galax\Galax_GTX_550_Ti_V2_RotTR_Benchmark_High.png` |
| 6 | TeraBox | The desktop client's folder backup uploads the master folder; the app starts the client (as the signed-in user, not admin) on launch and after each passed job when it is not running, and shows its state on the form; its Open button starts it or brings its window to the front | — |
| 7 | Inventory sheet | Optional: Load a card by its Card ID to fill Brand/Model/Variant from the Google inventory sheet; when the job ends, each step's result ticks or unticks POST?, Stress Test?, VRAM Test?, Benchmark?, and Cleaned?, Stable? and Overall Condition are set (see [Inventory sheet](#inventory-sheet)) | — |
| 8 | MSI Afterburner | After every GPU-Z detection, Afterburner's GPU and memory graphs get the GPU's model and memory type as group names and move to the top of its OSD, which Heaven's screenshot shows; Afterburner restarts only when that changes anything (see [MSI Afterburner overlay](#msi-afterburner-overlay)); the row's Open button starts Afterburner or brings its window up from the tray, and Relabel names the graphs after the form's model when GPU-Z only knows the series | `GTX 1080 Ti` / `GDDR5X` lines |

## Status

| Milestone | Scope | State |
|-----------|-------|-------|
| M0 | Solution layout, config, filename templating + tests, window finder, DPI-aware capture, interfaces | done |
| M1 | GPU-Z and FurMark 2 steps, step runner, temperature watchdog (85 °C warning, 95 °C abort), console + countdown, crash abort, Cancel, staging, `publish.ps1` and release `v0.1.0` | done (`v0.1.0`) |
| M2 | OCCT VRAM and Unigine Heaven steps, Heaven settings on the form, scaled displays, release `v0.2.0` | done (`v0.2.0`) |
| M3 | Start the TeraBox desktop client on launch, release `v0.3.0` | done (`v0.3.0`, fix `v0.3.1`) |
| M4 | Inventory spreadsheet: load a card by Card ID, write each step's result back, release `v1.0.0` | done (`v1.0.0`, fix `v1.0.1`) |
| v1.1.0 | MSI Afterburner overlay: label its GPU and memory graphs with the detected GPUs, release `v1.1.0` | done (`v1.1.0`) |
| v1.2.0 | Sound alerts: synthesized sounds for the end of a job, temperature warnings and watchdog aborts, loud enough to hear across the room, release `v1.2.0` | done (`v1.2.0`) |
| v1.3.0 | Steam game benchmark: start Tomb Raider (2013), Rise or Shadow of the Tomb Raider straight into the game with a graphics preset, then file the Afterburner screenshot of its benchmark, release `v1.3.0` | done (`v1.3.0`) |
| v1.3.1 | Quality of life: GPU usage and fan, Lookup, cooler condition, job logs, rerun a failed step, step sets, a card check at Start, faster checks and startup | done (`v1.3.1`) |
| v1.4.0 | Driver install: the newest driver for the card (NVIDIA downloaded, AMD added by hand) from a local cache, DDU, restart, silent install; the runner updates itself from its GitHub releases, release `v1.4.0` | done (`v1.4.0`) |
| v1.4.1 | Driver install and uninstall remove only the driver of the current card's vendor; the other vendor's stays | in progress |

## Layout

```
config/
  config.example.json            committed defaults; this PC's settings go to %LocalAppData%\GpuBenchRunner
src/
  GpuBenchRunner.App/            WinForms UI (job form, step rows, console, Start/Cancel), runs as administrator
    Hardware/                    LibreHardwareMonitor temperature source
    Audio/                       WASAPI playback of the alert sounds on the chosen device (NAudio)
  GpuBenchRunner.Core/
    Naming/                      FileNameBuilder, CardInfo, CaseStyle
    Config/                      AppConfig, StepConfig, ConfigLoader, FormHistory
    Capture/                     WindowFinder, WindowCapture, ComboBoxControl, DpiAwareness
    Jobs/                        JobRunner (staging, crash abort), JobValidator, CrashProbe, ChildProcessGuard
    GpuZ/                        GPU-Z dump reader
    Heaven/                      launcher arguments, results-dialog detection and crop
    Occt/                        OCCT.config.json writer, window layout and pixel checks
    Monitoring/                  TemperatureWatchdog
    Steps/                       IBenchmarkStep, StepContext, GpuZStep, FurMarkStep, OcctStep, HeavenStep, GameStep
    Steam/                       Steam's libraries and offline mode, the games, their graphics presets
    Inventory/                   Google Sheets (service account sign-in, REST calls), card lookup, job results
    Afterburner/                 MSIAfterburner.cfg graph labels and order, closing and restarting Afterburner
    Sounds/                      alert sounds made from notes, WAV writer, AlertPlayer (repeats, mute, volume)
  GpuBenchRunner.Upload/         TeraBoxClient (checks and starts the desktop client), IUploader (unused)
tests/
  GpuBenchRunner.Core.Tests/     xUnit tests (naming, config, runner, GPU-Z dump, watchdog, capture)
publish.ps1                      builds the release zip
```

## Build and test

Requires Windows and the .NET 8 runtime; any .NET SDK 8.0 or newer builds it.

After cloning, enable the repo's git hooks once (the pre-push hook keeps `develop` PR-only):

```bash
git config core.hooksPath .githooks
```

```bash
dotnet build GpuBenchRunner.sln
```

```bash
dotnet test GpuBenchRunner.sln
```

Live tests that drive a real tool are skipped by default. To run the OCCT one (it opens OCCT in a narrow window to
check the hardware-bar scrolling, starts no stress test and restores OCCT's config), from an administrator
PowerShell:

```powershell
$env:GPUBENCHRUNNER_LIVE_OCCT = 'I:\Tools\OCCT\OCCT.exe'; dotnet test --filter LiveOcct
```

The inventory one only reads the sheet (it never writes), with the key from `%LocalAppData%\GpuBenchRunner`:

```powershell
$env:GPUBENCHRUNNER_LIVE_SHEET = '<spreadsheet ID>'; $env:GPUBENCHRUNNER_LIVE_CARD = '<a Card ID>'; dotnet test --filter LiveInventory
```

```bash
dotnet run --project src/GpuBenchRunner.App
```

The app asks for administrator rights (UAC) on every start: GPU-Z requires them, and the runner has to start,
switch and close GPU-Z without a prompt per run.

Build the release zip (runs the tests first):

```powershell
.\publish.ps1 -Version 0.1.0
```

## Configuration

The app reads `config/config.example.json` next to the exe and lays `config.local.json` from
`%LocalAppData%\GpuBenchRunner` over it when it exists. The local file only holds what this PC changes: the form writes each step's exe path and output folder,
FurMark's and OCCT's minutes, FurMark's VSync, the TeraBox path and the MSI Afterburner row into it. New defaults in a newer release's example therefore still apply.
You can also add keys by hand, e.g. `{ "steps": [ { "id": "furmark", "windowTimeoutSeconds": 90 } ] }`; steps are
matched by `id`.

The form has three tabs under the card: **Steps** (each step's row and its options; the tab shown when the form opens),
**Tools** (the TeraBox client, MSI Afterburner, the inventory sheet and Sound rows) and **Driver** (v1.4.0, below). The
tabs are as tall as the tallest tab needs and the console gets the rest of the window, also on a scaled display.

**Run for … minutes** under the FurMark and OCCT rows sets how long each runs: 10 minutes by default, at least 1. It is
saved as the step's `durationSeconds`, and FurMark's file name follows it (`…_FurMark_5_Mins.png`). A short run ticks the
inventory sheet like a full one.

Around the steps (v1.3.1):

- **Step set** (top of the Steps tab): ticks a set of steps. Six ship ready-made (Full, Quick check, Functional,
  Benchmark check, Temperature check, None); **Save set…** keeps the ticked steps under your own name in
  `step-sets.json`. The ticks themselves are remembered between runs (a passive card's FurMark untick isn't).
- **Card**: the loaded card's **Cooler** drop-down offers the choices of the sheet's own drop-down on that cell and
  writes a change to the sheet at once (picking Passive unticks FurMark for that card). Before a job, the runner asks
  (Start anyway or cancel) when GPU-Z's GPU differs from the Model, or the card runs on fewer PCIe lanes than it supports.
- **Lookup** (next to Detect, once GPU-Z has detected the card): opens the card in TechPowerUp's database the way
  GPU-Z's own Lookup does, the board's page when TechPowerUp has it, otherwise the GPU's. That link carries a checksum
  only GPU-Z makes, so the runner opens GPU-Z on the card for a moment and presses its Lookup button; when that can't be
  done it opens TechPowerUp's search for the model instead.
- **GPU temperature**: also shows the GPU's usage and fan speed; with several GPUs a drop-down picks the one shown
  (Hottest by default; the watchdog always acts on the hottest).
- **Job logs**: each job's console lines go to `%LocalAppData%\GpuBenchRunner\logs\<time> <card>\log.txt`, with any
  screenshot a check saved when it gave up (Heaven's dialog not found, FurMark's panel not found, OCCT not finished);
  only the last 10 jobs are kept. **Open log** opens the last one.
- **Rerun failed**: after a failed job (not a Cancel or a watchdog abort), runs only the failed and skipped steps for
  the same card, keeping the passed steps' screenshots, then saves them all.
- If the runner closes during a job without bringing a screen dimmer back, its next start does.

The **Driver** tab (v1.4.0) puts the newest driver on the card in the bench, on demand:

- **Card** shows the card's installed driver and the newest one known for it; **Check for newer** asks NVIDIA's own
  driver lookup (NVIDIA cards) by the card's device ID, so it also works while the card has no driver and Windows calls
  it "Microsoft Basic Display Adapter". Start warns in the console when the installed driver is older.
- **Install driver** gets the newest package for the card, removes the card's old driver with
  [DDU](https://www.wagnardsoft.com/) (its path on the tab), restarts Windows and installs the package silently. The
  runner carries on by itself after the restart: a scheduled task starts it at sign-in, with administrator rights and no
  UAC prompt. With **Install in Safe Mode** ticked, DDU runs in Safe Mode (one more restart). Sign in after the restart,
  or let Microsoft's Autologon do it; the tab says whether auto sign-in is on. The runner never handles the password.
- DDU removes only the driver of the current card's vendor: with an AMD card in the bench an installed NVIDIA driver
  stays, and the other way round. This goes for uninstalling too.
- With nothing to remove (a card without a driver, or one you uninstalled first), **Install driver** skips DDU and the
  restart and installs right away, also with **Install in Safe Mode** ticked. DDU still runs when Windows holds a driver
  of the same vendor for another card, as after swapping to a card the old driver doesn't support.
- NVIDIA's driver is downloaded: the newest WHQL driver NVIDIA offers for the card (Game Ready for GeForce, NVIDIA's
  driver for professional cards for Quadro), else the newest for Windows 10 64-bit, else for Windows 8 64-bit (the
  GeForce 6 and 7 series' 309.08, installed in Windows 8 compatibility mode).
- AMD drivers are added by hand: download one package per family that shares a driver (one for the HD 2000/3000/4000
  series, one for the HD 5000/6000 series…) and add it with **Add package…**: **Installer or zip…** for the download itself, or
  **Unpacked folder…** for the folder an installer unpacked itself to (AMD's go to `C:\AMD`; when the runner can't
  unpack an installer, run it once, cancel it and add that folder). NVIDIA packages can be added the same way.
- The **driver cache** (default `%LocalAppData%\GpuBenchRunner\drivers`) keeps each package unpacked in a folder of its
  own, without NVIDIA App, GeForce Experience or AMD Gaming Evolved (the display driver, HD Audio for the TV's sound,
  PhysX and the vendor's control panel stay). A card gets the newest package whose `.inf` files list its hardware ID; an
  older package is deleted only once a newer one supports all its cards.
- **Swapping cards**: after an NVIDIA install the runner also adds the package's `.inf` for any board (`nv_dispi.inf`)
  to Windows' driver store, since NVIDIA's installer only leaves the one for the fitted board. The next card that driver
  supports then gets it by itself; one it doesn't support needs **Install driver**.
- Before DDU runs, the runner keeps Windows from installing drivers from Windows Update by itself. This covers every
  device, not just graphics cards, and stays on. To undo it, run in PowerShell as administrator:

  ```powershell
  Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching' SearchOrderConfig 1
  Remove-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate' ExcludeWUDriversInQualityUpdate
  ```
- **Uninstall driver and restart** removes the card's driver with DDU and restarts without installing one;
  **Restart in Safe Mode** restarts into Safe Mode with the runner started there (only the Driver tab works in Safe
  Mode), where the button restarts normally.

Per step: `exePath`, `args`, `vsync` (FurMark), `durationSeconds`, `windowTitle` + `windowMatch` (`Contains` / `Equals` / `Regex`),
`windowTimeoutSeconds`, `localFolder`, `subfolderTemplate`, `fileNameTemplate`, `caseStyle`.
Global: `watchdog` (`warnTemperatureC` 85, `maxTemperatureC` 95, `pollSeconds`; with several GPUs, such as an SLI pair or
a dual-GPU card, it watches every non-integrated GPU and acts on the hottest), `stagingFolder` (empty =
`%LocalAppData%\GpuBenchRunner\staging`), `teraBox.clientExePath`, `afterburner` (`enabled`, `exePath`; below), `driver` (`dduPath`, `cacheFolder`, `installInSafeMode`; all set on the Driver tab) and `inventory` (below). Exe paths and output folders picked in the
form are saved to `config.local.json` (each step row's **Open** opens the card's saved screenshot in the default image
viewer, or its folder when it is not saved yet); earlier card values are kept in `form-history.json` and suggested as you type in Brand, Model, Variant and Suffix (any
value containing the text, ignoring case). Both live
in `%LocalAppData%\GpuBenchRunner` with the staging folder, so the runner folder can be replaced or deleted freely.
Files left next to the exe by an older version are moved there on first launch. Set `GPUBENCHRUNNER_DATA_DIR` to use
another settings folder, e.g. for a test run.

### MSI Afterburner overlay

Heaven's screenshot includes MSI Afterburner's on-screen display. After every GPU-Z detection (startup, Detect, or
GPU-Z's path chosen), the **MSI Afterburner** row's checkbox (on by default) names Afterburner's graphs after the card:

- GPU temperature, usage, core clock, power and voltage get the GPU's model (`GTX 1080 Ti`); memory usage and memory
  clock get its memory type (`GDDR5X`, the maker in brackets dropped).
- They move to the top of Afterburner's list in that order, so their lines come first in the OSD, above CPU and RAM.
- With several GPUs (SLI, or a dual-GPU card such as the GTX 690) each group gets the GPU's number (`GTX 690 1`,
  `GTX 690 2`, `GDDR5 1`, `GDDR5 2`), every GPU line before every memory line.

Everything else in Afterburner is left as it is. Afterburner only reads its settings file
(`Profiles\MSIAfterburner.cfg`) when it starts, so when something would change the runner asks it to exit (never kills
it), edits the file, saves a copy of the old one to `%LocalAppData%\GpuBenchRunner\MSIAfterburner.cfg.bak` and starts
it again. When the graphs already match, Afterburner is not touched. The row's path is found by itself from the
running Afterburner or `C:\Program Files (x86)\MSI Afterburner`; set it when Afterburner lives elsewhere. Afterburner unticks some graphs after a card swap (GPU
voltage, say), even when the new card has the sensor: the runner ticks the card's graphs again and the console names
them; a graph stays empty when the card really has no sensor for it. Afterburner also keeps its graph list named for
the old GPU count until Apply is pressed in its properties ("GPU temperature" after a swap to a dual-GPU card, which
wants "GPU1 temperature" and "GPU2 temperature"): the runner adds the new names itself, with the same OSD settings as
the old graph, and the console names them. A missing Afterburner, one that won't exit, or one that lists none of the
detected GPUs' graphs under any name is a console warning, never a job failure. The row's **Open** button starts
Afterburner or brings its window up from the tray (it launches the exe again, which Afterburner answers by showing its
existing window); it is greyed out while a job runs and while the graphs are being relabelled.

GPU-Z only knows the series of some old AMD cards ("HD 6800 Series", "R9 200 Series"). For those, load the card from
the sheet (or type its model) and press **Relabel**: the GPU graphs get the **Model** box's model instead of GPU-Z's
name, every GPU of an SLI pair or dual-GPU card included, while the memory graphs keep GPU-Z's memory type. It works with
the checkbox ticked or not, needs a GPU-Z detection first (for the GPU count and memory type), and is greyed out like
**Open**. The next GPU-Z detection labels the graphs with GPU-Z's name again.

### Sound alerts

The runner plays a sound when something happens, loud and distinct enough to hear from across the room. The sounds
are made in code from a few notes at startup (no audio files), every one at the same peak loudness:

| Event | Sound | Repeats |
|-------|-------|---------|
| Job finished, every step passed | three rising bell notes | every 30 s |
| Job finished with a failed step (OCCT VRAM errors included), or a crash or error stopped it | two buzzing notes sliding down | every 30 s |
| Temperature above 85 °C during a job | two short beeps | once per job |
| Watchdog abort (above 95 °C) | a fast high/low siren | every 10 s |
| Results written to the inventory sheet | one soft bell note | once |
| The Game step's game has opened (your turn) | two bell notes a fifth apart, twice | once |

A repeating sound stops when you click anywhere on the form or press a key in it, when a new job starts, or by itself
after 5 minutes (`sounds.jobEndRepeatSeconds`, `abortRepeatSeconds`, `repeatMinutes`). A Cancel and console warnings
are silent. The **Sound** row holds the output device, **Test** (plays every sound in turn, even muted; it reads
**Stop** while playing, to end it early), **Mute** and a **Volume** slider on top of Windows' own volume.

On the bench the sound goes to the TV through the tested card's HDMI audio, so every card brings its own playback
device ("SAMSUNG (NVIDIA High Definition Audio)"). The device list keeps the choice by its name without the driver part
in brackets (`SAMSUNG`), so the same TV is found again behind the next card, whatever Windows' default is. When it isn't
connected (a card without HDMI audio, or its audio driver missing) the console warns at startup and before each job,
and the sounds play on Windows' default. A sound that can't play is a console warning, never a job failure.

To try the sounds outside the app, write them as WAV files:

```powershell
$env:GPUBENCHRUNNER_SOUND_SAMPLES = "$PWD\artifacts\sound-samples"; dotnet test tests/GpuBenchRunner.Core.Tests --filter SoundSampleExport
```

### Game benchmark

The Game step (after Heaven, unticked by default) is the proof that the card runs real games: you record the game's
own benchmark with your phone while the runner does the rest.

1. Steam is put in offline mode (no updates, pop-ups or network): when it isn't already, a running Steam is closed,
   `WantsOfflineMode` is set in its `config\loginusers.vdf` (a copy goes to `loginusers.vdf.bak` in
   `%LocalAppData%\GpuBenchRunner`) and Steam is started in the tray. It stays offline afterwards, and the console
   says so after the job: Go Online in Steam's menu brings it back.
2. The chosen preset and resolution are written into the game's graphics settings (its registry key).
3. The game's exe starts with `-nolauncher` and its Steam app ID set, so it goes straight into the game without
   Steam's window or the game's own launcher. When its window opens a two-note chime calls you to the bench.
4. Run the in-game benchmark, take a screenshot of its results with MSI Afterburner's screen capture hotkey, and quit
   the game. After 15 minutes (`durationSeconds`) the runner closes the game itself.
5. The last Afterburner screenshot of the game since it started (named after its exe, `ROTTR_2026_…png`, in
   Afterburner's screen capture folder) becomes the step's PNG; it leaves Afterburner's folder once saved.

| Game | Steam app ID | Short name | Folder and file |
|------|--------------|------------|-----------------|
| Tomb Raider (2013) | 203160 | `TR2013` | `TR2013 Benchmark\Palit\Palit_GT_430_Low_Profile_x8_TR2013_Benchmark_Medium.png` |
| Rise of the Tomb Raider | 391220 | `RotTR` | `RotTR Benchmark\Galax\Galax_GTX_550_Ti_V2_RotTR_Benchmark_High.png` |
| Shadow of the Tomb Raider | 750920 | `SotTR` | `SotTR Benchmark\Zotac\Zotac_GTX_960_Blower_Fan_SotTR_Benchmark_High.png` |

The step's row holds Steam's exe (found from its registry key), the master folder the game folders go in, and a line
with the game, its preset, **Save preset…**, **Delete** and the resolution (16:9 from 640x360 to 3840x2160, 1920x1080 by
default, the same list as Heaven's). To save a preset,
start the game once from Steam, pick the preset in its menu or launcher, quit it, then press **Save preset…** and name
it the way it should read at the end of the file name (`High`); presets go to `game-presets.json` in
`%LocalAppData%\GpuBenchRunner` and never carry the resolution. The step is optional: a failed game run (no
screenshot, a crash) fails only that step, with the failure sound at the end of the job, and the other steps'
screenshots are still saved. It ticks nothing in the inventory sheet; Benchmark? stays Heaven's.

### Inventory sheet

The runner can read cards from the Google inventory spreadsheet and write each job's results back. It signs in as a
Google service account, so there is no sign-in to renew:

1. In [Google Cloud Console](https://console.cloud.google.com/), create a project, enable the **Google Sheets API**,
   create a service account, and add a JSON key to it (Keys → Add key → JSON).
2. Save the key as `%LocalAppData%\GpuBenchRunner\google-service-account.json` on the bench PC (or set
   `inventory.serviceAccountKeyPath`). Never put it in the repo or the runner folder.
3. Share the sheet with the service account's email (`...@....iam.gserviceaccount.com`) as an **editor**.
4. Paste the sheet's link into the form's **Inventory sheet** box; its status shows the account it signed in as.

On the form, type a **Card ID** and press **Load** (or Enter). As you type, a drop-down suggests the Card IDs that
contain the text anywhere (ignoring case; those starting with it first), each with its model and Overall Condition.
Clicking one, or picking it with the arrow keys and Enter, only fills the box: Load or a second Enter loads it. The list
is read from the sheet at startup, after each job, whenever the sheet is read anyway (Load, writing results, a new
sheet link) and with **Refresh**, and saved to `inventory-cards.json` next to the form history, so suggestions work
as soon as the form opens and when the sheet can't be reached. Brand comes from Manufacturer, then Model and Variant;
Suffix stays as typed. A model with a `?` (not identified yet) is replaced by GPU-Z's, with a warning. The Overall
Condition shows next to the ID, and a condition other than Unknown or Fully Functional logs a warning (the card was
found defective before). A passive cooler unticks FurMark; ticking it again asks to confirm at Start. Each step row's
**Passed** box shows the sheet's checkbox.

When a job ends (passed, failed, crashed or aborted by the watchdog; a Cancel writes nothing), the card's row gets:

| Column | Written |
|--------|---------|
| POST?, Stress Test?, VRAM Test?, Benchmark? | ticked when GPU-Z, FurMark, OCCT, Heaven passed, unticked when it failed (OCCT VRAM errors and a watchdog abort count as failures); a step that didn't run is left alone |
| Cleaned? | always ticked |
| Stable?, Overall Condition | only when the job included GPU-Z, OCCT and Heaven: all three passed → ticked and Fully Functional, otherwise unticked and Unstable |

The row is found again by its Card ID when writing, so sorting the sheet in between is fine. If the sheet can't be
reached, the runner tries 3 times, then keeps the results for the **Write results** button; loading another card,
starting a job or closing the app first asks whether to discard them. Without a loaded card a job writes nothing.
Columns are found by their header names (`inventory.columns`), in the tab `inventory.sheetName` with headers on row
`inventory.headerRow`.

### Filename templates

Tokens: `{brand}` `{model}` `{variant}` `{suffix}` (filled from the job form), and `{game}` and `{preset}` (the Game
step's short name and preset; blank elsewhere), and `{minutes}` (the step's timer: FurMark's and OCCT's minutes). The filled text is split into
words on spaces, `_`, `-` and any character that is not a letter, digit, `.` or `+`; empty words drop out (so a
blank `{suffix}` leaves no stray `_`), and words are joined with `_`.

| `caseStyle` | Rule | Template → result for Galax / GTX 750 / Slim / OC |
|-------------|------|----------------------------------------------------|
| `LowerSnake` | every word lowercased | `gpu_z_{brand}_{model}_{variant}_{suffix}` → `gpu_z_galax_gtx_750_slim_oc` |
| `AsTyped` | every word kept exactly as typed | `{brand}_{model}_{variant}_{suffix}_FurMark_{minutes}_Mins` → `Galax_GTX_750_Slim_OC_FurMark_10_Mins` |

`subfolderTemplate` uses the same tokens but keeps spaces and case, so `{model}` → `GTX 750`; it may hold several
levels (`{game} Benchmark\{brand}`). A file that already
exists is overwritten, always with a lowercase `.png`.

## Capture

The process is per-monitor DPI aware (PerMonitorV2). A capture restores the window, brings it to the front
and checks that nothing covers it (retrying harder for about 2.5 s; a window that stays covered is a console
warning), reads its visible bounds with
`DWMWA_EXTENDED_FRAME_BOUNDS`, clips them to the monitor's usable area (so a screen-sized FurMark or Heaven
window never captures the taskbar or an off-screen strip), waits 300 ms to settle, then `CopyFromScreen`s it to
PNG. 3D apps must run windowed and unobscured: a borderless full-screen window captures a stale frame. Every pixel check works
the same way, so a window that lost the focus during a run (a click on the runner's form to stop a sound, a pop-up)
is brought back before it is read: Heaven's results check, which looks every 2 s, re-focuses Heaven first.

A screen dimmer that darkens the monitor with a see-through overlay (such as Dimmer) would darken every screenshot and
break FurMark's and OCCT's colour checks, so the runner hides its overlay for the length of a job and shows it again
when the job ends, however it ends, or when the runner closes. The dimmer keeps running with its own settings; the
console names it.

Scaled displays (e.g. a 1080p TV at 150%) work: FurMark and GPU-Z are DPI aware already; Heaven is started with
Windows' `HighDpiAware` compatibility layer so its window keeps its resolution (1920x1080 by default) instead of being stretched; OCCT keeps the
size its positions were measured at (1525x900 × the display scale, shrunk to fit the screen) and its click and pixel
positions are scaled with the window's DPI; the form opens
maximized when it would not fit. OCCT cannot shrink below about 900x705 at 100%, so on a 1080p screen its step needs a
display scale of 150% or less (125% and 150% fit; at 175% the step stops with a message).

## Runner updates

From v1.4.0 the runner updates itself, from the **Runner updates** row on the Tools tab. It checks and downloads nothing
until you press a button.

1. **Check for updates** asks GitHub for the newest release and shows it next to the current version. The code in
   brackets is the commit a build was made from, which tells two test builds of one version apart.
2. **Update** shows what changed and asks. If you agree, it downloads the zip (about 70 MB), checks its SHA-256 against
   GitHub's, and closes. A small window swaps the files and opens the new version. If the new version doesn't open
   within a minute, the old one is put back and says so in the console.
3. **Roll back** returns to the version before this one. Only that one is kept, in the `previous` folder next to the exe.
   The version you leave is offered again at the next check.

Tick **Include test builds** to be offered builds published for testing before their release. The buttons are greyed out
during a job, during a driver install and in Safe Mode.

## Releases

Each milestone is published as a GitHub release (`v0.1.0` for M1, `v0.2.0` for M2, `v0.3.0` for M3, `v1.0.0` for M4);
a fix the bench needs before the next milestone gets a patch release (`v0.3.1`). Download
`GpuBenchRunner-vX.Y.Z-win-x64.zip`, unzip it (e.g. to `C:\GpuBench\Runner`) and run `GpuBenchRunner.exe`; the .NET
runtime is bundled. To update, use the runner itself ([Runner updates](#runner-updates)), or extract the new zip over the
old folder or into a new one: your settings live in `%LocalAppData%\GpuBenchRunner`, not in the runner folder, so they
stay either way. The exe is unsigned, so the first run shows SmartScreen (More info, then Run anyway).

## Never commit

Benchmark executables or installers, driver packages, screenshots or GPU-Z dumps, `config.local.json`, `game-presets.json`, `step-sets.json`,
`driver-install.json`, job logs, and TeraBox cookies/tokens. `.gitignore` enforces this; check `git status` before committing.

## License

The code (source, tests, scripts and the example config) is under the [MIT License](LICENSE). Everything else, which
is the app icon (`app.ico`) and the documentation, is © constance012, all rights reserved. The libraries inside the exe
keep their own licenses, listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). The benchmarks, games and drivers
the runner starts belong to their owners and are never part of this repo.
