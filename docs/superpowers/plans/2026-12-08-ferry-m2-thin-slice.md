# Ferry M2 Ctrl+V Thin Slice Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ctrl+V / Shift+Insert (and Cut + paste) in File Explorer is caught by a small tray helper and done by a per-job Ferry copy window over the existing engine, with a file-exists prompt and a normal Windows paste whenever Ferry declines.

**Architecture:** `Ferry.Helper` (Native AOT, raw Win32) owns the low-level keyboard hook, the clipboard snapshot, target lookup, the stock-paste fallback and the tray icon. For each accepted paste it starts `Ferry.App` (WPF) and hands it the job over two inherited anonymous pipes using the `Ferry.Handoff` protocol (ready → go commit point owned by the helper). `Ferry.App` validates the job, shows the copy window and runs `TreeCopier` unchanged.

**Tech Stack:** C# / .NET 10, `net10.0-windows`, x64; WPF with the built-in Fluent theme (subject to ADR 0002); Native AOT + `Microsoft.Windows.CsWin32` (source-generated COM, no `[ComImport]`); System.Text.Json source generation; xUnit v3 (`xunit.v3.mtp-v2`).

**Spec:** `docs/superpowers/specs/2026-12-08-ferry-m2-thin-slice-design.md` (approved 2026-12-08). Parents: `docs/superpowers/specs/2026-11-06-ferry-suite-v1-design.md` (§10 UI rules, §14 security) and `docs/adr/0001-explorer-interception.md` (paste catcher requirements A1–A10).

## Global Constraints

- Ferry refuses to run elevated; the helper and the window refuse too, with no bypass.
- The hook callback stays well under 1 ms (target: max < 1 ms, average < 0.1 ms), makes no allocations, opens no clipboard and makes no COM calls (ADR A1, A9, A10).
- The clipboard is never opened at paste time; only the snapshot taken on `WM_CLIPBOARDUPDATE` is used (ADR A10).
- Keystrokes are never re-injected (ADR A4).
- No double paste: the helper falls back only before it sends "go"; after "go" it never pastes.
- Helper budget: idle ≈0 % CPU, ≤40 MB RAM. Window on screen within about 1 s of the key press.
- Light/dark from the system, 100–200 % scaling, keyboard-only, colour only for meaning (blue working, green verifying/done, amber paused, red failed).
- Plain language in every user-facing string; strings in one resource file per app, tooltips in the tooltip resource file.
- `build.ps1` builds, tests and lints everything exactly as CI does; locked restore (`packages.lock.json` for every new project); warnings are errors.
- Public repo: no personal paths, drive letters or machine names in code or tests. Conventional Commits; commit trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- `DriveAwareScheduler.AcquireAsync` is never called on the UI thread (it can block ~3 s).

## Review Focus

- AltGr (Ctrl+Alt) + V on non-English keyboards types a character: it must pass through untouched → test in Task 5.
- A paste of tens of thousands of files with long (>260 chars) Unicode paths must hand off whole, not be truncated or refused → test in Task 4.
- The helper exiting (or crashing) after "go" must not stop the copy, and must never cause a second, stock paste → tests in Task 8 and Task 10.
- Holding Ctrl+V (auto-repeat) or pressing it twice fast must give one job per real press, never a burst of jobs → test in Task 5.
- Same-folder and target-inside-source checks must hold for case differences, trailing separators, UNC targets and the desktop → test in Task 10.

---

### Task 1: Gate A — paste hand tests (user) recorded in ADR 0001

**Files:**
- Modify: `docs/adr/0001-explorer-interception.md` (Manual test results table, R1–R15)

- [ ] **Step 1:** Build the spike: `dotnet build spikes/explorer-interception/PasteCatcher -c Release`. Expected: 0 warnings, 0 errors.
- [ ] **Step 2:** Ask the user to run Part A of `spikes/explorer-interception/MANUAL-TEST.md` (R1–R15, including `--swallow` for R12/R13) from a non-administrator window. Keys must be typed by the user (the catcher ignores injected keys by design); do not automate them.
- [ ] **Step 3:** Record each result in the ADR table (pass / fail / note; "TBD" only for skipped steps).
- [ ] **Step 4:** **Hard gate.** If R12, R13 or R14 fail, stop and report to the user; Tasks 5–9 do not start. Otherwise commit: `docs(adr): record the paste hand tests R1–R15`.

### Task 2: Gate B — start-up measurement → ADR 0002

**Files:**
- Create: `spikes/startup/WpfProbe/` (minimal WPF window with the Fluent theme, title "Ferry", a progress bar and two buttons)
- Create: `spikes/startup/WinUiProbe/` (the same window in WinUI 3, unpackaged, self-contained Windows App SDK)
- Create: `spikes/startup/measure.ps1`
- Create: `docs/adr/0002-copy-window-ui-framework.md`

- [ ] **Step 1:** Each probe prints, then exits: milliseconds from `Process.GetCurrentProcess().StartTime` to its first rendered frame (WPF: `ContentRendered`; WinUI: first `CompositionTarget.Rendering` after `Activated`).
- [ ] **Step 2:** `measure.ps1 -Exe <path> -Runs 10` runs a probe warm (10 runs, median and max) and cold (5 runs: before each, open every file under the probe's folder and the .NET shared runtime folders it loads once with `FileOptions 0x20000000`, the no-admin cache drop used for the HDD bench). Non-elevated.
- [ ] **Step 3:** Measure both probes, framework-dependent and ReadyToRun builds. Record the table in ADR 0002 with the decision: WPF if its best build's cold median ≤ 1000 ms; otherwise the cheapest option that meets it.
- [ ] **Step 4:** **Hard gate.** If no option meets ~1 s cold, stop and report to the user; Tasks 10–12 do not start. Otherwise commit: `docs(adr): choose the copy window's UI framework (ADR 0002)`.

### Task 3: Threat-model rows for the slice

**Files:**
- Modify: `docs/security/threat-model.md`

- [ ] **Step 1:** Add STRIDE rows (threat, mitigation, where tested) for: the keyboard hook (spoofed Explorer window class → process check A2; injected keys; hook removal → watchdog), clipboard data (untrusted paths, oversized `CF_HDROP`), Explorer COM calls (hang → worker thread + timeout), the hand-off (no pipe name to squat; size caps; versioned, defensive parse; the window starts only from the helper's own folder), the `IFileOperation` fallback, the per-user Run key, and the window treating paths as untrusted.
- [ ] **Step 2:** Commit: `docs(security): threat-model rows for the Ctrl+V slice`.

### Task 4: `Ferry.Handoff` protocol library

**Files:**
- Create: `src/Ferry.Handoff/Ferry.Handoff.csproj` (`IsAotCompatible=true`, no package references), `HandoffMessages.cs`, `HandoffCodec.cs`, `HandoffJsonContext.cs`
- Create: `tests/Ferry.Handoff.Tests/` (csproj like `tests/Ferry.Engine.Tests`), `HandoffCodecTests.cs`
- Modify: `EveryApp.slnx`

**Interfaces:**
- Produces:
  - `public enum HandoffMode { Copy, Move }`
  - `public sealed record HandoffJob(int Version, Guid JobId, HandoffMode Mode, IReadOnlyList<string> Sources, string Target)`; `public const int CurrentVersion = 1` on `HandoffCodec`.
  - `public enum HandoffReplyKind { Ready, Refused, Go, Completed }`
  - `public sealed record HandoffReply(HandoffReplyKind Kind, string? Reason = null, bool Complete = false)` (`Complete`: every item done with no problems; only on `Completed`).
  - `public static class HandoffCodec`: `void WriteJob(Stream s, HandoffJob job)`, `HandoffJob ReadJob(Stream s)`, `void WriteReply(Stream s, HandoffReply reply)`, `HandoffReply ReadReply(Stream s)`; `MaxFrameBytes = 16 * 1024 * 1024`, `MaxSources = 200_000`, `MaxPathChars = 32_767`.
  - `public sealed class HandoffException(string message) : Exception(message)` for every malformed input; end of stream before a frame → `EndOfStreamException`.
- Frame: 4-byte little-endian length, then UTF-8 JSON (source-generated context).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Job_round_trips() // 3 sources, Move; equal after Write/Read
[Fact] public void Large_job_round_trips() // 50_000 sources, each 300 chars incl. "é漢🙂", total < MaxFrameBytes
[Fact] public void Unknown_version_is_refused() // Version 2 → HandoffException
[Theory] [InlineData(-1)] [InlineData(16 * 1024 * 1024 + 1)] public void Bad_frame_length_is_refused(int length) // HandoffException, nothing allocated for the body
[Fact] public void Too_many_sources_is_refused() // MaxSources + 1 → HandoffException
[Fact] public void Empty_sources_or_empty_target_is_refused()
[Fact] public void Path_longer_than_limit_is_refused() // MaxPathChars + 1
[Fact] public void Truncated_frame_throws_end_of_stream()
[Fact] public void Garbage_json_is_refused() // random bytes (fixed seed, 1,000 cases) never throw anything but HandoffException/EndOfStreamException
[Fact] public void Replies_round_trip() // each kind; Completed with Complete=true
```

- [ ] **Step 2:** Run `dotnet test --project tests/Ferry.Handoff.Tests` — FAIL (types missing).
- [ ] **Step 3:** Implement the types above. `ReadJob` checks the length before allocating, then version, counts and lengths before returning.
- [ ] **Step 4:** Run the tests — PASS. Run `./build.ps1` — green.
- [ ] **Step 5:** Commit: `feat(handoff): versioned job hand-off protocol between helper and window`.

### Task 5: Helper project and the hook's decision rules

**Files:**
- Create: `src/Ferry.Helper/Ferry.Helper.csproj` (`OutputType=WinExe`, `PublishAot=true`, `IsAotCompatible=true`, references `Ferry.Handoff` and `Microsoft.Windows.CsWin32`; `NativeMethods.txt`; `NativeMethods.json` with source-generated COM), `Paste/PasteRules.cs`, `Paste/PasteKeyTracker.cs`
- Create: `tests/Ferry.Helper.Tests/` with `PasteRulesTests.cs`, `PasteKeyTrackerTests.cs`
- Modify: `EveryApp.slnx`; `build.ps1` (add a step `dotnet publish src/Ferry.Helper -c $Configuration -r win-x64` that fails on any AOT/trim warning)

**Interfaces:**
- Produces:
  - `internal enum ForegroundKind { Other, ExplorerWindow, Desktop }`
  - `internal readonly record struct KeyFacts(uint VirtualKey, bool Ctrl, bool Shift, bool Alt, bool Win, bool Injected, ForegroundKind Foreground, bool ExplorerProcessTrusted, bool FocusInFolderView, bool FocusIsEdit, bool CatchingOn, bool BypassOnce, uint SnapshotSequence, uint CurrentSequence, bool SnapshotHasFiles, uint? DropEffect)`
  - `internal static class PasteRules { static bool IsPasteChord(in KeyFacts f); static bool ShouldSwallow(in KeyFacts f); }` — paste chord: V with Ctrl and no Shift/Alt/Win, or Insert with Shift and no Ctrl/Alt/Win. Swallow: chord ∧ ¬Injected ∧ Foreground≠Other ∧ ExplorerProcessTrusted ∧ FocusInFolderView ∧ ¬FocusIsEdit ∧ CatchingOn ∧ ¬BypassOnce ∧ SnapshotSequence = CurrentSequence ∧ SnapshotHasFiles ∧ effect allowed (null → copy; allowed when it has the COPY (1) or MOVE (2) bit).
  - `internal enum KeyAction { Pass, SwallowNewPaste, SwallowRepeatOrUp }`; `internal sealed class PasteKeyTracker { KeyAction OnKey(uint vk, bool isUp, bool shouldSwallowIfDown); }` — swallows a key-down that qualifies, then its auto-repeats and its key-up without reporting a new paste.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Swallows_ctrl_v_in_folder_view_with_current_file_snapshot()
[Fact] public void Swallows_shift_insert()
[Theory] // each one alone turns a swallowing case into Pass
[InlineData("Injected")] [InlineData("Alt")] /* AltGr = Ctrl+Alt */ [InlineData("Win")] [InlineData("Shift")] /* Ctrl+Shift+V is quick paste: not this round */
[InlineData("ForegroundOther")] [InlineData("UntrustedExplorer")] [InlineData("NotInFolderView")] [InlineData("EditFocus")]
[InlineData("CatchingOff")] [InlineData("BypassOnce")] [InlineData("StaleSnapshot")] [InlineData("NoFiles")] [InlineData("LinkOnlyEffect")]
public void Passes_when(string condition)
[Fact] public void Move_effect_and_missing_effect_are_allowed() // DropEffect 2 and null
[Fact] public void Holding_the_keys_gives_one_paste() // down(swallow) + 30 repeats + up → exactly 1 SwallowNewPaste, 31 SwallowRepeatOrUp
[Fact] public void Two_presses_give_two_pastes()
[Fact] public void Passed_key_down_passes_its_up() // down not swallowed → up is Pass
```

- [ ] **Step 2:** Run `dotnet test --project tests/Ferry.Helper.Tests` — FAIL.
- [ ] **Step 3:** Implement `PasteRules` and `PasteKeyTracker` (no allocations; plain fields).
- [ ] **Step 4:** Tests PASS; `./build.ps1` green, including the AOT publish step with zero warnings.
- [ ] **Step 5:** Commit: `feat(helper): paste key rules for the keyboard hook`.

### Task 6: Helper — clipboard snapshot and Explorer facts (native)

**Files:**
- Create: `src/Ferry.Helper/Paste/ClipboardWatcher.cs`, `Paste/ClipboardSnapshot.cs`, `Paste/ForegroundProbe.cs`, `Paste/ExplorerProcessCache.cs`
- Test: `tests/Ferry.Helper.Tests/ClipboardWatcherTests.cs` (`[Trait("Category","Machine")]`), `ExplorerProcessCacheTests.cs`

**Interfaces:**
- Consumes: `KeyFacts`, `ForegroundKind` (Task 5).
- Produces:
  - `internal sealed record ClipboardSnapshot(uint Sequence, IReadOnlyList<string> Paths, uint? DropEffect)`; `HasFiles => Paths.Count > 0`.
  - `internal sealed class ClipboardWatcher : IDisposable { ClipboardWatcher(); ClipboardSnapshot? Current { get; } }` — message-only window + `AddClipboardFormatListener` on its own thread; on change, if `IsClipboardFormatAvailable(CF_HDROP)`, open with bounded retry (5 × 10 ms), copy `CF_HDROP` and `Preferred DropEffect`, close; otherwise store an empty snapshot without opening. Port from `spikes/explorer-interception/PasteCatcher/ClipboardWatcher.cs`.
  - `internal sealed class ExplorerProcessCache { bool IsTrusted(uint pid); }` — trusted when the image is `%WINDIR%\explorer.exe` (full path via `QueryFullProcessImageName` with `PROCESS_QUERY_LIMITED_INFORMATION`) and its token is not elevated; open failure → not trusted; result cached per PID with the process creation time (PID reuse).
  - `internal static class ForegroundProbe { static void Fill(ref KeyFacts facts, ExplorerProcessCache cache); }` — foreground class via `GetClassNameW` into a `stackalloc` buffer compared to constants (`CabinetWClass`, `ExploreWClass`, `Progman`, `WorkerW`, `SHELLDLL_DefView`, `ShellTabWindowClass`, `Edit`); fills Foreground, ExplorerProcessTrusted, FocusInFolderView, FocusIsEdit; also returns the active tab handle (`out nint activeTab`). No string allocations.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact, Trait("Category","Machine")] public void Snapshot_follows_a_file_copy() // put 2 temp files on the clipboard as CF_HDROP + effect 1 → Current has both paths, effect 1, sequence = GetClipboardSequenceNumber()
[Fact, Trait("Category","Machine")] public void Text_clipboard_gives_empty_snapshot_without_opening() // counter of opens stays the same
[Fact] public void Non_explorer_process_is_not_trusted() // own process id → false
[Fact] public void Reused_pid_is_rechecked() // fake clock/creation time seam: different creation time → re-evaluated
```

- [ ] **Step 2:** Run — FAIL. **Step 3:** Implement (CsWin32 APIs; source-generated COM only). **Step 4:** PASS; `./build.ps1` green (AOT step zero warnings).
- [ ] **Step 5:** Commit: `feat(helper): clipboard snapshot and Explorer foreground checks`.

### Task 7: Helper — paste target and the stock-paste fallback

**Files:**
- Create: `src/Ferry.Helper/Paste/PasteTargetHandle.cs`, `Paste/TargetLookup.cs`, `Paste/StockPaste.cs`
- Test: `tests/Ferry.Helper.Tests/TargetLookupTests.cs` (`Category=Machine`)

**Interfaces:**
- Produces:
  - `internal sealed class PasteTargetHandle : IDisposable { string? FileSystemPath { get; } nint Pidl { get; } }` — `FileSystemPath` null for virtual folders (This PC, Home, a phone, a zip folder, a library root, search results); `Dispose` frees `Pidl` (`ILFree`).
  - `internal static class TargetLookup { static PasteTargetHandle? ForExplorer(nint topLevel, nint activeTab); static PasteTargetHandle ForDesktop(); }` — `IShellWindows` → `SID_STopLevelBrowser` → `IShellBrowser::GetWindow` matched to the active `ShellTabWindowClass`, then the view's folder PIDL; file-system path only when `SFGAO_FILESYSTEM` and `SHGetPathFromIDListEx` succeed. Port from the spike's `ShellTarget.cs`.
  - `internal static class StockPaste { static bool Run(nint ownerWindow, PasteTargetHandle target, bool move); }` — `OleGetClipboard` → `SHCreateShellItemArrayFromDataObject` → `IFileOperation` (`SetOwnerWindow`, flags `FOF_ALLOWUNDO | FOFX_ADDUNDORECORD`, `CopyItems` or `MoveItems` to the target's `IShellItem`, `PerformOperations`). Returns false on any failure (never throws).
- All three run only on the helper's STA worker thread, never in the hook.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact, Trait("Category","Machine")] public void Desktop_target_is_a_file_system_folder() // FileSystemPath == Environment.GetFolderPath(Desktop)
[Fact, Trait("Category","Machine")] public void Stock_paste_copies_clipboard_files() // temp files on clipboard, target = temp folder via SHParseDisplayName → files appear; owner = 0
[Fact, Trait("Category","Machine")] public void Stock_paste_returns_false_without_files() // text clipboard → false, no exception
```

- [ ] **Step 2–4:** FAIL → implement → PASS; `./build.ps1` green.
- [ ] **Step 5:** Commit: `feat(helper): find the paste target and fall back to Windows' paste`.

### Task 8: Helper — job launcher with the ready/go commit point

**Files:**
- Create: `src/Ferry.Helper/Jobs/JobLauncher.cs`, `Jobs/LaunchResult.cs`
- Create: `tests/Ferry.Handoff.TestChild/` (tiny console exe used only by tests; behaviour from its first argument)
- Test: `tests/Ferry.Helper.Tests/JobLauncherTests.cs`
- Modify: `EveryApp.slnx`

**Interfaces:**
- Consumes: `HandoffJob`, `HandoffReply`, `HandoffCodec` (Task 4).
- Produces:
  - `internal enum LaunchOutcome { Committed, FallBack }`; `internal sealed record LaunchResult(LaunchOutcome Outcome, string? Reason, Task<HandoffReply?> Completion)` — `Completion` resolves to the window's `Completed` reply, or null if the pipe closes first (only meaningful when Committed).
  - `internal sealed class JobLauncher(string appPath, TimeSpan readyTimeout) { LaunchResult Launch(HandoffJob job); }` — creates two anonymous pipes (helper→window, window→helper), starts `appPath` with `--handoff-in <handle> --handoff-out <handle>` and only those two handles inherited (`PROC_THREAD_ATTRIBUTE_HANDLE_LIST`), writes the job, waits for one reply up to `readyTimeout` (the timeout counts from process start). `Ready` → write `Go`, return Committed. `Refused`, timeout, pipe closed, start failure → close the pipes, return FallBack with the reason. `Go` is written at most once.
  - Production value: `readyTimeout = 5 s`; `appPath` = `Ferry.App.exe` in the helper's own folder (full path, never a search path).
- TestChild modes: `ready` (reply Ready, wait for Go, then reply Completed Complete=true), `refuse`, `hang` (never reply), `exit` (exit at once), `ready-then-exit-before-go` (reply Ready then exit), `ready-then-ignore-helper` (reply Ready, wait for Go, then keep running 2 s after the helper closes its pipes and write a marker file).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Ready_child_is_committed_and_completes() // Committed; Completion → Completed, Complete=true
[Fact] public void Refusing_child_falls_back() // FallBack, Reason from child
[Fact] public void Hanging_child_falls_back_after_timeout() // readyTimeout 500 ms → FallBack within 1.5 s; child then exits on pipe close without copying
[Fact] public void Crashing_child_falls_back()
[Fact] public void Missing_app_falls_back()
[Fact] public void Child_keeps_running_after_helper_closes_pipes_once_committed() // marker file written; Completion → null
[Fact] public void Child_inherits_only_the_two_pipe_handles() // test opens an inheritable temp-file handle, launches mode "probe-handle <value>"; child replies Refused with Reason "absent" (GetHandleInformation fails) — expected "absent"
```

- [ ] **Step 2–4:** FAIL → implement → PASS; `./build.ps1` green.
- [ ] **Step 5:** Commit: `feat(helper): start the copy window with a ready/go hand-off`.

### Task 9: Helper — host: hook thread, watchdog, tray, start-up

**Files:**
- Create: `src/Ferry.Helper/Program.cs`, `Host/HookThread.cs`, `Host/HookWatchdog.cs`, `Host/PasteCoordinator.cs`, `Host/TrayIcon.cs`, `Host/StartWithWindows.cs`, `Host/HelperLog.cs`, `Strings.resx`
- Test: `tests/Ferry.Helper.Tests/PasteCoordinatorTests.cs`, `StartWithWindowsTests.cs`, `HookWatchdogTests.cs`

**Interfaces:**
- Consumes: Tasks 5–8.
- Produces / decides:
  - `Program`: refuses when elevated (message box, plain words: "Ferry is running as administrator. Start it normally, without 'Run as administrator'."); single instance via mutex `Local\EveryApp.Ferry.Helper` (second start exits silently); starts `ClipboardWatcher`, `HookThread`, the STA worker, `TrayIcon`.
  - `HookThread`: own thread + message loop, `SetWindowsHookExW(WH_KEYBOARD_LL)`; callback builds `KeyFacts` (Task 6 probe), asks `PasteKeyTracker`; on `SwallowNewPaste` queues `(fg, activeTab, ForegroundKind, snapshot)` to a bounded queue (capacity 16; full → swallow anyway and the worker shows the "couldn't paste" notice) and returns 1; records the last-callback tick.
  - `HookWatchdog`: every 5 s, if `GetLastInputInfo` is more than 1 s newer than the last callback tick, reinstall the hook (log it). Pure check `static bool NeedsReinstall(uint lastInputTick, uint lastCallbackTick)` tested.
  - `PasteCoordinator` (STA worker): target lookup → decide → `JobLauncher.Launch` or `StockPaste.Run`. Declines to stock paste when: no file-system path; launcher FallBack. If the target can't be found at all or `StockPaste.Run` returns false: show a tray notice "Ferry couldn't paste here. Press Ctrl+V again to use Windows' paste." and set `BypassOnce` for 5 s. After a Committed move, when `Completion` gives `Complete=true`, empty the clipboard if `static bool ShouldEmptyClipboard(bool move, HandoffReply? completion, uint pastedSequence, uint currentSequence)` says so (move ∧ Completed ∧ Complete ∧ sequences equal).
  - `TrayIcon` (raw `Shell_NotifyIcon`, popup menu): "Catch Ctrl+V in File Explorer" (checkable, on by default), "Start with Windows" (checkable), "Exit". Tooltip "Ferry".
  - `StartWithWindows`: value `Ferry` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` = quoted full path of the running helper; `static string RunValueFor(string exePath)` tested (quotes, no arguments).
  - `HelperLog`: one file under the app's logs folder (`%LOCALAPPDATA%\EveryApp\Ferry\logs\helper-*.log`, 7 days kept); logs decisions, timings and errors, item counts not paths.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Empties_clipboard_only_after_a_complete_move_with_unchanged_sequence() // table: copy/move × Complete true/false × seq equal/different × null completion
[Fact] public void Watchdog_reinstalls_when_input_is_newer_than_the_last_callback() // (5000, 3000) → true; (5000, 4500) → false; tick wrap-around handled
[Fact] public void Run_value_is_the_quoted_exe_path() // @"C:\x y\Ferry.Helper.exe" → "\"C:\\x y\\Ferry.Helper.exe\""
```

- [ ] **Step 2–4:** FAIL → implement → PASS; `./build.ps1` green; AOT publish zero warnings; published helper idle working set ≤ 40 MB after 60 s (record the number in the commit message).
- [ ] **Step 5:** Commit: `feat(helper): tray helper that catches Ctrl+V in File Explorer`.

### Task 10: `Ferry.App` — job intake

**Files:**
- Create: `src/Ferry.App/Ferry.App.csproj` (WPF per ADR 0002, `WinExe`, references `Ferry.Engine`, `Ferry.Handoff`), `Intake/JobIntake.cs`, `Intake/HandoffChannel.cs`, `App.xaml(.cs)` (elevation refusal, argument parsing)
- Create: `tests/Ferry.App.Tests/` with `JobIntakeTests.cs`, `HandoffChannelTests.cs`
- Modify: `EveryApp.slnx`

**Interfaces:**
- Consumes: Task 4 types; `TreeCopier`, `CopyMode`, `CopyOptions` from `Ferry.Engine`.
- Produces:
  - `public abstract record IntakeResult { sealed record Accepted(HandoffJob Job) ; sealed record Refused(string Reason) }`
  - `public static class JobIntake { static IntakeResult Check(HandoffJob job); }` — refuses (plain-language reason) when: a source or the target is not a full local or UNC file-system path; the target is the parent folder of every source ("same folder"); the target equals a source or is inside one. Comparison: `Path.GetFullPath`, trailing separators trimmed, `StringComparison.OrdinalIgnoreCase`.
  - `public sealed class HandoffChannel(Stream fromHelper, Stream toHelper) { HandoffJob ReadJob(); void SendReady(); void SendRefused(string reason); Task<bool> WaitForGoAsync(CancellationToken ct); void TrySendCompleted(bool complete); }` — `WaitForGoAsync` is false when the pipe closes first; `TrySendCompleted` swallows a broken pipe.
  - Start-up order in `App`: refuse elevated (same wording as the helper, window variant); parse `--handoff-in/--handoff-out`; `ReadJob`; `JobIntake.Check`; refused → `SendRefused`, exit; accepted → show the copy window, then `SendReady`; `WaitForGoAsync` false → close the window and exit without copying; true → start the job (Task 12).

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory]
[InlineData(@"C:\a\f.txt", @"C:\a", "same folder")]          // refused
[InlineData(@"C:\a\f.txt", @"c:\A\", "same folder")]         // case + trailing separator
[InlineData(@"C:\a", @"C:\a\b", "inside a source")]
[InlineData(@"C:\a", @"C:\a", "inside a source")]
[InlineData(@"\\server\share\a\f.txt", @"\\server\share\a", "same folder")]
public void Refuses(string source, string target, string reasonContains)
[Theory]
[InlineData(@"C:\a\f.txt", @"C:\b")]
[InlineData(@"C:\a\f.txt", @"\\server\share\in")]
[InlineData(@"C:\ab\f.txt", @"C:\a")]                          // prefix is not containment
public void Accepts(string source, string target)
[Fact] public void Relative_or_device_paths_are_refused() // "a\\b", @"\\?\GLOBALROOT\x", @"\\.\pipe\x"
[Fact] public void Wait_for_go_is_false_when_helper_closes_first()
[Fact] public void Completed_after_helper_is_gone_does_not_throw()
```

- [ ] **Step 2–4:** FAIL → implement → PASS; `./build.ps1` green.
- [ ] **Step 5:** Commit: `feat(app): receive and check a paste job from the helper`.

### Task 11: `Ferry.App` — file-exists prompt queue and its wording

**Files:**
- Create: `src/Ferry.App/Conflicts/ConflictPromptQueue.cs`, `Conflicts/ConflictPrompt.cs`, `Conflicts/ConflictComparison.cs`, `Strings.resx` (window strings)
- Test: `tests/Ferry.App.Tests/ConflictPromptQueueTests.cs`, `ConflictComparisonTests.cs`

**Interfaces:**
- Consumes: `IConflictResolver`, `ConflictRule`, `FileEntry` (engine/core).
- Produces:
  - `public enum ConflictAnswer { Replace, Skip, KeepBoth }` → `ConflictRule.Overwrite / Skip / KeepBoth`.
  - `public sealed record ConflictPrompt(FileEntry Incoming, FileEntry Existing, string KeepBothName)` (`KeepBothName`: "name (2).ext" as the engine would pick).
  - `public sealed class ConflictPromptQueue : IConflictResolver, INotifyPropertyChanged { ConflictPrompt? Current { get; } int WaitingCount { get; } void Answer(ConflictAnswer answer, bool applyToAll); }` — calls from several workers queue; one `Current` at a time; `WaitingCount` = queued behind `Current` (the "(N more)", hidden at 0); `applyToAll` answers `Current`, every queued call and every later call with the same rule; cancellation of a waiting call's token removes it and throws `OperationCanceledException`. Property changes are raised on the captured UI `SynchronizationContext`.
  - `public static class ConflictComparison { static string Describe(FileEntry incoming, FileEntry existing); }` — exact copy:
    - newer and bigger: "The one you're copying is newer (by 13 months) and 230 MB bigger."
    - older and smaller: "The one you're copying is older (by 2 days) and 1.2 MB smaller."
    - same size: "... newer (by 3 hours) and the same size."; same date: "... the same age and 4 KB bigger."; both same: "Both files have the same size and date."
    - age unit: minutes under 1 hour, hours under 1 day, days under 60 days, months under 24 months, years otherwise; singular for 1 ("by 1 day"). Sizes via the core's existing size formatter.
  - The prompt view appends " Other files keep copying while you decide." after the comparison line.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task Concurrent_conflicts_are_shown_one_at_a_time() // 3 ResolveAsync in parallel → Current is the first, WaitingCount 2; answer → next
[Fact] public async Task Apply_to_all_answers_waiting_and_later_conflicts() // Skip + applyToAll → all 3 complete with Skip; a 4th call returns Skip with no prompt
[Fact] public void Answers_map_to_engine_rules() // Replace→Overwrite, Skip→Skip, KeepBoth→KeepBoth
[Fact] public async Task Cancelled_waiting_call_leaves_the_queue()
[Theory] /* the five Describe cases above, exact strings */ public void Describes(...)
[Fact] public void Uses_singular_units() // "by 1 day", "by 1 month"
```

- [ ] **Step 2–4:** FAIL → implement → PASS; `./build.ps1` green.
- [ ] **Step 5:** Commit: `feat(app): file-exists prompt queue and comparison wording`.

### Task 12: `Ferry.App` — copy window and prompt views, running the job

**Files:**
- Create: `src/Ferry.App/Copy/CopyJobViewModel.cs`, `Copy/CopyWindow.xaml(.cs)`, `Conflicts/ConflictWindow.xaml(.cs)`, `Copy/JobRunner.cs`
- Test: `tests/Ferry.App.Tests/CopyJobViewModelTests.cs`
- Check before building: `docs/design/2026-11-06-ferry-copy-window-collapsed-light.png`, `…-collapsed-states-light-dark.png`, `…-file-exists-prompt-dark.png`, `…-file-exists-prompt-replace-menu-light.png` (the Replace drop-down is not built this round), `…-tooltip-copy-sheet.png`.

**Interfaces:**
- Consumes: Tasks 10–11; `TreeCopier.RunAsync(Guid, IReadOnlyList<string>, string, CopyMode, CopyOptions, PauseGate, IProgress<JobProgress>, CancellationToken)`; `CopyResult`; `PauseGate`.
- Produces:
  - `public enum JobState { Starting, Running, Paused, Verifying, Finished, FinishedWithProblems, Cancelled, Failed }`
  - `public sealed class CopyJobViewModel : INotifyPropertyChanged` with `Title` ("Copying 1,248 files" / "Moving 1,248 files"; "Copying 1 file"), `FromTo` ("E:\Video\Film Archive → \\NAS\backup\Film Archive", single common parent of the sources), `PercentText` ("62%"), `TimeLeftText` ("About 8 min left"; "Less than a minute left"; empty until known), `SummaryLine` ("141.6 GB of 228.4 GB · 182 MB/s · File 774 of 1,248"), `CurrentFileName`, `CurrentFileText` ("1.21 GB of 3.84 GB"), `State`, `FinishedText`, `PauseCommand`/`ResumeCommand`, `CancelCommand`, `OpenSourceCommand`, `OpenDestinationCommand`; `void Apply(JobProgress p)`; `void Finish(CopyResult r)`.
  - `FinishedText`: "Copied 1,248 files" / "Moved 1,248 files"; with problems: "Copied 1,240 files. 3 were skipped and 5 could not be copied. Details are in the log." plus the log path.
  - `JobRunner`: builds `TreeCopier(new WindowsFileSystem(), new DriveAwareScheduler(new WindowsDeviceResolver()), queue, AppPaths.Jobs)` and calls `RunAsync` with the CLI's default `CopyOptions` (verify on, conflicts Ask, failures retry then skip and list) **on a thread-pool thread** (`Task.Run`), never the UI thread; progress marshalled to the UI; on end sends `TrySendCompleted(result has no skips/failures and was not cancelled)`.
  - Window: placement like Explorer's copy dialog (centred on the Explorer window's monitor); auto-closes 4 s after `Finished` with no problems; stays open otherwise; Esc = Cancel (no cancel confirmation this round); the conflict window is owned by the copy window and shown whenever `ConflictPromptQueue.Current` is not null.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Formats_progress_like_the_design() // JobProgress(141.6 GB of 228.4 GB, 182 MB/s, 774/1248, 8 min, "movie_2019.mkv") → the exact strings above
[Fact] public void Single_file_title_is_singular()
[Fact] public void Pause_and_resume_drive_the_gate() // PauseCommand → gate.IsPaused, State Paused; Resume → Running
[Fact] public void Cancel_cancels_the_token_and_ends_cancelled()
[Fact] public void Finished_without_problems_is_complete_and_auto_closes() // State Finished, AutoClose true
[Fact] public void Finished_with_problems_counts_them_in_plain_words()
[Fact] public void Move_titles_say_moving_and_moved()
```

- [ ] **Step 2–4:** FAIL → implement view model, views (Fluent theme, light/dark, 100–200 %, keyboard: Tab order Pause → Cancel → Source → Destination; prompt: Replace → Skip → Keep both, Enter = Skip, the safe default, Esc = Skip) → PASS; `./build.ps1` green.
- [ ] **Step 5:** Run by hand once: `Ferry.Helper` published, copy a folder in Explorer, Ctrl+V → window appears, copies, closes. Note the time from key press to window in the commit message.
- [ ] **Step 6:** Commit: `feat(app): copy window and file-exists prompt for pasted jobs`.

### Task 13: Slice checklist, security review, docs

**Files:**
- Create: `docs/manual-tests/2026-12-08-ferry-ctrl-v-slice.md`
- Modify: `docs/security/threat-model.md` (review-log row), `README.md` (how to start the helper), `STATE.md`, `HANDOFF.md`

- [ ] **Step 1:** Write the checklist (spec 5.8): 200 Ctrl+V / Shift+Insert presses across folders, tabs and the desktop; Cut then paste moves and empties the clipboard; every decline case (This PC, Home, phone or zip folder, same folder, target inside source, text clipboard) pastes normally; rename box, address bar, search box and navigation pane unchanged; AltGr+V types its character; killing the helper restores stock paste at once with no stuck keys; sleep/resume, lock screen and Explorer restart keep the hook working; hook timing (max < 1 ms, average < 0.1 ms) and helper idle CPU / memory from the helper log; key press → window time. Each line has a result column.
- [ ] **Step 2:** Ask the user to run it (keys must be real). Record results. Any failure → fix in a new task before continuing.
- [ ] **Step 3:** Run `/security-review` on the branch; fix findings or record accepted risks in the threat model.
- [ ] **Step 4:** Update README (start `Ferry.Helper.exe`; tray menu), STATE and HANDOFF.
- [ ] **Step 5:** Commit: `docs: Ctrl+V slice checklist results and security review`.
