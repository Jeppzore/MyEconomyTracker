# Release validation

This file records the checks performed on the first implementation. It must distinguish implemented behavior from target compatibility that has not been exercised.

## Confirmed activity removal — 15 December 2026

The Release build passes with **zero warnings and errors**. All **99 core/storage regression checks**, **53 WPF component checks**, and **11 portable launch checks** pass: **163 checks** in total, including the previous budget and Tracker workflows. The new ZIP launches with its bundled runtime and preserves saved data across a second launch.

The new checks verify that removing an activity deletes its ticks, goal/target, and achievement in one transaction while preserving same-title siblings, the other person, financial goals, other months, and their achievement dates. They also cover invalid ownership, interrupted-removal rollback, reusing a freed slot, deleting an untargeted activity, deleting the last activity, backup/restore, restart persistence, and rollover without reviving older deleted activities. Removing the last activity retains the person's name and a fresh empty editor; the data format stays at version 3.

WPF checks open the actual confirmation dialog and verify that no deletion has happened while it is open. Cancel is the default, Cancel and closing the dialog preserve all data, and the explicit Remove activity button performs the deletion and rebuilds the daily table. The confirmation, updated six-activity layout at minimum window size, and the table after removal were visually inspected. Full manual keyboard/pointer and additional Windows target compatibility checks remain separate.

## Three activities per person — 15 December 2026

The Release build passes with **zero warnings and errors**. All **88 core/storage regression checks**, **45 WPF component checks**, and **11 portable launch checks** pass: **144 checks** in total, including the previous budget and single-activity workflows. The new ZIP launches with its bundled runtime and preserves saved data across a second launch.

The additional checks cover three activities for each of two people, rejecting a fourth activity, independent ticks and optional targets, isolated achievement corrections, duplicate activity titles, renaming, clearing a single target, copying all six activities and capped targets between months, independent history, and backup/restart persistence. Real format 2 database and backup fixtures migrate to format 3 with the original person, activity title, ticks, goal identity, target, and achievement date preserved. Repeated reads before saving also retain stable activity identities; format 1 migration remains covered.

WPF checks exercise adding all six activities through the real controls, separate checkbox actions, per-activity goal cards, future-day disabling, and month navigation. Six-activity renders at 1440 × 960 and 1000 × 720 were visually inspected. Full manual keyboard/pointer and additional Windows target compatibility checks remain separate.

New saves and backups use format 3. Older formats 1 and 2 are read and upgraded by the new app; older apps cannot read format 3. The portable package is built in a separate directory, preserving the existing release and its Data folder.

## Monthly Tracker validation — 15 December 2026

The Release build passes with **zero warnings and errors**. All **69 core/storage regression checks**, **34 WPF component checks**, and **11 portable launch checks** pass: **114 checks** in total, including the original financial workflows. Portable checks extracted the new ZIP, launched its executable twice using the bundled runtime, and confirmed saved data survived the second launch.

Tracker checks cover one or two people, separate activities and day counts, optional targets, immediate achievement awards and revocation, renaming without losing progress, clearing targets without clearing ticks, future-date rejection, calendar lengths of 28/29/30/31 days, skipped-month copying, target caps, independent month snapshots, restart persistence, and backup/restore. Real version 1 database and backup fixtures load with their original financial data and empty daily tracking defaults; a subsequent save writes format 2.

The WPF checks exercise the actual setup fields, checkbox actions, invalid target validation, a second person without a target, day-based goal and achievement cards, editing a goal through Tracker, and month navigation with preserved history. Rendered Tracker layouts at 1440 × 960 and 1000 × 720, plus the Tracker achievement page, were visually inspected. These are component checks and rendered previews; full manual keyboard/pointer and additional Windows target compatibility checks remain separate.

The updated portable app is packaged separately because the existing release directory contains Data. The original release directory and its data are preserved. The README describes format 2 and the need to retain an older backup for downgrades.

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
