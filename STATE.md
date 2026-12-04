# EveryApp — STATE (read this first, every session)

Only mandatory start-of-session read. Keep under ~200 lines. `/handoff` replaces the ▶ START HERE block; history goes in `HANDOFF.md`.

## ▶ START HERE (updated 2026-12-04, by Claude Opus 5.5 — M1 complete; deferred minors swept, cards 002–007 closed)

- **Deferred minors swept (branch `chore/m1-minors-sweep`):** every `minor (deferred)` line in the M1 progress log is now fixed, already done, accepted with a reason, or carried to M2 (rulings at the end of the progress log). Fixed: unreadable link tags treated as links, slash-written device paths refused, JSON/URL passwords scrubbed from logs, resume reports leftovers it can't delete, size and network-folder wording, quick-hash boundary tests, `build.ps1` lock-file check and certificate clean-up order. Full `./build.ps1`: 961 tests, 0 failed. Cards 002–007 have a `closed:` line; their local `agent/00x-*` branches (and stale `kcopy/agent/*` refs) are still there for the owner to delete.
- **M1 is complete.** `main` has all of it. **v0.1.1 is the first release** (2026-12-03): signed zip, CycloneDX SBOM, SLSA provenance; checked after download (all four Ferry binaries `Valid`, signer "EveryApp (self-signed)"; `gh attestation verify` passes against `refs/tags/v0.1.1`). The `v0.1.0` tag exists without a release: its run failed at the SBOM step (CycloneDX 6 dropped `-j`, now `-F Json`, PR #13) and the tag ruleset blocks deleting or moving `v*` tags.
- **Soak (2026-12-03, user counted it):** 3 h 51 min of the 4 h run, mixed set (64,602 files, 4.3 GB), 5 MB/s cap, no `-MoveRoot` (move step is a same-volume rename). 10 full cycles: every copy 64,602 / 0 skipped / 0 failed, 20 of 20 checks matched, 1 kill mid-copy resumed and matched. Peak working set per copy flat at ~155–175 MB, handles ~410–450, no growth. It stopped because the PC was shut down (not a Ferry fault), so no SOAK PASS line was written. Not covered: a kill during a cross-volume move.
- **Release setup done by the owner:** signing certificate made with `scripts/New-SigningCert.ps1` (fixed for Windows PowerShell 5.1 in PR #13), `EVERYAPP_SIGN_*` stored as `release`-environment secrets, owner is the required reviewer, `v*` tags protected from deletion and moves. Each release run waits for the owner's approval before signing.
- **CI flakes fixed (PR #13):** the per-chunk allocation test counts the whole process, so it now checks the best of three measurements; the kill-and-resume parallel test allowed too little (f6 can finish before the simulated crash).
- **Branch:** `main` has all of M1 (PR #1 merged 2026-11-28 as dcaa8b6). CI is green: GitHub's runner is an administrator and Ferry refuses to copy elevated, so `build.ps1` runs the CLI tests as a temporary standard user on GitHub-hosted runners only (`scripts/Invoke-AsStandardUser.ps1`). Locally, `build.ps1` and `soak.ps1` must run from a non-administrator window (on a PC with UAC off, nothing is non-administrator). CodeQL green.
- **Task 17 (2026-11-28):** `soak.ps1` built and reviewed (copy → verify → move → delete loop with random freezes and kill+resume, speed-capped; optional `-MoveRoot` for a cross-drive move); README has Ferry CLI usage. Milestone security review: `/security-review` (no reportable findings; source-identity hardening kept) + security-auditor (0 critical/high, 1 medium, 7 low) — all fixed or accepted in three rounds, each reviewed: copy/move only the file that was listed, unsafe source names refused, resume previews risky saved options, journal and settings size caps, journal format v1 (unknown versions refused), release workflow split (build job has no secrets; release job checks a SHA-256 manifest, then signs), nuget.org-only restore, Dependabot cooldown, signing key non-exportable, personal paths removed from task cards and the spec. Speed after the fixes (Ferry alone, mixed): verify off 31.0 s (a first run took 65.5 s), verify on 33.8 s — no slowdown (were 42–46 / 40–45 s). Full `./build.ps1`: 939 tests, 938 passed, 1 skipped.
- **Owner decision still open:** `.agents/log.jsonl` is tracked, with 11 lines of personal paths (also in git history).
- **Done since 2026-11-26:** parallel copies (up to 8 files at once on SSDs; HDD, unknown, network, removable, rescue and same-volume moves one at a time). Task 8: a large file keeps 4 reads and 4 writes in flight, the check reads 4 ahead; reopen identity checked on the opened handle (security L1–L3 fixed). Task 9: start-up 0.73 → 0.19 s (WMI Storage Spaces lookup only when a disk is a Storage Space; Spaces still pay ~0.56 s). Task 10: sector size asked once per job root, not twice per checked file. `bench.ps1` now runs each tool off then on back to back. Full `./build.ps1`: 881 tests, 880 passed, 1 skipped.
- **Old NVMe source is gone** (now in an array): the Storage Space → NVMe setup is the bench baseline from now on.
- **Speed gate (≤1.10 × FastCopy), 2026-11-27, NVMe: met on every set.** Large 0.78 / 1.00 (verify off / on, 1 round); mixed 0.90 / 0.64 (3 rounds). Caveat: a FastCopy run slows whatever copy runs next on this PC (FastCopy too), so mixed ratios depend on run order; like for like, mixed verify on is about 0.81 (both after Ferry) or about 1.0 (both after FastCopy). Details in `docs/perf/results.md`. HDD sets not run.
- **New accepted risk:** a finished copy job is never resumed, so a power cut seconds after it ends can leave small files blank (threat model; possible fix: one drive flush at job end).
- **M2 risk to carry:** Ferry's Ctrl+V hook will compete with copy tools like Ultracopier. Test with one running; decide detection/handling. Not yet in the spec.
- **Waiting on the user:** the `.agents/log.jsonl` decision; HDD back online for the HDD sets; optional Explorer spike Part A `--swallow` (step 17+) and Part C; left-drag decision before M2. Bench data is still on the test drives (`ferry-bench`, `ferry-bench-out` folders, ~25 GB) for reruns; the soak's output folder still holds a partial cycle-11 copy (the next soak run empties it).
- **Next step:** start M2 (brainstorm → plan from the spec). The M2 carry-overs from the sweep are listed at the end of the progress log. Open notes: the after-FastCopy slowdown (cause unknown); Storage Space runs pay ~0.56 s WMI; confirm a misaligned unbuffered write (mount point inside a destination) fails only that file; optional soak with `-MoveRoot` to cover a kill during a cross-volume move.
- **Touches (this update):** `STATE.md`, `HANDOFF.md`.

## Current state

| Area | State |
|---|---|
| M1 tasks 1–12 | Complete, each review-clean after ≤1 fix round |
| M1 task 13 (tree copy) | Complete — task review + 3 security rounds clean |
| M1 task 14 (rescue + retry) | Complete — full build.ps1 green, Claude review clean, merged 2026-11-18 |
| M1 task 15 (`ferry` CLI) | Complete — card 006 merged, Claude review, `--rescue` enabled, 703 tests green (2026-11-18) |
| M1 task 16 (speed) | Complete — speed gate met on every NVMe set (2026-11-27); HDD sets not run |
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
