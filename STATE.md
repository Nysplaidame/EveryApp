# EveryApp — STATE (read this first, every session)

Only mandatory start-of-session read. Keep under ~200 lines. `/handoff` replaces the ▶ START HERE block; history goes in `HANDOFF.md`.

## ▶ START HERE (updated 2026-12-24, by Claude Opus 5.6 — PR #23 `feat/m2-thin-slice` → `main` open, CI fix pushed)

- **Goal:** the user asked for a deep audit, then "Fix all five" (A1 to A5). Done and committed (912357d). The user asked for a PR of `feat/m2-thin-slice` into `main` (2026-12-24). Standing rules: `AGENTS.md`.
- **A1, resume could overwrite a user's own file:** replaced without asking only if every 4 KB block is the source's or blank (`Verifier.OnlyBlanksDifferAsync`, `ResumeRecovery.RecheckAsync`). Ruled out: dropping the date rule (it repairs files after a power cut that also lost journal records); trusting identity plus date (loses a copy edited in place).
- **A2, large selections failed:** the journal's header line may be 64 MB, other lines stay 64 KB; a failed `Create` removes its own file (`JobJournal.cs`).
- **A3, one bad file date stopped the job:** dates outside 1601 to 9999 become the nearest valid one (`WindowsFileSystem.SafeDate`).
- **A4, folder dates never kept:** `SetMetadata` works on folders; a resume also finishes folders made before the stop, recognised by creation date (`ResumeRecovery.MadeByThisJob`, `TreeJob.cs`). Ruled out: a new journal record kind (format v1 is frozen).
- **A5, rescued file without its lost-parts report after a cancel:** the report write can't be cancelled (`FileCopier.cs`).
- **Tests:** seen failing first for A1, A3, A4, A5; the three A2 Core tests in `JobJournalPartTests.cs` were not. Security review done inline; threat model updated.
- **Proof command:** `./build.ps1 -Configuration Release` (non-administrator window): 1277 tests, 0 failed (2026-12-24, at 50c94c8). On GitHub: `gh pr checks 23`.
- **Small, not fixed:** `ClipboardWatcherTests.Two_watchers_both_get_a_snapshot` is flaky; the CLI says "You can resume the saved job" after cancelling `verify` or a dry run; `SettingsStore.KeepAsBackup` does not catch access denied. Not audited: `NativeVolumeApi.cs`, `bench.ps1`, the rest of `soak.ps1`, `New-SigningCert.ps1`.
- **PR #23 CI:** the first run failed at the locked restore (NU1004): `rollForward: latestFeature` gave CI SDK 10.0.405, the lock files hold the 10.0.404 compiler package. `global.json` now pins 10.0.404 with `rollForward: disable` (50c94c8). Ruled out: only refreshing the lock files (fails on PCs with 10.0.404, and again at the next SDK release). Cost: SDK updates are by hand, together with the lock files (README).
- **Auto-fix is on** for PR #23 (the user asked): fix what the app reports, commit and push. Never merge or turn on auto-merge.
- **Open for the user:** the hand checklist `docs/manual-tests/2026-12-08-ferry-ctrl-v-slice.md` has no results yet; merging PR #23. Before a release: signing and the SBOM must cover `Ferry.Helper.exe` and `Ferry.App.exe`.
- **Next step:** if the checks on PR #23 fail again, fix the cause; when green, the user decides about merging.
- **Touches:** `src/EveryApp.Core`, `src/Ferry.Engine`, their tests, `docs/security/threat-model.md`, `STATE.md`, `HANDOFF.md`.

### Before the audit (2026-12-06 to 2026-12-08)

- **SOAK PASS (2026-12-06, second 4 h run, fixed `soak.ps1`, mixed set → NVMe, move to a second NVMe, seed 21908):** 7 cycles, 0 verify failures, 0 job failures, 0 leftover parts, 5 freezes, **2 kills during the cross-drive move, both resumed and checked** (this was the last untested soak case). Per-step growth: worst working set +0.15 %/h (move), handles +1.02 %/h (copy, 2.4 % rise over 144 min, under the 5 % floor); peaks copy 186 MB, move 182 MB, check 122 MB.

- **M2 prep (PR #16, merged):** ADR 0001 accepted by the user: Ctrl+V through the helper's keyboard hook, drags through the right-drag menu, and left-drag takeover as an **opt-in setting, off by default**, built last in M2 with every mitigation, its own `/security-review`, threat-model rows and a left-drag stability test (dropped, and the user told, if it can't pass). Spec §12 updated to match. `.agents/log.jsonl` is no longer tracked (git-ignored; old versions stay in history by the owner's choice). **Warning:** pulling this into another checkout deletes that checkout's working `.agents/log.jsonl` — copy it somewhere first and put it back after. Card branches `agent/002–007` and the stale `kcopy/agent/*` refs are deleted.
- **HDD sets (2026-12-06), Ferry alone** (FastCopy not installed, so no ratio yet), 2× HDD mirror Storage Space → NVMe, cache dropped before each run: large 136.9 s / 114.9 s (verify off / on, 1 round), small 94.4 s / 94.8 s (3 rounds). Small is bound by disk seeks (a plain cold read of the set takes 102 s), large by the mirror's read speed. Details in `docs/perf/results.md`. The FastCopy ratio needs FastCopy reinstalled and `bench.local.json`; the test data is left on the HDD for that.
- **Soak with `-MoveRoot` (2026-12-06, 4 h, mixed set → NVMe, move to a second NVMe): script said SOAK FAIL, but only on the memory slope (+3.71 %/h, limit 1 %/h).** Everything else clean: 7 cycles, 0 verify failures, 0 job failures, 0 leftover parts, 4 freezes, 1 kill mid-copy resumed and matched, handles −2.10 %/h. Per process there is no growth: in every cycle the copy peaked at 163–174 MB, the move at 179–182 MB, the check at 121 MB. The slope is pulled up by the one resumed job late in the window (no speed limit, peak 198 MB) — the script's own caveat about fitting one line across many short processes. Still not covered: a kill during the cross-drive move (the random kill landed in the copy step). **`soak.ps1` fixed the same day:** growth is now judged per step type from each process's peak (processes with fewer than 3 samples, or killed, don't count; a step needs 4+ processes over 60+ min; fail at ≥1 %/h with a fitted rise ≥5 %). Re-scored, this run passes (worst step: working set +0.01 %/h, handles +2.13 %/h = 3.5 % rise, thread-pool jitter); a planted +3 %/h leak in the move step is caught. A 4-minute trial ran clean. The run's raw `samples.csv` was overwritten by that trial (artifacts are not kept in git); the numbers above are what's left.
- **Deferred minors swept (PR #15, merged):** every `minor (deferred)` line in the M1 progress log is fixed, already done, accepted with a reason, or carried to M2 (rulings at the end of the progress log). Full `./build.ps1`: 961 tests, 0 failed. Cards 002–007 closed.
- **M1 is complete.** `main` has all of it. **v0.1.1 is the first release** (2026-12-03): signed zip, CycloneDX SBOM, SLSA provenance; checked after download (all four Ferry binaries `Valid`, signer "EveryApp (self-signed)"; `gh attestation verify` passes against `refs/tags/v0.1.1`). The `v0.1.0` tag exists without a release: its run failed at the SBOM step (CycloneDX 6 dropped `-j`, now `-F Json`, PR #13) and the tag ruleset blocks deleting or moving `v*` tags.
- **Soak (2026-12-03, user counted it):** 3 h 51 min of the 4 h run, mixed set (64,602 files, 4.3 GB), 5 MB/s cap, no `-MoveRoot` (move step is a same-volume rename). 10 full cycles: every copy 64,602 / 0 skipped / 0 failed, 20 of 20 checks matched, 1 kill mid-copy resumed and matched. Peak working set per copy flat at ~155–175 MB, handles ~410–450, no growth. It stopped because the PC was shut down (not a Ferry fault), so no SOAK PASS line was written. Not covered: a kill during a cross-volume move.
- **Release setup done by the owner:** signing certificate made with `scripts/New-SigningCert.ps1` (fixed for Windows PowerShell 5.1 in PR #13), `EVERYAPP_SIGN_*` stored as `release`-environment secrets, owner is the required reviewer, `v*` tags protected from deletion and moves. Each release run waits for the owner's approval before signing.
- **CI flakes fixed (PR #13):** the per-chunk allocation test counts the whole process, so it now checks the best of three measurements; the kill-and-resume parallel test allowed too little (f6 can finish before the simulated crash).
- **Branch:** `main` has all of M1 (PR #1 merged 2026-11-28 as dcaa8b6). CI is green: GitHub's runner is an administrator and Ferry refuses to copy elevated, so `build.ps1` runs the CLI tests as a temporary standard user on GitHub-hosted runners only (`scripts/Invoke-AsStandardUser.ps1`). Locally, `build.ps1` and `soak.ps1` must run from a non-administrator window (on a PC with UAC off, nothing is non-administrator). CodeQL green.
- **Task 17 (2026-11-28):** `soak.ps1` built and reviewed (copy → verify → move → delete loop with random freezes and kill+resume, speed-capped; optional `-MoveRoot` for a cross-drive move); README has Ferry CLI usage. Milestone security review: `/security-review` (no reportable findings; source-identity hardening kept) + security-auditor (0 critical/high, 1 medium, 7 low) — all fixed or accepted in three rounds, each reviewed: copy/move only the file that was listed, unsafe source names refused, resume previews risky saved options, journal and settings size caps, journal format v1 (unknown versions refused), release workflow split (build job has no secrets; release job checks a SHA-256 manifest, then signs), nuget.org-only restore, Dependabot cooldown, signing key non-exportable, personal paths removed from task cards and the spec. Speed after the fixes (Ferry alone, mixed): verify off 31.0 s (a first run took 65.5 s), verify on 33.8 s — no slowdown (were 42–46 / 40–45 s). Full `./build.ps1`: 939 tests, 938 passed, 1 skipped.
- **Done since 2026-11-26:** parallel copies (up to 8 files at once on SSDs; HDD, unknown, network, removable, rescue and same-volume moves one at a time). Task 8: a large file keeps 4 reads and 4 writes in flight, the check reads 4 ahead; reopen identity checked on the opened handle (security L1–L3 fixed). Task 9: start-up 0.73 → 0.19 s (WMI Storage Spaces lookup only when a disk is a Storage Space; Spaces still pay ~0.56 s). Task 10: sector size asked once per job root, not twice per checked file. `bench.ps1` now runs each tool off then on back to back. Full `./build.ps1`: 881 tests, 880 passed, 1 skipped.
- **Old NVMe source is gone** (now in an array): the Storage Space → NVMe setup is the bench baseline from now on.
- **Speed gate (≤1.10 × FastCopy), 2026-11-27, NVMe: met on every set.** Large 0.78 / 1.00 (verify off / on, 1 round); mixed 0.90 / 0.64 (3 rounds). Caveat: a FastCopy run slows whatever copy runs next on this PC (FastCopy too), so mixed ratios depend on run order; like for like, mixed verify on is about 0.81 (both after Ferry) or about 1.0 (both after FastCopy). Details in `docs/perf/results.md`. HDD sets not run.
- **New accepted risk:** a finished copy job is never resumed, so a power cut seconds after it ends can leave small files blank (threat model; possible fix: one drive flush at job end).
- **M2 risk to carry:** Ferry's Ctrl+V hook will compete with copy tools like Ultracopier. Test with one running; decide detection/handling. Not yet in the spec.
- **Waiting on the user:** reinstall FastCopy (and fill `bench.local.json`) for the HDD ratio; optional Explorer spike Part A `--swallow` (step 17+) and Part C; ADR 0001 manual tests R1–R21. Bench data is still on the test drives (`ferry-bench` folders, including the HDD copy) for reruns; the soak emptied its output folders.
- **M2 started as a thin slice (2026-12-08):** Ctrl+V in Explorer → tray helper → copy window → engine, with a simple file-exists prompt and a stock-paste fallback. Design approved 2026-12-08: `docs/superpowers/specs/2026-12-08-ferry-m2-thin-slice-design.md`. Plan: `docs/superpowers/plans/2026-12-08-ferry-m2-thin-slice.md` (13 tasks). Its first steps are gates for the user: ADR 0001 hand tests R1–R15 (Part A, ~15 min, with `--swallow`) and the WPF/WinUI start-up measurement (ADR 0002).
- **Next step:** user reviews the plan and picks how to run it; then Task 1 (the user runs the paste hand tests) and Task 2 (start-up measurement → ADR 0002), both hard gates. The M2 carry-overs from the sweep are listed at the end of the progress log. Open notes: the after-FastCopy slowdown (cause unknown); Storage Space runs pay ~0.56 s WMI; confirm a misaligned unbuffered write (mount point inside a destination) fails only that file; the copy step's handle count rose +1.02 %/h in the passing soak (under the 5 % floor; watch it in the next soak).
- **Touches (this update):** `soak.ps1`, `.gitignore`, `docs/adr/0001-explorer-interception.md`, the spec (§12), `docs/perf/results.md`, `docs/security/threat-model.md`, `STATE.md`, `HANDOFF.md`.

## Current state

| Area | State |
|---|---|
| M1 tasks 1–12 | Complete, each review-clean after ≤1 fix round |
| M1 task 13 (tree copy) | Complete — task review + 3 security rounds clean |
| M1 task 14 (rescue + retry) | Complete — full build.ps1 green, Claude review clean, merged 2026-11-18 |
| M1 task 15 (`ferry` CLI) | Complete — card 006 merged, Claude review, `--rescue` enabled, 703 tests green (2026-11-18) |
| M1 task 16 (speed) | Complete — speed gate met on every NVMe set (2026-11-27); HDD sets timed with Ferry alone 2026-12-06, FastCopy ratio still open |
| M1 task 17 (soak, review, release) | Complete — security reviews fixed or accepted, soak counted (3 h 51 min clean), v0.1.1 released 2026-12-03 |
| Deferred minors | Swept 2026-12-04: fixed, accepted or carried to M2 (rulings at the end of the progress log) |
| Notes for M2 | In progress log (`NOTE for M2`): scheduler can block ~3 s on WMI — never on UI thread; same-folder copy should name "- Copy"/"(2)" |

## Key locations

| What | Where |
|---|---|
| Spec (scope, architecture, §14 security) | `docs/superpowers/specs/2026-11-06-ferry-suite-v1-design.md` |
| M1 plan | `docs/superpowers/plans/2026-11-06-everyapp-m1-foundation-and-ferry-engine.md` |
| Plan progress log + rulings (local, git-ignored) | `.superpowers/sdd/2026-11-06-everyapp-m1-foundation-and-ferry-engine/progress.md` |
| Threat model | `docs/security/threat-model.md` |
| ADRs | `docs/adr/` |
| UI designs | `docs/design/` |

## Commands

```powershell
./build.ps1                        # restore (locked), format check, build, test — exactly what CI runs
./build.ps1 -Configuration Debug
./build.ps1 -SkipTests
```
