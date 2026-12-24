# EveryApp

A suite of small, stable, lightweight, secure Windows 11 utilities, built with C# on .NET 10.

- Ferry: copy and sync (first app, in progress)
- More apps follow; see `docs/superpowers/specs/` for the design.

## Build

Requires the .NET SDK pinned in `global.json` and PowerShell. The version is exact, because the native compiler package in the lock files comes with it: when you change it, run `dotnet restore --force-evaluate` and commit the lock files too.

```powershell
./build.ps1                 # restore (locked), format check, build, test
./build.ps1 -Configuration Debug
./build.ps1 -SkipTests
```

CI runs exactly this script.

## Ferry CLI

`ferry.exe` is built to `artifacts/bin/Ferry.Cli/release_win-x64/` (`./build.ps1` or `dotnet build src/Ferry.Cli -c Release`). Run `ferry --help` for the short list.

```powershell
ferry copy <source>... <destination>    # copy files and folders; checks every file after copying
ferry copy <source>... <destination> --move   # copy, then remove the source once each file is checked
ferry resume <job-id>                   # finish a job that was stopped or interrupted
ferry verify <folderA> <folderB>        # compare two folders by content
ferry jobs                              # list saved jobs and whether they finished
```

Options for `copy`:

- `--if-exists ask|overwrite|newer|skip|rename|keep-both`: what to do when a file is already there (default `ask`).
- `--if-unreadable retry-skip|stop`: what to do with a file that cannot be read (`ask` is not available yet). `--rescue` saves what it can from a failing drive and lists what it could not read.
- `--limit 50MB/s`: cap the speed. `--exclude <glob>` skips matching names (repeat it for more).
- `--no-verify`: skip the check after copying (faster, less safe).
- `--dry-run`: show what would happen and change nothing.
- `--yes`: confirm the preview that moves and automatic replacements show.
- `--json`: print one JSON event per line, for scripts. It needs an `--if-exists` rule other than `ask`.

`resume` takes only `--json` and `--yes`; it cannot be given a new `--limit`.

Exit codes: 0 success, 1 problems, 2 blocked, 3 cancelled, 4 invalid arguments, 10 internal error.

`bench.ps1` compares Ferry's speed with FastCopy on your drives (copy `bench.example.json` to `bench.local.json` first). `soak.ps1` runs copy, verify and move in a loop for hours, with random stalls and crashes, and reports whether anything leaked or failed. Give it `-MoveRoot <folder>` (another volume if you can) so the move step really copies; without it the move is only a rename. Both need real drives and are not part of `build.ps1`.

## Try the Ctrl+V helper (preview)

A small tray program that takes over Ctrl+V (and Shift+Insert) in File Explorer and pastes with a Ferry copy window instead of Windows' own copy box. It is an early preview: start with test files only. `docs/manual-tests/2026-12-08-ferry-ctrl-v-slice.md` is the hand test. Releases after v0.1.1 include it, signed, next to `ferry.exe`; the copy window needs the .NET 10 Desktop Runtime.

```powershell
scripts\Publish-Slice.ps1                  # builds Ferry.App and Ferry.Helper into artifacts\slice\
artifacts\slice\Ferry.Helper.exe           # starts the helper; a Ferry icon appears in the tray
```

Right-click the tray icon:

- **Catch Ctrl+V in File Explorer**: tick to let Ferry paste, untick to let Windows paste as usual.
- **Start with Windows**: starts the helper when you sign in.
- **Exit**: stops the helper. Ctrl+V is back to normal at once.

If Ferry can't take a paste, Windows pastes as usual. The helper never runs as administrator: it refuses to start if you use "Run as administrator", and so does the publish script. Its log is in `%LOCALAPPDATA%\EveryApp\Ferry\logs` and holds no file names.
