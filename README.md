# Automated GPU Bench Runner

A Windows tool for a GPU refurbishing bench. It runs a fixed set of benchmarks one by one on the installed card,
screenshots each result window, saves the PNGs to per-app local folders with per-app filename templates, and
uploads them to TeraBox (per-app cloud folders).

**Spec and open questions:** [GpuBenchRunner — Spec](https://claude.ai/artifact/QDyfBCRrwBRFeF9fwSXv2D)
(shareable doc; comment there to clarify requirements).

## Steps

| # | App | How it runs | Example output |
|---|-----|-------------|----------------|
| 1 | GPU-Z | `-dump file.xml` to pre-fill name/vendor/VRAM, then launch, wait for `TechPowerUp GPU-Z`, capture | `gpu_z_galax_gtx_750_slim_oc.png` |
| 2 | FurMark 2 | `furmark.exe --demo furmark-gl --width 1280 --height 720`, our own 10-min timer, capture, kill | `Galax_GTX_750_Slim_FurMark_10_Mins.png` |
| 3 | OCCT | VRAM test at 100 % for 10 min via GUI automation (FlaUI, coordinate fallback) | `Galax_GTX_750_Slim_OCCT_Vram_Test.png` |
| 4 | Unigine Heaven | `Heaven.exe` with the launcher's args (windowed), F9, wait (timer + pixel check), capture | `Galax_GTX_750_Slim_Stock_Performance.png` |
| 5 | TeraBox | Playwright for .NET with a persistent logged-in profile, behind `IUploader` | — |

## Status

| Milestone | Scope | State |
|-----------|-------|-------|
| M0 | Solution layout, config, filename templating + tests, window finder, DPI-aware capture, interfaces | done |
| M1 | GPU-Z and FurMark 2 steps, step runner, temperature watchdog, log + countdown, Cancel | next |
| M2 | OCCT and Unigine Heaven | planned |
| M3 | TeraBox uploader | planned |

## Layout

```
config/
  config.example.json            committed example; copy to config.local.json (gitignored)
src/
  GpuBenchRunner.App/            WinForms UI (job form, step checkboxes, log, Cancel)
  GpuBenchRunner.Core/
    Naming/                      FileNameBuilder, CardInfo, CaseStyle
    Config/                      AppConfig, StepConfig, ConfigLoader
    Capture/                     WindowFinder, WindowCapture, DpiAwareness
    Steps/                       IBenchmarkStep, StepContext
  GpuBenchRunner.Upload/         IUploader (TeraBox implementation in M3)
tests/
  GpuBenchRunner.Core.Tests/     xUnit tests (naming, config example, title matching)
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

```bash
dotnet run --project src/GpuBenchRunner.App
```

## Configuration

The app reads `config/config.local.json` next to the exe if it exists, otherwise `config/config.example.json`.
To configure a bench PC:

```bash
cp config/config.example.json config/config.local.json
```

Then edit exe paths and folders. Rebuild (or copy the file next to the exe) so it lands in the output folder.

Per step: `exePath`, `args`, `durationSeconds`, `windowTitle` + `windowMatch` (`Contains` / `Equals` / `Regex`),
`windowTimeoutSeconds`, `localFolder`, `cloudFolder`, `fileNameTemplate`, `caseStyle`.
Global: `watchdog` (`maxTemperatureC`, `pollSeconds`; 90 °C is a placeholder until confirmed) and `upload`.

### Filename templates

Tokens: `{brand}` `{model}` `{variant}` `{suffix}` (filled from the job form). The filled text is split into
words on spaces, `_`, `-` and any character that is not a letter, digit, `.` or `+`; empty words drop out (so a
blank `{suffix}` leaves no stray `_`), and words are joined with `_`.

| `caseStyle` | Rule | Template → result for Galax / GTX 750 / Slim / OC |
|-------------|------|----------------------------------------------------|
| `LowerSnake` | every word lowercased | `gpu_z_{brand}_{model}_{variant}_{suffix}` → `gpu_z_galax_gtx_750_slim_oc` |
| `TitleCase` | first letter uppercased, rest as typed | `{brand}_{model}_{variant}_FurMark_10_Mins` → `Galax_GTX_750_Slim_FurMark_10_Mins` |

GPU-Z keeps the suffix by including `{suffix}` in its template; the other steps leave it out.

## Capture

The process is per-monitor DPI aware (PerMonitorV2). A capture restores the window, brings it to the front
(`SetForegroundWindow`, with an `AttachThreadInput` fallback), reads its visible bounds with
`DWMWA_EXTENDED_FRAME_BOUNDS`, waits 300 ms to settle, then `CopyFromScreen`s it to PNG. 3D apps must run
windowed and unobscured.

## Never commit

Benchmark executables or installers, screenshots or GPU-Z dumps, `config.local.json`, and TeraBox
cookies/tokens/Playwright profiles. `.gitignore` enforces this; check `git status` before committing.
