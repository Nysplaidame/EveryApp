# ADR 0002: UI framework for the per-paste copy window

- **Status:** Accepted (gate passed: every option's cold median is well under 1000 ms)
- **Date:** 2026-12-08
- **Probes:** `spikes/startup/` (throwaway, not in the solution or CI): `WpfProbe/`, `WinUiProbe/`, `measure.ps1`

## Context

Ferry's copy window opens on every Ctrl+V in Explorer, so its start-up time is what the user feels. Spec target:
the window is on screen in about one second from a cold start (nothing cached). Two candidate frameworks, both on
.NET 10: **WPF** (with the Fluent theme that ships in .NET 10) and **WinUI 3** (Windows App SDK, unpackaged,
self-contained, because Ferry is a plain zip with no installer or Store package).

## Method

Each probe is the same small window: title "Ferry", a text line, a progress bar, and Pause and Cancel buttons. It
records the milliseconds from `Process.GetCurrentProcess().StartTime` to its first rendered frame (WPF:
`ContentRendered`; WinUI: first `CompositionTarget.Rendering` after `Activated`), writes the number to a file and
exits.

`measure.ps1 -Exe <probe> -Runs 10`: one untimed warm-up run, then 10 warm runs (median, max); then 5 cold runs.
Before each cold run it opens every file under the probe's folder and under the .NET shared runtime folders once
with `FileOptions 0x20000000` (no buffering), the no-admin cache drop used for the HDD bench. Everything ran
non-elevated.

Machine: the owner's PC, Windows 11 24H2, NVMe SSD system drive, .NET 10.0.15 runtime. Builds are framework-
dependent (`dotnet publish -c Release -r win-x64 --self-contained false`), plain and with
`-p:PublishReadyToRun=true`. WinUI uses Windows App SDK 1.8 with `WindowsPackageType=None` and
`WindowsAppSDKSelfContained=true`.

## Results (milliseconds, process start to first frame)

| Option | Warm median | Warm max | Cold median | Cold max | Publish folder |
|---|---|---|---|---|---|
| WPF, framework-dependent | 452 | 464 | 447 | 450 | 0.2 MB |
| WPF, ReadyToRun | 455 | 477 | 445 | 462 | 0.2 MB |
| WinUI 3, framework-dependent | 324 | 334 | 331 | 336 | 139 MB |
| WinUI 3, ReadyToRun | 321 | 324 | 321 | 326 | 152 MB |

Warm = 10 runs, cold = 5 runs each. Cold runs (ms): WPF 450 432 447 450 447; WPF R2R 445 442 462 461 443; WinUI 325 326 331 334 336; WinUI R2R 314 321 321 326 326.

## Caveats

- **The cold numbers are barely different from the warm ones.** On an NVMe drive the files load fast either way,
  and the cache drop only covers the app's folder and the .NET runtime, not Windows' own system DLLs. Treat
  "cold" as an approximation. A true first-boot run on an HDD system drive would be slower for every option.
- The probe window is small. The real copy window adds a file list and progress updates; start-up of the real
  window must be re-measured when it exists (plan Task 11).
- ReadyToRun made no measurable difference for these tiny probes (WPF's own framework is already precompiled).
  It may matter once the window has real code.
- WinUI's lower number is partly because it draws less before its first frame. The difference in feel is small.

## Decision

Use **WPF** for the copy window. Its cold median (about 450 ms) is less than half the one-second target, so it
meets the gate with room to spare, and it keeps the download small: the WPF window adds nothing to the zip, while
WinUI 3 would add about 139 MB of Windows App SDK files to every copy of Ferry and a second runtime to keep
patched. WinUI 3 is about 120 ms faster to first frame, which nobody will notice, so it does not earn that cost.
Use plain framework-dependent builds for now; turn ReadyToRun on only if the real window measures slower than
the target.

## Consequences

- The copy window is a WPF project using the .NET 10 Fluent theme (`ThemeMode`); the theme API is marked
  experimental in .NET 10, so the project suppresses warning WPF0001 and we watch for changes in later .NET
  releases.
- Start-up budget for the real window: re-measure with `measure.ps1` when the window is built, against the same
  one-second cold target.
- Keeping the helper (tray, Ctrl+V hook) separate from the window process stays as in the spec: the helper
  starts the window, and the window is the only part that loads WPF.
- If the target is later missed, WinUI 3 is a known, buildable alternative (the probe works), at the size cost
  above.
