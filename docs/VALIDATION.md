# Release validation

This file records the checks performed on the first implementation. It must distinguish implemented behavior from target compatibility that has not been exercised.

## Automated checks

Run the executable regression suite with:

```powershell
dotnet run --project tests/MyEconomyTracker.Checks -c Release
```

All **37 regression checks passed** on 6 December 2026. They cover exact SEK parsing, budget thresholds, month isolation, assigned savings, ongoing accumulation, saving and spending achievement timing, corrections, repeated completion, deleted goals, SQLite persistence, rejected and failed transactions, backup images and dates, portable data moves, malformed archives, path traversal, empty backups, and future database versions.

## Desktop checks

All **18 WPF component checks passed** on 6 December 2026. They instantiate the real application screens and check the seven grids and row counts, income commits, displayed and persisted totals, invalid amount handling, an actual DataGrid edit and decimal binding, goal rendering, achievement rendering and dates, savings assignment, the minimum window layout, dark backgrounds, spending goal fields, the goal dialog's Save action, and persistence after closing.

Rendered previews were inspected for the budget at normal and minimum sizes, the savings column, goal creation, spending goal creation, goals, and achievements. These checks caught and fixed the window background's initial white fallback. Previews are generated under `.artifacts/desktop-checks`.

The external desktop inspection helper failed twice with `unknown or expired node_repl continuation`. Full manual keyboard and pointer interaction through that helper was therefore not completed. The WPF component checks are not a substitute for that manual interaction check.

## Windows targets

- Windows 10 22H2 Home/Pro x64: implementation target; a separate machine or VM is needed for compatibility verification.
- Current host: Windows build **26300.9974**, x64. WPF component checks and rendering ran here. The OS reports the legacy product name `Windows 10 Home` with display version `26H2`; this build must not be presented as Windows 10 22H2 compatibility evidence.
- Stable Windows 11 x64: full manual compatibility checks on a representative stable build remain to be performed.

Modern .NET's official Windows support list does not list generic Windows 10 Home/Pro. Actual launch and workflow testing on those editions is required before claiming verified compatibility. See [Microsoft's Windows support table](https://learn.microsoft.com/en-us/dotnet/core/install/windows#supported-versions).

## Stage status

All six implementation stages are present in source: desktop foundation, monthly budgets, goals/images, achievements/corrections, backup/restore, and portable publishing. The Release build is clean, with warnings treated as errors. Package restore includes NuGet vulnerability auditing and passes with the pinned dependencies.

The publish script includes .NET **10.0.15** and produces a ZIP with no user Data folder. The first launch creates Data beside the app.

All **11 portable smoke checks passed**: extract the actual ZIP into a fresh folder, launch its executable, wait for the real tracker window, confirm the process loads `coreclr.dll` from the extracted portable folder, close normally, verify database creation, save a value, relaunch, and verify that value persists. The test removes its own extracted copy afterward. This brings the completed automated checks to **66**.

Run the portable smoke checks separately with:

```powershell
dotnet run --project tests/MyEconomyTracker.DesktopChecks -c Release -- --portable-smoke dist/MyEconomyTracker-win-x64.zip
```

Windows 10 22H2 and representative stable Windows 11 verification remain release validation limitations, rather than completed tests.
