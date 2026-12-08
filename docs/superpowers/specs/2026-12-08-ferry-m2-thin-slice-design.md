# Ferry M2, first round: the Ctrl+V thin slice — design

Status: draft for the user's approval (2026-12-08).
Parent documents: the suite spec (`docs/superpowers/specs/2026-11-06-ferry-suite-v1-design.md`, the source of truth
for scope, architecture and §14 security) and ADR 0001 (`docs/adr/0001-explorer-interception.md`, how Ferry catches
Ctrl+V). This document narrows M2's first round; it does not change either parent.

## 1. Intent and why

M2 turns Ferry from a command-line tool into something the user reaches from File Explorer. The user chose to build
M2 as a **thin slice first**: one complete path from a key press to copied files, every piece real but doing only
what that path needs, then filling each piece out in later rounds. The point is to use Ferry in Explorer early and
to find problems between the pieces (keyboard hook, hand-off, window start-up time) in the first round, not at the
end of M2.

The path:

```
Ctrl+V in Explorer → tray helper catches it → copy window opens → engine copies → done
                                         ↘ Ferry declines → normal Windows paste
```

Success: the user pastes files in Explorer with Ctrl+V (and Cut + Ctrl+V) for daily use and Ferry does the copy or
move in its own window, with no lost pastes, no double pastes, no slower key presses, and Explorer as stable as
before.

## 2. Goals, non-goals, anti-goals

**Goals (this round)**
- Ctrl+V and Shift+Insert in an Explorer folder view or on the desktop start a Ferry copy; after Cut they start a
  Ferry move.
- A copy window per job, following the collapsed copy-window design: title, from → to, percentage, time left,
  overall bar, bytes / speed / file count, current file with its own bar, Pause/Resume, Cancel, Source and
  Destination buttons, and a finished state.
- A simple "file already exists" prompt, following the file-exists design: both files side by side (name, folder,
  size, date modified, "Newer" badge), the one-line comparison, Replace / Skip / Keep both, "Apply to all remaining
  conflicts (N more)", and the "Keep both saves the new one as name (2).ext" line. The Replace drop-down
  ("replace only if newer") is not in this round.
- A minimal tray icon: "Catch Ctrl+V" on/off, "Start with Windows" on/off, Exit.
- Whenever Ferry does not take a paste, the user gets exactly the normal Windows paste.

**Non-goals (later rounds of M2)**
- Quick paste (Ctrl+Shift+V), the right-drag menu, the "Ferry" right-click submenu, left-drag takeover.
- The window's details area and tabs (files, problems, queue, log), the queue itself, cancel confirmation, settings
  window, main app window, alerts hub, the helper service, the elevated copy worker, job history.
- Installer and self-update (M5). In this round the helper is started by hand or by its "Start with Windows" entry.

**Anti-goals (failure even if it "works")**
- A paste that does nothing, pastes twice, or beeps.
- Any noticeable delay on key presses anywhere on the PC.
- Explorer freezing, restarting or slowing down; any Ferry code inside Explorer's process (none is needed for paste).
- Typing in Explorer's rename box, address bar, search box or navigation pane behaving differently from stock.
- A helper that grows past the spec's budget (idle ≈0 % CPU, ≤40 MB RAM).

## 3. Constraints

- Everything in the spec §14 (security) and the ADR 0001 production requirements for the paste catcher (A1–A10),
  which this round implements in full except A8 (quick-paste setting; quick paste is out of this round).
- Ferry refuses to run elevated; the helper and the copy window refuse too, with no bypass. Elevated Explorer
  windows get the stock paste (ADR A7).
- Window on screen within about 1 s of the key press on this PC (spec §10).
- Windows 11 24H2, x64, .NET 10. Plain language in every string; tooltip text in the one resource file.
- Public repo: no personal paths, drive letters or machine names in code or tests.

## 4. Approaches considered

| Approach | Trade-off | Verdict |
|---|---|---|
| **Helper starts a separate copy-window program per job and hands it the job** | Helper stays small and Native AOT; a crash in a copy can't take down the hook; a helper crash doesn't stop running copies. Costs a process start per paste (window start-up must be measured). | **Chosen** (the one sensible way, agreed 2026-12-08) |
| Window and copy inside the helper | Window appears fastest, but the always-running helper would carry WPF (no AOT, well past 40 MB) and one copy crash would kill the hook. | Rejected |
| Helper runs the existing `ferry` CLI and reads its output | Reuses code, but file lists can exceed the command-line limit, and pause, conflicts and progress can't be done cleanly through console output. | Rejected |

## 5. The design

### 5.1 Pieces

- **Ferry helper** (new, `src/Ferry.Helper`, Native AOT, raw Win32 with no UI framework so AOT works and memory stays
  small): the keyboard hook, the clipboard snapshot, finding the target folder, the decline-and-fallback logic, the
  tray icon, starting copy windows. Per-user, one instance per session (a named mutex in the session namespace).
- **Ferry copy window** (new, `src/Ferry.App`, WPF with .NET's Fluent theme, unless the start-up measurement in 5.6
  says otherwise): one process per job; runs `TreeCopier` from `Ferry.Engine` unchanged.
- **Ferry.Engine / EveryApp.Core**: unchanged in behaviour. The window plugs into what already exists:
  `TreeCopier.RunAsync` with `IConflictResolver` (the prompt), `PauseGate` (Pause), `IProgress<JobProgress>`
  (the bars) and a `CancellationToken` (Cancel). The helper does not reference them (see 5.4).

### 5.2 Paste path (helper)

As ADR 0001 (A) describes and the spike built, now production quality:
1. A message-only window with `AddClipboardFormatListener` snapshots `CF_HDROP` + `Preferred DropEffect` with the
   clipboard sequence number on every clipboard change. The clipboard is never opened at paste time.
2. The hook thread (own message loop, no allocations in the callback) runs the cheap checks: Ctrl+V or Shift+Insert,
   key not injected, no Alt/AltGr/Win, foreground window belongs to a cached `explorer.exe` process ID, focus inside
   `SHELLDLL_DefView` and not an edit control, catching is on, the snapshot holds files and its sequence number is
   current. If all pass, it swallows the key-down, its key-up and auto-repeat, and queues the paste; otherwise it
   passes the key through. A watchdog reinstalls the hook if Windows removes it.
3. A worker thread (STA) finds the target folder for the active tab (`IShellWindows` → `SID_STopLevelBrowser` →
   `IShellBrowser::GetWindow`, matched to the focused `ShellTabWindowClass`), or the desktop folder.
4. The helper decides whether Ferry takes the job (5.3). If yes, it starts a copy window and hands it the job (5.4).
   If no, it performs the stock paste itself through `IFileOperation` with the clipboard's data object
   (`OleGetClipboard` → `SHCreateShellItemArrayFromDataObject`), which shows Windows' normal copy UI; after Cut it
   is a move, as Explorer would do it. Keystrokes are never re-injected.

### 5.3 When Ferry declines (stock paste instead)

- The target is not a plain file-system folder (This PC, Home, Quick access, a phone, a zip folder, a library root,
  a search result).
- The clipboard has no `CF_HDROP`, or an item is not a file-system path.
- Pasting into the same folder the items came from (Windows makes "name - Copy"; Ferry's own "- Copy" naming is a
  later round).
- The target is one of the sources or inside one.
- The copy window fails to start or does not confirm it has the job within 5 s (builder may tune).
- The helper cannot finish any step for any reason (exception, COM failure, timeout).

Decided before swallowing (in the hook, from cheap data), so these keys simply pass through to Explorer:
- the snapshot's drop effect is not copy or move (for example link only);
- the foreground Explorer process is one the helper can't open with `PROCESS_QUERY_LIMITED_INFORMATION` or whose
  token is elevated (ADR A7); the cached Explorer process list only ever holds processes that passed this check.

**Fallback details:** `IFileOperation` with the Explorer window as owner and Explorer's usual flags (undo allowed,
Windows' own progress and collision prompts), so it behaves like a stock paste.

**Clipboard after a move:** like Explorer, after a Ferry move finishes with every file moved, the helper empties
the clipboard if its sequence number is still the one it pasted from (so a second Ctrl+V can't try to move the
same files again). After a cancelled or partly failed move, the clipboard is left alone. After a copy, it is
always left alone.

**No double paste:** the helper falls back only while the window has not confirmed the job. Once the window
confirms, the job is the window's, and the helper never also pastes. If the window confirms and then crashes, the
copy stops as a crashed Ferry job does today (resumable with `ferry resume`); the helper does not paste.

### 5.4 Hand-off (helper → copy window)

- The helper starts the window process with an anonymous pipe handle passed through an explicit inherit list
  (`PROC_THREAD_ATTRIBUTE_HANDLE_LIST`), so there is no pipe name another program could take over.
- Message: a small versioned JSON document (version, job ID, copy or move, sources, target folder), size-capped,
  parsed defensively; unknown versions refused. The window replies "accepted" once it has validated the job and
  shown itself, or "refused" with a reason.
- **One commit point, owned by the helper.** Exchange: the window validates the job, shows itself and replies
  "ready" (or "refused"); the helper replies "go", and only then does the window start the engine. The helper
  sends "go" at most once and never falls back after sending it. If "ready" doesn't arrive within the timeout
  (5 s, counted from process start, so it covers window start-up), or the pipe closes first, the helper closes the
  pipe and does the stock paste; a window that sees the pipe close without "go" exits without copying. So a slow
  or lost reply can delay a paste but never doubles it.
- The window treats every path as untrusted and runs the engine's existing path checks (spec §14). The path-level
  decline rules of 5.3 (same folder, target inside a source, non-file-system item) are checked **in the window**
  with the engine's code, and break the rule as "refused"; the helper checks only what it can see cheaply (virtual
  target, no `CF_HDROP`, drop effect). So the AOT helper needs no copy of the engine's path logic and nothing
  shared has to be AOT-safe.
- The helper starts the window only from its own folder (full path, no search path).
- No other messages in this round. The authenticated named-pipe protocol between apps and the helper (spec §6)
  comes with the next round that needs it (right-drag handler, quick paste, tray progress).

### 5.5 Copy window

- One window per job, placed like Explorer's own copy dialog; light/dark from the system; keyboard-only works;
  100–200 % scaling.
- Job runs with the CLI's defaults (verify after copy on, conflicts Ask, failures retry then skip and list). Speed
  limit, filters and other options are not exposed in this round.
- **File-exists prompt** answers the engine's `IConflictResolver`: Replace → Overwrite, Skip → Skip, Keep both →
  KeepBoth; "Apply to all" applies that answer to the rest of the job. The engine copies up to 8 files at once and
  may call the resolver from several of them together: the window queues those calls and shows one prompt at a
  time. Files without a conflict keep copying while a prompt is open. "Apply to all" answers every queued call at
  once and every later one without a prompt. "(N more)" is the number of conflicts already waiting in the queue
  (hidden when 0); there is no up-front scan, so the engine does not change.
- **Finished state:** "Copied N files" (or moved), with any skipped or failed files counted in plain words and the
  log path; the window stays until closed. If everything succeeded with no problems, it closes itself after a few
  seconds (builder's call on the delay; the user can override later in settings).
- **Cancel:** stops the job; files already copied stay; a partly written file is removed (engine behaviour). A move
  that is cancelled never deletes a source that wasn't fully copied and verified (engine behaviour).
- Never call `DriveAwareScheduler.AcquireAsync` on the UI thread: it can block ~3 s on WMI (M1 note).
- A second paste while a window is open starts a second window and job (the queue is a later round). The engine's
  drive-aware scheduler is per process, so two jobs on one HDD may compete; accepted for this round.

### 5.6 First step: start-up measurement → ADR 0002

Before building the window, measure cold and warm start to first frame for a minimal WPF Fluent window and a minimal
WinUI 3 window on this PC (the M1 plan's planned first M2 step). Record it in ADR 0002. If WPF meets ~1 s cold,
use WPF (spec recommendation). If neither does, the ADR proposes a fix (e.g. ReadyToRun, trimming, a pre-started
window) and the user is told before building on it.

### 5.7 Manual hand tests first

ADR 0001's hand tests R1–R15 (paste part) were never run. Before building on swallowing Ctrl+V, the user runs Part A
of the spike's `MANUAL-TEST.md` (about 15 minutes), with `--swallow` for R12/R13. Results go into the ADR. If R12,
R13 or R14 fail, stop and tell the user. R16–R21 (right-drag) wait for that later round.

**Order and gates for the plan:** (1) hand tests and the start-up measurement come first and are hard gates: no
helper work starts until R12–R14 pass, and no window work starts until ADR 0002 is accepted (or the user has
answered if it misses ~1 s); (2) threat-model rows; (3) helper; (4) window; (5) hand-off end to end; (6) manual
checklist and `/security-review`.

### 5.8 Tests

- Automated: the hook's decision function (pure, given window class, focus class, process, modifiers, injected
  flag, sequence numbers), the snapshot logic, the decline rules (5.3), the hand-off parser (including fuzzing, spec
  §14), the window's view model against a fake engine (conflict answers, apply to all, pause, cancel, finished
  text). These run in `build.ps1` like everything else.
- Manual checklist for this round (`docs/manual-tests/` or beside the helper): the ADR's paste stability test cut to
  this round — 200 Ctrl+V / Shift+Insert presses across folders, tabs and the desktop; Cut then paste moves; every
  decline case pastes normally; rename box, address bar, search box, navigation pane unchanged; killing the helper
  restores stock paste at once with no stuck keys; sleep/resume, lock screen and an Explorer restart don't break the
  hook; hook timing (max < 1 ms, average < 0.1 ms) and helper idle CPU/memory recorded. The full 500-press test
  stays a "before M2 ships" gate.

### 5.9 Security

- New trust boundaries: the helper's keyboard hook, clipboard data (untrusted paths), Explorer COM calls, the
  helper → window hand-off, the `IFileOperation` fallback. Add threat-model rows for each before building them, and
  run `/security-review` on the round (spec §14, AGENTS.md).
- The helper never elevates and has no network access. It reads the clipboard only from the snapshot. It logs no
  file contents and scrubs secrets with the existing scrubber.

## 6. Decided by the user

- Build M2 as a thin slice first (2026-12-08).
- The slice has a simple "file already exists" prompt, not "skip and list" (2026-12-08).
- Helper starts a separate copy window per job (2026-12-08).
- From ADR 0001 (2026-12-06): paste through the helper's keyboard hook; left-drag takeover is an opt-in setting
  built last in M2.

## 7. Calls made by Claude (user may override)

- Shift+Insert is caught along with Ctrl+V (ADR 0001 lists it).
- Cut + Ctrl+V does a Ferry move in this round.
- Same-folder paste is declined (stock "- Copy") until Ferry's own naming lands.
- A successful job's window closes itself after a few seconds; a job with problems stays open.
- The tray menu has three items only (Catch Ctrl+V, Start with Windows, Exit). "Start with Windows" uses the
  per-user Run key; the installer takes this over in M5.
- Two pastes give two windows and two jobs; the queue comes later.
- The engine runs with the CLI's defaults; no options in the window this round.
- Builder-check answers (2026-12-08): conflict prompts queue one at a time and "(N more)" counts the queue; the
  helper owns a single "go" commit point; path-level declines happen in the window with the engine's code, so the
  AOT helper shares nothing; a link-only drop effect or an elevated/unreadable Explorer process passes the key
  through; the fallback uses Explorer's usual `IFileOperation` flags; after a complete move the clipboard is
  emptied as Explorer does; the "Start with Windows" entry points at wherever the helper runs from (no installer
  yet); window and tray strings go in the app's resource file with the tooltips; the hand tests and ADR 0002 are
  hard gates.

## 8. Left to the builder

Project names and layout, the exact JSON fields, how the window and engine are wired (MVVM or not), the hand-off
auto-close delay, tray icon artwork (use the design's Ferry mark).
