# Task 16: Ferry speed against FastCopy

Measured 2026-11-22 with `bench.ps1` (Ferry CLI against FastCopy, both run as programs, alternating which goes first, destination emptied before every run). Median of 3 rounds.

## Test PC

- CPU: Intel Core i5-13600K (20 threads), 64 GB RAM, Windows 11 Pro.
- From: WD_BLACK SN850X 2 TB (NVMe). To: Samsung SSD 980 1 TB (NVMe, no DRAM cache).
- Windows Defender real-time protection on (default).
- Standby cache **not** cleared between runs (needs an administrator; `bench.ps1` does it when run elevated). Large files bypass the cache on both tools (unbuffered I/O); the small files' source data was cached for both tools alike.
- The HDD sets were first not run (no HDD available). Ferry was timed alone on them on 2026-12-06 (see "HDD sets, Ferry alone"); the FastCopy ratio is still open.
- Another heavy program (browser tests) ran during part of the measurements; runs vary by up to 2x, so read the ratios as rough.

## Result against the release gate (Ferry ≤ 1.10 × FastCopy)

| Set | Files | Size | Verify | FastCopy | Ferry | Ratio | Gate |
|---|---:|---:|---|---:|---:|---:|---|
| NVMe → NVMe, large (20 × 1 GiB) | 20 | 20 GiB | off | 18.2 s | 9.4 s | 0.52 | pass |
| NVMe → NVMe, large | 20 | 20 GiB | on | 19.2 s | 22.4 s | 1.17 | **fail** |
| NVMe → NVMe, mixed (2 GiB large + 2 GiB of 1–64 KiB files) | 64,602 | 4 GiB | off | 53.4 s | 108 s | 2.02 | **fail** |
| NVMe → NVMe, mixed | 64,602 | 4 GiB | on | 57.1 s | 434 s | 7.61 | **fail** |
| NVMe → NVMe, small (10,000 × 1–64 KiB), not gated | 10,000 | 318 MiB | off | 6.5 s | 15.2 s | 2.36 | – |
| NVMe → NVMe, small, not gated | 10,000 | 318 MiB | on | 6.5 s | 22.9 s | 3.53 | – |
| HDD → NVMe, large and small | – | – | – | – | – | – | Ferry alone measured 2026-12-06 (see "HDD sets"); FastCopy ratio not run |

**The gate is not met.** Large files without verify are twice as fast as FastCopy; everything with many small files, and large files with verify, are slower.

## Why (measured, not guessed)

Profiled with `dotnet-trace` and small probes on the same drives.

1. **Forcing each small file to disk** (FlushFileBuffers before the rename) was about 80% of a small file's copy time. *Changed:* copies now skip it for files under 8 MiB (moves, rescued and reconnected files still flush); the journal marks those files and a resume checks them again (see the threat model). Small set, verify off: 16.6 s → 12–15 s.
2. **Reopening a file just after writing it waits 5–7 ms** (antivirus scans a new file on its first open; 0.5 ms a moment later). Verify reopened every file to read it back, so 10,000 small files spent about a minute waiting. *Changed:* small files are now written unbuffered and read back through their own still-open handle (still a read from the drive, not the cache). Small set, verify on: 86 s → 18–23 s. Write-through on part files cost a further ~1 ms per small file with verify on and is not needed for safety, so it was removed.
3. **What is left** for small files is per-file work FastCopy does not do: the journal records, the part file and rename, separate opens for checks, dates and attributes. About 0.8 ms per file more than FastCopy with verify off. In the mixed set, verify on costs ~6.7 ms per small file against 2.3 ms in the small set; the likely cause is the destination drive (no DRAM cache) handling tens of thousands of small unbuffered writes and reads, but this is not proven yet.
4. **Large files with verify:** Ferry copies, then reads the copy back, one after the other. FastCopy's verify costs it almost nothing (it overlaps reading back with copying the next file). Tuning buffer sizes cannot close that; overlapping can.

## Tuning levers (R27)

The buffer size (1/4/8/16 MiB), pipeline depth (2/4/8), unbuffered threshold (1/8/32 MiB) and file order were **not swept on the full sets**: a sweep of the large set would write about 500 GB to the test drives, and none of the gaps above comes from these levers (large files without verify are already 2x FastCopy). A smoke sweep of 1,000 small files showed only noise between the choices. **Defaults are unchanged:** 4 MiB buffer, depth 4, 8 MiB unbuffered threshold, smallest file first. `Ferry.Bench sweep` is ready for when a lever is worth measuring.

## Micro-benchmarks (BenchmarkDotNet, one core)

| What | Result |
|---|---|
| Buffer pool rent + return (1 MiB and 4 MiB) | 40 ns, no allocation |
| XxHash3, 64 MiB in 4 MiB pieces | 6.05 ms ≈ 11 GB/s (plan target ≥ 10 GB/s: met) |
| SHA-256, same | 26.6 ms ≈ 2.5 GB/s |
| FileCopier, 256 MiB in the temp folder | not run (writes several GB; run `bench.ps1 -Micro -MicroFilter '*FileCopier*'` when useful) |

## What would close the gap (for the user to decide before M2)

- **Copy several small files at once** (FastCopy does): hides the per-file waits. The engine copies one file at a time today; this touches the job loop, journal order and progress.
- **Verify large files while the next one copies:** removes most of the large-file verify cost.
- **Do less per small file:** fewer separate opens and checks per file, where safety allows.
- Measure the HDD sets once the HDD is back.

## Parallel copies (2026-11-27)

Ferry now copies several files at once when every drive is a solid-state drive (see `docs/superpowers/specs/2026-11-26-ferry-parallel-copy-design.md`), and checks a large file while the next one copies. Measured on the same PC with one change: the source is now a Windows Storage Space (the earlier single NVMe source was no longer available). The destination is the same Samsung SSD 980 1 TB. Ferry reports the Storage Space as a solid-state drive. Standby cache not cleared (not run as administrator).

### How many files at once

`Ferry.Bench jobs` on the small set (10,000 files of 1–64 KiB, 318 MiB), whole jobs through the engine:

| Files at once | Verify off | Verify on |
|---:|---:|---:|
| 1 | 14.25 s | 20.08 s |
| 2 | 9.41 s | 11.91 s |
| 4 | 7.25 s | 8.10 s |
| **8** | **5.76 s** | **6.21 s** |

**Default changed to 8** (the fastest in both rows).

Counts above 8, two passes in opposite order (verify off / on, seconds):

| Files at once | Pass 1 (rising order) | Pass 2 (falling order) |
|---:|---:|---:|
| 8 | 4.49 / 5.22 | 4.05 / 4.84 |
| 12 | 3.90 / 4.81 | 4.43 / 4.89 |
| 16 | 4.03 / 4.53 | 4.41 / 5.01 |
| 24 | 3.89 / 4.63 | – |
| 32 | 4.28 / 5.31 | – |

Above 8 there is no gain: whichever count runs later in a pass looks faster, and the order flips the result. 8 stays (the smaller count wins a tie). Runs vary by about 25% from one day to the next (8 workers: 5.8 s in the first probe, 4.0–4.5 s here).

### Against FastCopy (median of 3 rounds)

| Set | Verify | FastCopy | Ferry | Ratio | Gate | Ratio on 2026-11-22 |
|---|---|---:|---:|---:|---|---:|
| Large (20 × 1 GiB) | off | 18.17 s | 23.23 s | 1.28 | **fail** | 0.52 |
| Large | on | 18.15 s | 25.30 s | 1.39 | **fail** | 1.17 |
| Mixed (64,602 files, 4 GiB) | off | 70.46 s | 52.08 s | 0.74 | pass | 2.02 |
| Mixed | on | 52.69 s | 85.54 s | 1.62 | **fail** | 7.61 |

- **Many small files:** the gap is mostly closed. Mixed with verify off is now faster than FastCopy; with verify on, Ferry's time fell from 434 s to 86 s. Mixed runs varied a lot (Ferry 40–95 s, FastCopy 51–72 s), so read those ratios as rough.
- **Large files got slower on this setup, not because of this change.** Verify off went from 9.4 s to 23.2 s. A before/after run of the Ferry CLI on 4 of the large files (verify off, alternating) took 4.5 s and 4.0 s with the code from before parallel copies, and 4.0 s and 4.1 s with the new code: the same. A read-only test shows the Storage Space reads at 1.6 GB/s with one or four reads waiting, and 2.3 GB/s with sixteen; Ferry keeps four waiting and reached about 0.9 GB/s over the whole set. The likely causes are the new source and the destination (no DRAM cache) after many gigabytes of writes in a row; not proven. FastCopy's large-file times did not change between the two days.
- **Large files with verify** now cost Ferry about 2 s more than without (25.3 against 23.2 s), down from 13 s: checking behind the next copy works.

### Large files: several chunks in flight (2026-11-27)

The large-file gap was Ferry moving one 4 MiB chunk at a time. A plain test copy of 2 × 1 GiB on these drives (unbuffered, files deleted after) ran at 1.02 GB/s with one chunk in flight and 2.30 / 2.49 / 2.50 GB/s with 2 / 4 / 8 (16 MiB chunks × 4: 2.45). The destination alone writes 2.6 GB/s at any depth, so it was not the limit. Ferry's read and write loops were meant to overlap, but a write into a fresh part file runs inside the Windows call itself, so only one ran at a time.

Ferry now keeps up to 4 reads and 4 writes in flight per large file (hashed in file order; rescue mode still reads one chunk at a time), and the check reads 4 chunks ahead. Measured with temporary timing: the copy of one 1 GiB file takes 0.59–0.70 s (was about 1.0 s). Each Ferry run also has a fixed start-up cost of about 0.7 s (a one-small-file copy takes 0.71 s), worth a look later.

Large set against FastCopy, **one round** (the large set's runs varied under 3% before, so one round was judged enough):

| Set | Verify | FastCopy | Ferry | Ratio | Gate | Before this change |
|---|---|---:|---:|---:|---|---:|
| Large (20 × 1 GiB) | off | 18.20 s | 14.28 s | **0.78** | pass | 1.28 |
| Large | on | 18.15 s | 18.20 s | **1.00** | pass | 1.39 |

### Mixed set after the large-file change and the start-up fix (2026-11-27, 3 rounds)

| Set | Verify | FastCopy (3 runs) | Ferry (3 runs) | Ratio (medians) | Gate |
|---|---|---|---|---:|---|
| Mixed | off | 72.4 / 49.5 / 64.0 s | 44.5 / 42.6 / 43.2 s | **0.68** | pass |
| Mixed | on | 49.9 / 49.9 / 47.7 s | 72.9 / 72.5 / 72.4 s | **1.45** | **fail** (was 1.62) |

Ferry is now steady from run to run; FastCopy is not (its verify-on runs were faster than its verify-off runs). Ferry's check costs about 29 s on this set, about 0.45 ms per small file, against about 0.08 ms per file on the 10,000-file small set. Ferry reads every small file back from the drive itself (unbuffered, through its still-open handle), never from Windows' memory cache.

**Start-up:** each run used to spend 0.56 s asking Windows (WMI) for Storage Spaces members, even with no Storage Space involved. It now asks only when a disk really is a Storage Space: a one-file copy within the system drive takes 0.19 s (was 0.73 s). A run involving a Storage Space (like this bench's source) still pays it.

### Mixed with verify on: what the 1.45 really is (2026-11-27)

- Ferry's small-file check itself costs almost nothing: the 64,600 small files alone take 46.6 s with verify off and 43.9 s with it on (30,000 files: 20.2 / 23.2 s; 10,000: 7.0 / 7.2 s).
- The whole mixed set with verify on, Ferry alone: **45.2 s** (FastCopy's median with verify on: 49.9 s).
- The same run straight after a FastCopy run: 79.7 s; still 79.3 s after waiting until the destination drive showed 100% idle. Ferry with verify off is not slowed. In the gate run, a FastCopy run always came just before each of Ferry's verify-on runs.
- Per-step timing showed only "open the source and create the part file" slowing down (107 → 412 thread-seconds). With verify on, Ferry opened two extra handles per file just to ask the sector size. Ferry now asks once per job root (Task 10).
- After that change, FastCopy (verify on) then Ferry (verify on) back to back: FastCopy 38.4 s, Ferry **61.1 s** (was 79.7 s). Better, but opening files is still slower right after a FastCopy run; the cause (antivirus or the search indexer catching up after tens of thousands of new files is likely) is not proven.

### Mixed set, new run order (2026-11-27, 3 rounds)

`bench.ps1` now runs each tool verify off then on back to back, swapping which tool goes first each round.

| Verify | FastCopy (3 runs) | Ferry (3 runs) | Ratio (medians) |
|---|---|---|---:|
| off | 47.5 / 47.3 / 51.3 s | 42.7 / 41.5 / 62.1 s | 0.90 |
| on | 62.9 / 63.0 / 56.1 s | 40.0 / 40.2 / 39.6 s | 0.64 |

**This order is not neutral either.** A FastCopy run slows whatever runs straight after it, FastCopy included, and the next run absorbs it: FastCopy's verify-on runs took 48–50 s when they followed a Ferry run (previous order) and 56–63 s when they followed its own verify-off run (this order); Ferry's one slow run here (62.1 s, verify off) is the one that followed FastCopy's verify-on run, and Ferry's next run was back to 39.6 s. Waiting until the CPU was idle did not clear it (Ferry 59.6 s after an 8 s quiet period). The cause is not known (Windows' memory standby list after FastCopy's cached I/O is a candidate; clearing it needs an administrator, and Ferry refuses to run elevated).

Like-for-like comparisons, verify on, both from today:

| Both runs straight after… | FastCopy | Ferry | Ratio |
|---|---:|---:|---:|
| a Ferry run | 47.7–49.9 s | 39.6–40.2 s | about 0.81 |
| a FastCopy run | 56.1–63.0 s | 61.1 s (one run) | about 1.0 |

Either way the gate (≤ 1.10) is met for mixed with verify on.

### After the M1 security fixes (2026-11-28)

The milestone security fixes added a check on every copied file that the file opened is the one that was listed. Ferry alone, mixed set, Storage Space → NVMe: verify off 65.5 s (first run of the session, then **31.0 s** on a repeat), verify on **33.8 s**. Before the fixes these were 42–46 s and 40–45 s, so the new checks cost no measurable time; the first-run outlier matches the "first copy after other activity is slower" effect seen before.

### HDD sets, Ferry alone (2026-12-06)

Source: a two-disk mirror Storage Space on WDC WD30EZRX hard drives. Destination: WD_BLACK SN850X 4000GB (NVMe). FastCopy was not installed, so there is no ratio yet. The run was not elevated, so the standby cache could not be cleared. Instead, every source file was opened once without buffering before each run, which drops it from the cache. A check confirmed this works: a plain read of the small set took 0.21 s warm and 102.2 s after the purge.

| Set | Files | MiB | Verify off | Verify on | Rounds |
|---|---|---|---|---|---|
| HDD → NVMe, large | 20 | 20,480 | 136.9 s (150 MiB/s) | 114.9 s (178 MiB/s) | 1 |
| HDD → NVMe, small | 10,000 | 318 | 94.4 s (94.3–95.3) | 94.8 s (94.7–94.8) | 3 |

- **Small:** Ferry copied the cold set in 94 s, faster than a plain one-at-a-time read of the same cold files (102 s). The hard drives' seek time sets the pace (about 9.4 ms per file), and the check adds nothing measurable because it reads back from the NVMe.
- **Large:** about 150–180 MiB/s, which is the mirror's sequential read speed. Verify on came out faster than verify off in this single round, so the spread is the drives' own variation, not a cost of the check.
- **Still to do:** the same sets with FastCopy for the ratio, once it is installed again.

### Still open

- Large files: done on this setup (above). The single-NVMe source of 2026-11-22 is gone (now part of an array), so this Storage Space → NVMe setup is the baseline from here on.
- Mixed with verify on: met (0.64 in the new order; about 0.81 or 1.0 like for like, above).
- A FastCopy run slows the next copy on this PC (any tool); cause unknown. A truly neutral bench would put the same untimed run (or a cache clear) before every timed run.
- Storage Space users still pay about 0.56 s per run for the WMI lookup.
- HDD sets: Ferry timed alone (above); the FastCopy ratio is still to run.

## How to run

1. Copy `bench.example.json` to `bench.local.json` (git-ignored) and fill in FastCopy's path and the folders. Destinations must be empty or made by the bench tools.
2. `./bench.ps1 -Generate` creates the data and runs the comparison (results in `artifacts/bench/`). Run it as administrator to clear the standby cache between runs.
3. `./bench.ps1 -Micro -MicroFilter '*Hash*'` for a micro-benchmark; `-Sweep` adds the tuning sweep (writes a lot on large sets).
