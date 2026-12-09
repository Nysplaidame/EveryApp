# Ferry Ctrl+V preview: manual test checklist

> **Read this first: keep your real files safe**
>
> - **Only ever use the `FerryTest` folder** that step 2 makes on your desktop. Every file you copy or cut, and every
>   folder you paste into, must be inside `FerryTest`. The few places outside it (This PC, Home, the desktop) are
>   only ever *pasted into* with a FerryTest file on the clipboard, and each step says what to expect.
> - Do **not** select, copy or cut your own files while the helper is running during this test. Ferry is the thing
>   being tested, and a real copy by a half-tested tool is not worth the risk.
> - **Cut** only `FerryTest` files, and only in the steps that say so.
> - If you are unsure about a step, skip it and write "skipped" for its result.
> - **If anything goes wrong** (keys stuck, Ctrl+V does nothing anywhere): right-click the Ferry icon in the tray and
>   choose **Exit**. If there is no icon, press **Ctrl+Shift+Esc**, find **Ferry.Helper.exe** (Details tab) and
>   choose **End task**. Windows goes back to normal at once.

This checklist is for you to run by hand. Real key presses are needed, so this cannot be automated.

Each line has a code (S1, S2, ...). Write what you saw in the **Result** column (pass, fail or skipped, plus a few
words if it failed), or just copy the codes into the "What to send back" block at the end.

Time needed: about 90 minutes for everything. The 200-press test (S5) is the long one.

## Part 0: Get ready

1. Open **Terminal** (PowerShell) in the repo folder. A normal window: **not** "Run as administrator".
2. Make the test folder (dummy files only; it opens in Explorer when done):
   ```powershell
   powershell -ExecutionPolicy Bypass -File spikes\explorer-interception\make-test-files.ps1
   ```
   You get `Desktop\FerryTest` with: `From` (5 files named `FerryTest-file1.txt` ... `FerryTest-file5.txt`), `To`,
   `Empty`, `Drop1`, `Drop2`, `Many` (300 files) and `Archive.zip`. You can remove it all later with
   `make-test-files.ps1 -Remove`.
3. Build both programs into one folder:
   ```powershell
   scripts\Publish-Slice.ps1
   ```
   Expected: it ends with `Folder:` and `Start this:` lines, and "Nothing was started". It builds into
   `artifacts\slice\`. (If PowerShell says scripts are blocked, run it as
   `powershell -ExecutionPolicy Bypass -File scripts\Publish-Slice.ps1`.)
4. Start the helper (still from a normal, non-admin window):
   ```powershell
   artifacts\slice\Ferry.Helper.exe
   ```
   Expected: nothing visible except a small Ferry icon in the tray (click the **^** arrow by the clock if it is
   hidden). Nothing else opens.
5. Find the log: press **Win+R**, type `%LOCALAPPDATA%\EveryApp\Ferry\logs`, press Enter. You should see
   `helper-<date>.log`, and its last line should say `helper started`. Keep this folder open: you will copy lines
   from it at the end. It never contains file names.

## Part 1: The basic paste

Use one Explorer window on `FerryTest` for these.

| # | Do this | Expected | Result |
|---|---|---|---|
| **S1** | In `FerryTest\From`, select `FerryTest-file1.txt` and `FerryTest-file2.txt`. Press **Ctrl+C**. Open `FerryTest\Empty`, click an empty spot in the list, press **Ctrl+V**. | A small Ferry copy window appears (not Windows' own copy box), copies the two files, says "Copied 2 files", and closes by itself after a few seconds. Both files are in `Empty`. | |
| **S2** | Select `FerryTest-file3.txt` in `From`, press **Ctrl+C**, go to `FerryTest\Drop1`, press **Shift+Insert**. | The same Ferry window; the file is pasted into `Drop1`. | |
| **S3** | **Cut**: select `FerryTest-file1.txt` and `FerryTest-file2.txt` in `Empty`, press **Ctrl+X**. Go to `FerryTest\Drop2`, press **Ctrl+V**. Then press **Ctrl+V** a second time in `Drop2`. | The Ferry window says "Moved 2 files". The files are gone from `Empty` and are in `Drop2`. The **second** Ctrl+V does nothing special: the clipboard is empty after a finished move, as in Windows. No files come back, no window. | |
| **S4** | **Cancelled move**: select all 300 files in `FerryTest\Many` (Ctrl+A), press **Ctrl+X**, go to `FerryTest\To`, press **Ctrl+V**, and click **Cancel** in the Ferry window right away. | Copying stops. Files already copied stay. Every file is still either in `Many` or in `To` (none lost: the two folders together hold 300). Press **Ctrl+V** again in an empty spot of `FerryTest\Drop1`: the clipboard is kept after a cancel, so the second paste still lists all 300 original files. The ones already moved by the first paste can no longer be found, so the window reports them as "could not be moved" instead of finishing cleanly. That is expected. Let this second one finish. After it, the "300 together" count no longer holds across `To` and `Drop1` in the way it did after the first paste: count what is left in `Many` instead. | |

Put the files back before you go on: in Explorer, select everything in `To`, `Drop1` and `Drop2`, press **Delete**
(it goes to the Recycle Bin; these are only test files). Or run `make-test-files.ps1 -Remove -Force` and make the folder
again from step 2.

## Part 2: 200 presses

This is the stability test. Ctrl+V and Shift+Insert, in many places. Keep a tally on paper: the goal is **200 presses
with no stuck key, no lost paste, no wrong folder**.

For every press: copy `FerryTest-file1.txt` once (Ctrl+C) and press Ctrl+V or Shift+Insert as many times as you like.
After the first paste into a folder, the Ferry window will ask "This file is already there". Press **Tab** until
**Keep both** has focus and press **Enter** (or click it). Each press must make a window; you can close a finished
window with **Esc**. Do not wait for every window to close: press again after about a second.

| # | Do this | Expected | Result |
|---|---|---|---|
| **S5** | 50 presses of **Ctrl+V** in the file list of `FerryTest\To`. Mix: 25 with the mouse-clicked empty spot, 25 with a file selected in the list. | Each press gives exactly one Ferry window and one result (one new file or a "keep both" copy). Count the files in `To` at the end: it should equal the number of presses plus whatever was there. | |
| **S6** | 50 presses of **Shift+Insert** in `FerryTest\Drop1`. | Same. | |
| **S7** | 40 presses across **tabs**: open `To` in one Explorer tab and `Drop2` in another (**Ctrl+T**). Switch tabs between presses. | Each file lands in the folder of the tab you are **looking at**, never in the other tab. | |
| **S8** | 30 presses with **two Explorer windows** side by side (`To` and `Drop1`), alternating windows. | Each lands in the window you pressed in. | |
| **S9** | 30 presses on the **desktop** (click an empty spot on the desktop). | Each press gives a Ferry window and pastes onto the desktop. **Afterwards delete the `FerryTest-file1...` copies from the desktop** (they are test files, safe to delete). | |
| **S10** | After the 200: type something normal in Notepad (any letters, including **v**). Press Ctrl+V in Notepad, in the address bar of Explorer, and in a browser box. | All ordinary. No stuck Ctrl, no repeated letters, no strange behaviour. | |

If any press misbehaves, write the number it was at and what happened in the Result column of the line.

## Part 3: Places where Ferry must not interfere

Copy `FerryTest-file1.txt` (Ctrl+C) first. Explorer must behave exactly as normal in each of these. No Ferry window may
appear. (Where Explorer itself pastes a copy into a FerryTest folder, that is fine.)

| # | Do this | Expected | Result |
|---|---|---|---|
| **S11** | In `FerryTest\From`, select a file, press **F2** (rename), press **Ctrl+V**, then **Esc**. | The text from the clipboard is pasted into the name box (or nothing); no Ferry window. Esc cancels the rename. | |
| **S12** | Press **Alt+D** (address bar), press **Ctrl+V**, then **Esc**. | Normal text paste in the address bar; no Ferry window. | |
| **S13** | Click the **search box** at the top right, press **Ctrl+V**, then **Esc**. | Normal; no Ferry window. | |
| **S14** | In the **left pane** (navigation pane), click the `Drop2` folder and press **Ctrl+V**. | No Ferry window. Windows may paste into `Drop2`: that is fine. | |
| **S15** | Copy some text in Notepad (select, Ctrl+C). Go to `FerryTest\To`, press **Ctrl+V**. | Windows does its normal thing (nothing happens, or a normal message). No Ferry window. | |
| **S16** | If your keyboard has an **AltGr** key (for example Polish, German, Spanish layouts): in Notepad, press **AltGr+V**. | It types whatever character it normally types. If you have no AltGr, write "skipped". | |
| **S17** | Press **Ctrl+V** in Notepad and in a web browser (with a file still copied). | Normal. Ferry does nothing outside File Explorer. | |

## Part 4: Places where Ferry steps aside (Windows pastes)

Copy `FerryTest-file1.txt` first and use **Ctrl+V** in each place. Ferry should not take these: Windows' own copy
box (or nothing) is expected, not the small Ferry window.

| # | Do this | Expected | Result |
|---|---|---|---|
| **S18** | Go to **This PC** and press Ctrl+V. | No Ferry window. Either nothing happens or you see the Ferry notice (see S51). Nothing is copied to a drive. | |
| **S19** | Go to **Home** (house icon) and press Ctrl+V. | No Ferry window. Windows' normal behaviour (probably nothing). | |
| **S20** | Open `FerryTest\Archive.zip` (double-click: it opens like a folder) and press Ctrl+V. | Not Ferry. Windows' normal zip paste. Go back out afterwards. | |
| **S21** | If you have a **phone** connected over USB and want to try: open it in Explorer and press Ctrl+V. Otherwise write "skipped". | Not Ferry. | |
| **S22** | **Same folder:** copy `FerryTest-file1.txt` from `From`, press Ctrl+V in the **same** `From` folder. | Windows makes "FerryTest-file1 - Copy.txt" itself (Windows' own behaviour). No Ferry window. | |
| **S23** | **Inside itself:** make a folder `Inner` in `FerryTest\Drop1`. Copy the **Drop1** folder (go up one level, select `Drop1`, Ctrl+C), open `Drop1\Inner`, press Ctrl+V. | Windows' own message that you can't copy a folder into itself. No Ferry window and no endless copying. | |
| **S24** | **Folder copy:** copy the whole `Many` folder (select the folder `Many`, Ctrl+C) and paste into `FerryTest\Empty`. | The Ferry window copies the folder with its 300 files and counts them. (This one **is** Ferry's: write down if it is not.) | |

## Part 5: The copy window and the "already there" prompt

Make a file that is already there. In `FerryTest\To`, make sure `FerryTest-file1.txt` and `FerryTest-file2.txt` exist
(copy them from `From` with Ctrl+V if not). Then copy the same two files again from `From` and press Ctrl+V in `To`.

| # | Do this | Expected | Result |
|---|---|---|---|
| **S25** | Look at the prompt. | The window "This file is already there" shows the file name, the one you're copying and the one already there (size and date), **Replace**, **Skip**, **Keep both**, and "Apply to all remaining conflicts". If there is a second waiting, it says "(1 more)". | |
| **S26** | **Double-click Replace.** First open both files in `To` in Notepad, add the word `OLD` to each and save, so you can see which was replaced. Copy the two files again from `From`, press Ctrl+V in `To`. When the prompt for the first file shows, **double-click Replace quickly**. | Only the file shown is replaced. The prompt for the second file **appears and waits for you**: it is not answered by the second click. The second file still says `OLD` until you choose. | |
| **S27** | Same set-up. **Apply to all** ticked, then **Skip**. | Both files are skipped with no more prompts. The window says how many were skipped. | |
| **S28** | Same set-up. Press **Keep both**. | A new file "FerryTest-file1 (2).txt" or similar is made. The old one is untouched. | |
| **S29** | **Keyboard only.** Same set-up. Do not touch the mouse. Use **Tab**, **Shift+Tab**, **Enter** and **Esc** only. | You can move to every button and see which has the focus. Enter on the focused button works. **Esc** in the prompt means Skip (nothing replaced). **Esc** in the copy window while it copies cancels the copy. A finished window closes with Esc. | |
| **S30** | **Light and dark mode.** Settings → Personalization → Colors → Choose your mode: do S25 once in **Light** and once in **Dark**. | Every word is readable, the buttons are clear, nothing is cut off, and the window matches the colour mode. | |
| **S31** | **Scaling.** Settings → System → Display → Scale: do S25 and a normal copy window once at **100 %** and once at **200 %** (sign out and in again if Windows asks; put it back to your usual value afterwards). | Nothing is blurry, cut off or overlapping. Text and buttons stay in proportion. The window stays on screen. | |

## Part 6: Timing and the helper log

| # | Do this | Expected | Result |
|---|---|---|---|
| **S32** | **Key to window.** Copy one file, press Ctrl+V in `To`, count "one-one-thousand". Do this 5 times. Write the feel: instant / about a second / slow. | The window is on screen in about **1 second** or less. | |
| **S33** | **First paste after a fresh start.** Tray → **Exit**, start the helper again (step 4), then immediately copy a file and press Ctrl+V. Do it twice more with a restart in between. | It may be slower than normal (up to about 2 seconds is fine). Write how long it felt. It must still end with the Ferry window, **not** Windows' copy box. | |
| **S34** | **The 5-second limit.** Open the log (step 5) and search for `fall back` or `fell back`. | No lines like `copy window fell back (the copy window did not answer in time)` from any of your tests. If there are, copy them. | |
| **S35** | **Hard drive.** If you have a spinning hard drive: put a copy of the `FerryTest` folder on it (copy it by hand in Explorer with the helper switched off, see S38), switch the helper back on, and do S32 with `From` on that drive. Otherwise write "no hard drive". | About 1 second, and no `fell back` line in the log. Write the time if it was slower. | |
| **S36** | **Idle use.** Leave the helper running for 5 minutes with nothing happening. Open Task Manager (**Ctrl+Shift+Esc**) → **Details** tab → find `Ferry.Helper.exe`. | CPU is **0**. Write down the Memory (private working set) value. (The helper log does not record these numbers, so read them here.) | |

## Part 7: The tray icon and its menu

Right-click the Ferry icon in the tray (system tray, near the clock).

| # | Do this | Expected | Result |
|---|---|---|---|
| **S37** | Look at the menu. | Three items: **Catch Ctrl+V in File Explorer** (ticked), **Start with Windows**, **Exit**. | |
| **S38** | **Catching off.** Untick **Catch Ctrl+V in File Explorer**. Copy a file and press Ctrl+V in `To`. | **Windows** pastes (its own box or an instant copy). No Ferry window. | |
| **S39** | **Catching on again.** Tick it again and repeat. | Ferry's window is back. | |
| **S40** | **Start with Windows.** Tick it. Open the Windows **Settings → Apps → Startup** page. | Ferry (Ferry.Helper) is listed there as On. Then untick it in the Ferry menu and refresh the page: it is gone or off. **Leave it unticked.** | |
| **S41** | **Exit.** Choose **Exit**. Press Ctrl+V in `To`. | The icon is gone. The helper is gone from Task Manager's Details tab. Ctrl+V works as normal Windows again. The last log lines, in order, are `tray: exit`, then `hook timing`, then `helper stopped`. Start the helper again (step 4). | |
| **S42** | **Second copy.** With the helper running, start `artifacts\slice\Ferry.Helper.exe` again. | Nothing new happens: still one icon, one process. | |

## Part 8: Safety and recovery

| # | Do this | Expected | Result |
|---|---|---|---|
| **S43** | **Killing the helper.** Open Task Manager → Details → right-click `Ferry.Helper.exe` → **End task**. Immediately copy a file and press Ctrl+V in `To`. Then type a few letters in Notepad, holding Ctrl and V. | Windows' own paste works **at once**. No key is stuck. Start the helper again afterwards. | |
| **S44** | **Admin refusal.** Right-click the Terminal icon → **Run as administrator**. Try to start `artifacts\slice\Ferry.Helper.exe` from there. | A message: "Ferry is running as administrator. Start it normally, without 'Run as administrator'." No tray icon. Close that window. | |
| **S45** | **Sleep and resume.** Close nothing. Put the PC to sleep (or press **Win+L** and wait one minute to lock it), wake it and sign in. Copy a file and press Ctrl+V in `To`. | Ferry's window appears as before. | |
| **S46** | **Lock screen.** Lock with **Win+L**, sign in, repeat. | Same. | |
| **S47** | **Explorer restart.** Task Manager → **Processes** → **Windows Explorer** → right-click → **Restart**. The taskbar blinks. | The Ferry **tray icon comes back** within a few seconds. Open an Explorer window on `To`, copy a file, press Ctrl+V: Ferry's window. | |
| **S48** | **X in the split second.** Copy `FerryTest-file4.txt`. Open the empty `Empty` folder. Press Ctrl+V and click the **X** of the Ferry window as fast as you can, the moment it appears. Try 5 times; empty `Empty` between tries. | Each try ends one of two ways, and both are fine: the file is copied once (it was too fast to stop), or **nothing** is pasted. **Never** a Windows copy box after you closed it, and never two copies. Write which you got. | |
| **S49** | **Copy something new right after Ctrl+V.** Copy `FerryTest-file1.txt`, press Ctrl+V in `To`, and **at once** (within a second) go to `From` and copy `FerryTest-file5.txt` with Ctrl+C. Try 5 times. | The paste is `file1` (what was copied when you pressed the key) or nothing. **Never** `file5` from that press. Write what you saw. | |
| **S50** | **Holding Ctrl+V.** Copy one file, go to `Empty`, hold **Ctrl+V** down for about 2 seconds. | **One** window, one job. Not a pile of windows. | |
| **S51** | **The notice (if seen).** The text is: "Ferry couldn't paste here. Press Ctrl+V again to use Windows' paste." It shows only when Ferry cannot take the paste **and** Windows' paste cannot run either. Easy tries: S18 (This PC); or copy a file, open a folder, rename that folder from another Explorer window, then press Ctrl+V. Write "not seen" if it never appears: that is fine. | If it appears: it is a small message; pressing **Ctrl+V** once more gives Windows' own paste. | |
| **S52** | **Other copy tools.** Only if **Ultracopier** (or TeraCopy, FastCopy, etc.) is installed: start it, then do S1 and S7 with it running (and then with it closed). | Write who wins the Ctrl+V: Ferry's window, the other tool's, both, or neither. Note whether the file went to the **right tab** (Ultracopier has pasted into the first tab before). Close the other tool afterwards. If none is installed, write "none installed". | |
| **S53** | **Windows' paste still running.** Start a paste that goes to Windows and takes a while: for example copy the whole `Many` folder and paste it into `FerryTest\Archive.zip` (open it like a folder first, as in S20). While Windows' own copy box is still working, open `FerryTest\Empty` in another Explorer window, copy `FerryTest-file1.txt` from `From`, and press **Ctrl+V** in `Empty`. If the zip paste finishes too fast, use more files or try again. | Explorer pastes into `Empty` normally (Windows' own paste). Ferry does not catch the key while Windows' paste is still running, and no Ferry window appears. Ferry catches Ctrl+V again once the zip paste is done. | |
| **S54** | **A copy that finishes with problems (if seen).** Make one copy fail on purpose, with dummy files only. In `FerryTest\To` make sure `FerryTest-file1.txt` exists. In a PowerShell window run `$f = [IO.File]::Open("$env:USERPROFILE\Desktop\FerryTest\To\FerryTest-file1.txt", 'Open', 'ReadWrite', 'None')` (this keeps the file open and locked; adjust the path if your Desktop is elsewhere). Then copy `FerryTest-file1.txt` and `FerryTest-file2.txt` from `From`, press Ctrl+V in `To`, and choose **Replace** (tick "Apply to all remaining conflicts"). When the window finishes, run `$f.Close()` in PowerShell to release the file. If Windows lets the replace work anyway, or no failure shows up, write "not seen". | The window finishes with problems and says the files are listed below. The list shows each failed file as "name: reason" in plain words, up to 100 lines and then "and N more". Nothing about the log folder. The other file is copied. The helper log has no file names. | |
| **S55** | **Light, dark and 200 % for the problems list.** With a problems list on screen (as in S54; if you could not cause one, write "not seen"), repeat once in **Light** and once in **Dark**, and once at **100 %** and once at **200 %** scaling (as in S30 and S31). | The list is readable in both modes, long lines wrap or scroll and are not cut off, the list scrolls when it is long, and nothing overlaps the buttons. | |

## Part 9: End: read the log

1. Tray → **Exit** (this writes the last `hook timing` line). Leave the log open.
2. Copy these lines from `%LOCALAPPDATA%\EveryApp\Ferry\logs\helper-<today>.log` (they hold no file names):
   - every line starting with `hook timing:` (callback count, average and max in microseconds). Targets: **max under
     1000 us (1 ms)** and **average under 100 us (0.1 ms)**;
   - ten `paste:` lines (the slowest and a few normal ones);
   - every line with `fall back` / `fell back`, `queue full`, `watchdog`, or the word `ERR`.

## What to send back

Copy this block, fill it in, and send it. Anything not run: `skipped`.

```
S1 pass   S2 pass   S3 pass   S4 pass
S5 pass   S6 pass   S7 pass   S8 pass   S9 pass   S10 pass
S11 pass  S12 pass  S13 pass  S14 pass  S15 pass  S16 pass  S17 pass
S18 pass  S19 pass  S20 pass  S21 pass  S22 pass  S23 pass  S24 pass
S25 pass  S26 pass  S27 pass  S28 pass  S29 pass  S30 pass  S31 pass
S32 key-to-window: ___ s     S33 first paste: ___ s     S34 fall-backs: none / yes
S35 hard drive: ___          S36 idle CPU ___ %, memory ___ MB
S37 pass  S38 pass  S39 pass  S40 pass  S41 pass  S42 pass
S43 pass  S44 pass  S45 pass  S46 pass  S47 pass  S48 pass  S49 pass
S50 pass  S51 seen / not seen   S52 result or none installed
S53 pass  S54 pass / not seen   S55 pass / not seen
Hook timing lines: (paste them)
Paste lines and fall-back lines: (paste them)
Anything odd: ___
```

Remove the test files when done: `powershell -ExecutionPolicy Bypass -File spikes\explorer-interception\make-test-files.ps1 -Remove`.
