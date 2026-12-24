# EveryApp — HANDOFF (recent entries only)

Newest at the top. Each entry: `## <what> — <date> (<agent>)`, ≤10 lines, ending with a `Touches:` line.
Keep under ~300 lines; move older entries to `docs/archive/HANDOFF-history-<from>-<to>.md` in the same commit.
Live state belongs in `STATE.md`; plan-execution detail in the superpowers progress log; decisions in `docs/adr/`.

## Three small known problems fixed — 24 December 2026 (Claude)

On `fix/small-known-problems` (PR #25 into `main`, open; built on PR #24's branch, so merge that first). Details in `STATE.md`.
- The clipboard watcher looks again when another program kept the clipboard busy; before, Ferry missed that copy until the next one.
- Cancelling a check, a dry run or a preview no longer offers to resume a job that was never saved.
- A damaged settings file that may not be renamed no longer stops loading; defaults are used.
- Last full build: 1280 tests, 0 failed; the clipboard tests then passed 9 of 9 reruns (2026-12-24). Security check of the clipboard change done inline: no findings.
Touches: `src/Ferry.Helper`, `src/Ferry.Cli`, `src/EveryApp.Core`, their tests, `docs/security/threat-model.md`, `STATE.md`, `HANDOFF.md`.

## Helper and copy window added to release signing and SBOM — 24 December 2026 (Claude)

PR #23 merged (c12b074). On `feat/release-helper-and-window` (PR #24 into `main`, open, Auto-fix on): the release now builds, signs and lists all three Ferry programs, with one SBOM each. Details and what is not yet checked are in `STATE.md`.
- The old CLI SBOM marked shipped libraries as "excluded"; fixed with CycloneDX's `-rs`. SBOM files are now named per program instead of `bom.json`.
- `./build.ps1 -Configuration Release`: 1277 tests, 0 failed.
Touches: `.github/workflows/release.yml`, `build.ps1`, `scripts/New-ReleaseFiles.ps1`, `docs/security/threat-model.md`, `README.md`, `STATE.md`, `HANDOFF.md`.

## PR #23 opened, CI restore failure fixed — 24 December 2026 (Claude)

`feat/m2-thin-slice` pushed; PR #23 into `main` is open and ready for review, with Auto-fix on.
- Both checks failed at the locked restore because CI used a newer SDK. `global.json` now pins 10.0.404 exactly (50c94c8); details in `STATE.md`.
- `./build.ps1 -Configuration Release`: 1277 tests, 0 failed.
Touches: `global.json`, `README.md`, `STATE.md`, `HANDOFF.md`.

## Audit bugs A1 to A5 fixed — 23 December 2026 (Claude)

All five are fixed on `feat/m2-thin-slice` and committed; PR to `main` opened 24 December. Details, ruled-out designs and leftovers are in `STATE.md`.
- `./build.ps1`: 1277 tests, 0 failed. Security review done inline: nothing to fix, one new accepted risk (folders recognised by creation date on resume).
- Behaviour change: on resume, a same-size file holding any data that is not the source's now goes to the conflict rule.
Touches: `src/EveryApp.Core`, `src/Ferry.Engine`, their tests, `docs/security/threat-model.md`, `STATE.md`, `HANDOFF.md`.

## Code audit of the M2 slice — 23 December 2026 (Claude)

Read-only audit of `feat/m2-thin-slice` at 6e55ee0. Findings A1 to A5 (fixed the same day, entry above):
- Reproduced with throwaway programs: resume overwriting a user's own file (A1), large selections failing (A2), one bad file date stopping a job (A3), folder dates lost (A4).
- By reading only: a cancel at the wrong moment leaves a rescued file without its lost report (A5).
- `./build.ps1`: 1254 of 1255 passed; the one failure is a flaky clipboard test (3 of 3 reruns passed).
Touches: `STATE.md`, `HANDOFF.md`.

## M2 prep: ADR 0001 accepted, HDD timings, soak with a cross-drive move — 6 December 2026 (Claude)

The user accepted ADR 0001: left-drag takeover is an opt-in setting, off by default, built last in M2 with its own security review and stability test. Spec §12 updated. `.agents/log.jsonl` is no longer tracked; pulling this into another checkout deletes that checkout's working copy, so copy it first. Card branches 002–007 deleted.
- HDD sets, Ferry alone (no FastCopy installed): large 136.9 / 114.9 s, small 94.4 / 94.8 s (verify off / on), cache dropped before each run without admin rights. Recorded in `docs/perf/results.md`; the FastCopy ratio is still open.
- 4 h soak with `-MoveRoot`: `soak.ps1` reported SOAK FAIL only because the memory slope across all samples was +3.71 %/h. Every check matched, no job failed, the kill was resumed, and each step's per-process peak was flat from cycle to cycle (copy 163–174 MB, move 179–182 MB). The late resumed job (no speed limit, 198 MB) tilted the line. A kill during the cross-drive move is still untested.
- `soak.ps1` now judges growth per step type from each process's peak (killed and very short processes left out; fail at ≥1 %/h with a ≥5 % rise). Re-scored, the run passes; a planted leak is caught.
- Second 4 h soak with the fixed script: **SOAK PASS**, 7 cycles, 2 kills during the cross-drive move both resumed and checked, worst growth +0.15 %/h (memory) and +1.02 %/h (copy handles, 2.4 % rise).
Touches: `soak.ps1`, `.gitignore`, `docs/adr/0001-explorer-interception.md`, the spec (§12), `docs/perf/results.md`, `docs/security/threat-model.md`, `STATE.md`, `HANDOFF.md`.

## Deferred minors swept, cards 002–007 closed — 4 December 2026 (Claude)

Every `minor (deferred)` line in the M1 progress log is now triaged: fixed, already done, accepted with a reason, or carried to M2. The rulings are at the end of the progress log. Fixes:
- unreadable link tags are treated as links;
- device paths written with forward slashes are refused;
- JSON and URL passwords are scrubbed from logs, and the patterns stop at line breaks;
- resume reports a leftover it can't delete;
- size rollover and network-folder wording;
- quick-hash boundary tests;
- `build.ps1`'s lock-file check now reads the solution, and the root certificate is cleaned up even after a failed import.

Threat-model review log row added; `/security-review` found nothing reportable. Full `./build.ps1`: 961 tests, 0 failed. Cards 002–007 have a `closed:` line. Their local branches still need the owner to delete them.
Touches: `build.ps1`, `src/EveryApp.Core/{FileSystem/WindowsFileSystem,Hashing/PartialHash,Logging/SecretScrubber,Preflight/PreflightMessages}.cs`, `src/Ferry.Engine/{CopyMessages,ResumeRecovery}.cs`, tests, `docs/security/threat-model.md`, `.agents/tasks/00[2-7]-*.md`, `STATE.md`, `HANDOFF.md`.

## M1 complete: v0.1.1 released, soak counted — 4 December 2026 (Claude)

PR #12 (docs) merged. The owner made the signing certificate, stored the `EVERYAPP_SIGN_*` secrets in the `release` environment and became its required reviewer. `v0.1.0`'s release run failed at the SBOM step (CycloneDX 6 dropped `-j`); PR #13 fixed it (`-F Json`), fixed `New-SigningCert.ps1` under Windows PowerShell 5.1 (`$PSScriptRoot` empty in `param()` defaults), and fixed two CI timing flakes (allocation test: best of three; kill-and-resume test: f6 may finish before the crash). The tag ruleset blocks moving `v0.1.0`, so `v0.1.1` is the first release: signed zip, SBOM, provenance, all checked after download. Soak: 3 h 51 min of 4 h, 10 cycles, 20/20 checks matched, 1 kill+resume, memory and handles flat; stopped by a PC shutdown, counted by the user. The soak and `build.ps1` need a non-administrator window (UAC must be on).
Touches: `.github/workflows/release.yml`, `scripts/New-SigningCert.ps1`, `tests/Ferry.Engine.Tests/{FileCopierTests,TreeCopierParallelTests}.cs`, `STATE.md`, `HANDOFF.md`.

## M1 merged into main; CI green — 28 November 2026 (Claude)

CI had failed on every run since 18 November: GitHub's Windows runner is an administrator and Ferry refuses to copy elevated, so the CLI tests failed. `build.ps1` now runs them as a temporary standard user on GitHub-hosted runners only (random masked password; user, profile and folder access removed in every exit path; 10-minute stop; every listed CLI test must pass), reviewed by the security auditor. The planning test checks linear growth instead of a fixed time. Speed after the security fixes: no slowdown. PR #1 merged (dcaa8b6). Left for the owner: signing secrets in the `release` environment, a required reviewer, `v*` tag protection, `.agents/log.jsonl`; then tag `v0.1.0`. Soak not run.
Touches: `build.ps1`, `scripts/Invoke-AsStandardUser.ps1`, `tests/Ferry.Engine.Tests/TreeCopierSecurityTests.cs`, `docs/security/threat-model.md`, `docs/perf/results.md`, `STATE.md`.

## Task 17: soak script and milestone security review — 28 November 2026 (Claude)

`soak.ps1` (speed-capped copy → verify → move → delete loop with random freezes and kill+resume; owned-folder safety; optional `-MoveRoot`) built and reviewed; trial passes; the 4-hour run was not done (user: not now). README gained Ferry CLI usage. `/security-review`: no reportable findings (a source-junction race kept as hardening). Security-auditor milestone audit: 1 medium (release job exposed secrets to build steps), 7 low, 10 info — fixed in rounds A (engine/CLI: listed-file identity, unsafe names, resume preview, size caps, plain stop on journal failure, invisible-character scrub), B (release split with SHA-256 manifest, nuget.org-only, Dependabot cooldown, non-exportable signing key, personal paths removed), C (reopen containment on id-less volumes, journal format v1, tag-trigger risk documented); each round reviewed. Owner actions before v0.1.0 listed in STATE. Full `./build.ps1`: 939 tests, 938 passed, 1 skipped.
Touches: `soak.ps1`, `README.md`, `src/Ferry.Engine/*`, `src/Ferry.Cli/*`, `src/EveryApp.Core/{FileSystem,Jobs,Paths,Settings}/*`, tests, `.github/workflows/release.yml`, `.github/dependabot.yml`, `nuget.config`, `scripts/New-SigningCert.ps1`, `bench.ps1`, `.agents/tasks/*`, `docs/superpowers/specs/2026-11-06-ferry-suite-v1-design.md`, `docs/security/threat-model.md`, `STATE.md`.

## Start-up, sector size, fair bench: NVMe gate met — 27 November 2026 (Claude)

Start-up: `DevicesOf` spent 560 ms per run on a WMI Storage Spaces lookup; now only when a disk's bus type is Storage Spaces (Task 9; one-file copy 0.73 → 0.19 s). Mixed verify-on gap: the small-file check itself costs ~nothing; Ferry alone 45 s vs FastCopy 50 s, but a FastCopy run slows whatever copy runs next (cause unknown; not CPU, not drive busy). Per-step timing found two extra handle opens per checked file for the sector size: now once per job root (Task 10; after-FastCopy run 80 → 61 s). `bench.ps1` runs each tool off then on back to back. Mixed, 3 rounds: 0.90 / 0.64; large 0.78 / 1.00. Reviews clean. Full `./build.ps1`: 881 tests, 880 passed, 1 skipped.
Touches: `src/EveryApp.Core/Scheduling/{WindowsDeviceResolver,IVolumeApi,NativeVolumeApi}.cs`, `src/EveryApp.Core/NativeMethods.txt`, `src/Ferry.Engine/{FileCopier,CopyProgress,TreeJob,SectorSizeCache}.cs`, tests, `bench.ps1`, `docs/perf/results.md`, `STATE.md`.

## Large files: several chunks in flight — 27 November 2026 (Claude)

Found with probes on the drives (user-approved writes): a plain copy runs 1.02 GB/s with one 4 MiB chunk in flight and 2.5 GB/s with 4; Ferry ran ~1.0 because a write to a fresh part file runs inside the Windows call, so its read and write loops never overlapped. Task 8 keeps 4 reads and 4 writes in flight per large file (hashed in order; rescue still one at a time) and the check reads 4 ahead; retry handles made safe for concurrent calls. Reviews clean; security review L1–L3 fixed (identity checked on the reopened handle, stop after a failed check), threat model updated. Large set vs FastCopy, 1 round: 0.78 off / 1.00 on (pass; were 1.28 / 1.39). Full `./build.ps1`: 871 tests, 870 passed, 1 skipped.
Touches: `src/Ferry.Engine/{FileCopier,RetryHandles,ThreadPoolHop,Verifier}.cs`, `src/EveryApp.Core/FileSystem/*` (file id on handles), tests, `docs/security/threat-model.md`, `docs/perf/results.md`, `STATE.md`.

## Parallel copies built and measured — 27 November 2026 (Claude)

User chose several workers per job on solid-state drives (hard drives stay one at a time). Built by plan `2026-11-26-ferry-parallel-copy` (7 tasks, subagent-driven, each reviewed): drive-kind probe (seek penalty), thread-safe job state, per-file progress slots, large-file turns (one copy and one check at a time, check behind the next copy), the parallel job loop with reserved names, a `jobs` bench mode. Reviews caught: a file starting after "stop", a stale wait message, 8.3 look-alike names, a cold-cache bench bias; all fixed. Security-auditor: no critical/high/medium; L1 fixed, three low risks accepted. Default set to 8 workers from a 1/2/4/8 probe. Gate run (source now a Storage Space): mixed 0.74 / 1.62, large 1.28 / 1.39; the large-file drop is the setup (old/new A/B equal). Final review: ready to merge, 7 minors fixed. Full `./build.ps1`: 849 tests, 848 passed, 1 skipped.
Touches: `src/EveryApp.Core/Scheduling/{DriveKind,WindowsDriveKindProbe,IVolumeApi,NativeVolumeApi}.cs`, `src/EveryApp.Core/NativeMethods.txt`, `src/Ferry.Engine/{TreeCopier,TreeJob,TreeMover,TreePlanner,InFlightCopies,LargeFileGates,FileCopier,CopyProgress,CopyResult,JobOutcome,ProgressTracker,SpeedLimiter,ChecksumWriter,NameAllocator}.cs`, `bench/Ferry.Bench/{JobsProbe,Program,Sweep}.cs`, tests, `docs/security/threat-model.md`, `docs/perf/results.md`, `docs/superpowers/{specs,plans}/2026-11-26-ferry-parallel-copy*`, `STATE.md`.

## Task 16 measured: speed gate not met — 22 November 2026 (Claude)

Card 007 re-run twice (stale base, then Codex sandbox with no NuGet TLS or disk access), then done in-session. Built `bench/Ferry.Bench` (micro-benchmarks, data generator, tuning sweep, standby-cache flush) and `bench.ps1` (FastCopy vs `ferry copy`, alternating). Profiling found two small-file costs: the per-file flush (~80%) and a 5–7 ms antivirus wait when verify reopened a just-written file. User chose "skip the flush, recheck on resume". Verify now reads small files back through the open unbuffered handle; part files lost write-through. Security-auditor findings M1, M2, L1–L3 fixed and tested. Results (NVMe only, HDD offline): large verify off 0.52× FastCopy; large verify on 1.17×; mixed 2.02× / 7.61×. Gate not met; the options are in `docs/perf/results.md`, pending the user. Large-set sweep skipped to spare the drives; defaults unchanged. Full `./build.ps1`: 729 tests, 728 passed, 1 skipped.
Touches: `bench/`, `bench.ps1`, `bench.example.json`, `src/Ferry.Engine/{FileCopier,TreeJob,ResumeRecovery,CopyProgress,JobOutcome,RetryHandles,CopierTuning}.cs`, `src/EveryApp.Core/{Jobs/JobJournal,FileSystem/*}.cs`, tests, `build.ps1`, `.github/workflows/release.yml`, `docs/security/threat-model.md`, `docs/perf/results.md`, `STATE.md`.

## Cards 004 and 006 merged; card 007 held — 18 November 2026 (Claude)

Card 006 (task 15, `ferry` CLI by Codex) reviewed and merged: strict option allow-list, response files off, scrubbed output, previews + confirmation for moves/replacements, Ctrl+C and kill/resume tests. Codex's four notes were blocked retries (no NuGet, sandbox pipes); it hand-wrote the System.CommandLine 2.0.2 lock entries, which the locked restore here validated. Fix-ups: `--rescue` enabled (written before task 14), `--if-unreadable ask` still refused (engine has no prompt until M2), `ferry verify` compares sizes before hashing; tests updated (rescue copy, same-size-different-bytes). Card 004's M2 Ctrl+V risk note merged. Card 007 (task 16) held: no harness or measurements, seven "blocked" notes, stale premises. Full `./build.ps1`: 703 tests, 702 passed, 1 skipped (ReFS).
Touches: `src/Ferry.Cli/FolderVerifier.cs`, `src/Ferry.Cli/CliApplication.cs`, `tests/Ferry.Cli.Tests/CliTests.cs`, `docs/security/threat-model.md`, `STATE.md`, `HANDOFF.md`.

## Task 14 accepted and merged — 18 November 2026 (Claude)

Card 002's branch (`agent/002-task14-rescue`, Codex/Qwen work, last `838732e`) passed the full `./build.ps1` run here: locked restore, format check, build with 0 warnings, 671 tests (670 passed, 1 skipped: no ReFS drive). Codex's eight 12 Nov entries were all "acceptance blocked by sandbox" (named pipes, git locks); condensed here. Their substance: rescue bisects bad blocks down to sectors (2 retries, zero-fill, per-file cap `MaxLostSectors`), writes `<dest>.ferry-lost.txt`, and rescued files count as warnings, never "verified"; rescued moves keep the source. Network/sharing retries back off from 1 s up to 30 s (5 min budget), then reopen handles. A reopened source must match its file ID, size and timestamp. A reopened part file must resolve to the same final path, with no links followed. Any reopened write is hash-checked even with Verify off. Known limits: resume recopies rescued files, and an existing lost report gives a report-not-saved warning. Claude reviewed the code and found no issues. Threat model updated by Codex.
Touches: `src/Ferry.Engine/`, `src/EveryApp.Core/FileSystem/`, tests, `docs/security/threat-model.md`, `STATE.md`, `HANDOFF.md`.

## Explorer tab paste bug = Ultracopier — 11 November 2026 (Claude)

Ctrl+V pasted into the left-most tab of a multi-tab Explorer window. PasteCatcher's live log showed it matched the right tab and passed the key through; the misroute also happened with PasteCatcher off, and only on Ctrl+V (right-click paste fine). Quitting Ultracopier (startup item, takes over paste) fixed it. Speculative PasteCatcher hardening was reverted (it did not fix anything). Added a note to MANUAL-TEST step 11. Open: Ferry's M2 paste hook will compete with such tools; not yet in the spec.
Touches: `spikes/explorer-interception/MANUAL-TEST.md` (commit `7f1bb7f`), `STATE.md`, `HANDOFF.md`. No code.

## Agent setup aligned to agent-ops — 8 November 2026 (Claude)

Codex had no instructions in this repo (only `CLAUDE.md` existed). Shared rules now live in `AGENTS.md` (Codex reads it; Claude imports it). `STATE.md` is the start-of-session read and points into the spec, plan and progress log rather than copying them. `comprehensive-review` plugin enabled for this repo only (its security-auditor agent does the milestone security reviews; it's disabled globally).
Touches: `AGENTS.md`, `CLAUDE.md`, `STATE.md`, `HANDOFF.md`, `.claude/settings.json`, `.agents/`. No code.
