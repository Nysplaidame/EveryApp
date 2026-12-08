# ADR 0002: UI framework for the per-paste copy window

- **Status:** Accepted (gate passed on the measured numbers: every option is well under 1000 ms, warm and with the
  runtime and app files evicted from the cache; a true cold start on the HDD is re-checked in Task 12)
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

- **The cold numbers are barely different from the warm ones, and that is real, not a failed drop.** `measure.ps1`
  now proves the drop works before measuring: reading all ~1,900 probe and .NET runtime files through the normal
  buffered path takes about 110-140 ms when cached and about 480-560 ms right after the drop (about 4x slower,
  0 files failed to open). The drop therefore does evict those files. But on this NVMe drive the files a start-up
  actually touches cost only a few tens of milliseconds to re-read, and the drop does not cover Windows' own
  system DLLs, which stay cached. So "cold" here means "the app's files and the .NET runtime evicted", not a
  reboot. A start on an HDD system drive would be slower for every option; that is not measured yet and is
  re-checked with the real window on the HDD in Task 12.
- The first `ContentRendered` / `Rendering` callback fires slightly before the frame is actually on screen, so
  every number is a little optimistic by the same small amount for both frameworks.
- The probe window is small. The real copy window adds a file list and progress updates; start-up of the real
  window must be re-measured when it exists (plan Task 11).
- ReadyToRun made no measurable difference for these tiny probes (WPF's own framework is already precompiled).
  It may matter once the window has real code.
- WinUI's lower number is partly because it draws less before its first frame. The difference in feel is small.

## Decision

Use **WPF** for the copy window. Its cold median (about 450 ms) is less than half the one-second target, so it
meets the gate with room to spare, and it keeps the download small: the WPF window adds nothing to the zip, while
WinUI 3 would add about 139 MB of Windows App SDK files to every copy of Ferry and a second runtime to keep
patched. The size comparison assumes Ferry
ships framework-dependent on the installed .NET 10 Desktop Runtime; a self-contained WPF build was not measured and
would be larger. WinUI 3 is about 120 ms faster to first frame, which nobody will notice, so it does not earn that cost.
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
