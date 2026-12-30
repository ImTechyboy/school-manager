# Stage 1 gate: real-PC checks for Waver (TASK-051)

Build for all Stage 1 checks: the candidate of DEC-113 (main 2012b7e, CI run 51999946778, artifacts `setup-file` and `test-school`, kept until 2 Jan 2027; for the large set use the newer `test-school` of run 52089863221, see TEST-203). One small Stage 1 fix came later: TASK-092 (the key file rename is tried again, BUG-661, PR 204). It adds only more tries and has its own test, so it does not need a new candidate for these checks. The files are kept only until 2 Jan 2027 (3 Jan for the large set). The open small P3 bugs (DEC-108) do not change these checks. If a Stage 1 bug is fixed later, a new candidate is recorded and only the affected check is repeated.

Already passed, leave out: TEST-130, 131, 197 (Windows 11 on 26 Dec, Issue 76; Windows 10 on 27 Dec), and TEST-192 and TEST-216 on Windows 10 (DEC-116). TEST-125 passed on Windows 10 with a stick pulled during the copy (see below). **TEST-214 passed (Waver, 27 Dec: the key for their own school unlocked the app and the name-change warning was seen). TEST-232 passed on Windows 11 on 27 Dec for the login, lock, reset code and second-user steps, and the log searches for the printed passwords and the reset code found nothing; the log searches for the PIN and the Recovery Key passed on 29 Dec (a PowerShell search of the logs folders, with and without dashes and spaces: Windows 11 1 log file, Windows 10 3 log files, found 0 times each), so TEST-232 is complete. TEST-126 and TEST-217 passed on Windows 10 on 29 Dec (see their rows below; do not repeat them). TEST-025 and TEST-026 passed on Windows 11 and Windows 10 on 29 Dec, and TEST-020 passed on Windows 11 on 29 Dec (the width was measured; the small Hindi text on the 80 mm sample can be read, by Waver's word); see `docs/stage0/README.md`. TEST-203 passed on Windows 11 on 29 Dec (see its section below; do not repeat it). TEST-134 passed on 29 Dec (see its section below; do not repeat it). TEST-221 passed on Windows 10 on 28 Dec** (Waver, with the Windows clock moved forward, photos and videos seen by the Coordinator): with a file named `backups` in place of the folder (clock 30 Dec, 9:03 AM) the app closed by itself and the next start showed the red message on Home; with the backup possible (clock 30 Dec, 2:04 AM) "Making today's backup. Please wait." showed for about half a second, the app closed, and the Backup page listed one new Daily. Also seen: after the clock was set back the app warned that the Windows time may be wrong, and a Daily made at a time earlier than the last one was accepted. Also seen (by design, `Retention.cs`): a second Daily on the same calendar date replaces the first.

## Set-up (once)
- Windows 10 22H2 PC (the real one, 1366x768) with the candidate `setup-file` installed. School name "School Manager Test School" with the test licence key from DEC-89.
- A second ordinary Windows user on that PC.
- A USB stick. A second PC (the Windows 11 PC) for restore checks.
- `test-school` artifact (TestSchool.exe makes a made-up school with users who can log in) for TEST-232 and TEST-221.

## Group A: Windows 10 PC, installed app
| Test | Checks | Steps | Pass |
|---|---|---|---|
| TEST-221 | Closing when a backup is due | Close the app when today's backup is due. Repeat with a file named `backups` in place of the backup folder (see below) | Message "please wait", one backup made, app closes. Second time it still closes, next start shows the red message |
| TEST-232 | Login on a real PC (8 steps of the Handoff Report of PR 27) | Use a made-up school from TestSchool.exe: first login, start switches, PC with no school, idle lock, another Windows user, reset code with printing, search the logs | Each step as the report says. No password, PIN or code in the logs |

## Group B: USB stick and two PCs
| Test | Checks | Steps | Pass |
|---|---|---|---|
| TEST-125 | Backup to USB, pulled out halfway | Back up to the USB stick, pull it out halfway | A plain message, and no broken file is listed. Passed on Windows 10 on 27 Dec (stick pulled during the copy, working files left on the stick, DEC-117) |
| TEST-126 | Restore across PCs | Restore a backup made on the Windows 11 PC onto the Windows 10 PC | It opens with the Recovery Key. **Passed on Windows 10 on 29 Dec** (Waver): a backup made on the Windows 11 PC, after a new Recovery Key was made there (Backup, New Recovery Key, Use this key), was restored on the Windows 10 PC with that key. Settings, School then showed the Windows 11 test school's name and address, and the Windows 11 principal was logged in. A wrong key gave the warning, nothing changed. (The first try failed: an older stick file and a key that was not in use; the code was checked and shows no fault. Use the newest file, and wait for "The new Recovery Key is in use" before copying to USB.) |
| TEST-217 | Restore before login | On a PC with no data, then one with a damaged `school.db` (rename or corrupt a copy), restore with the Recovery Key. On a PC with healthy data look for it | Both work, the damaged file is kept. With healthy data restore is not offered. **Passed on Windows 10 on 29 Dec** (Waver): with no data the setup window's "Restore a backup" restored the school; with a damaged `school.db` (7 bytes) the app said "The data file looks damaged. Please restore a backup. The damaged file will be kept.", the restore worked and the damaged file was kept in a new `data\damaged-<date>-<time>` folder; with healthy data the login page showed only Username, Password, Log In, Forgot password? and Try Practice mode, no restore button |
| TEST-219 | A failed restore | Make a restore fail (see the test line in TEST_PLAN.md; QA can give the exact trick), then allow it and start again | Right message, app closes with nothing more saved. After the start the earlier data is whole. **By the Product Owner's choice of 30 Dec (DEC-148) the automatic check counts and no hand test is done.** |

## Group C: Stage 0 leftovers (the Stage 0 test app: the Product Owner's Windows 10 PC already holds the folder `SchoolManagerStage0`, last changed on 25 Dec; copy that folder to the other PC by USB. It is not a CI download)
| Test | Checks | Pass |
|---|---|---|
| TEST-020 | Print the 80mm sample at true size on A4, measure with a ruler | 72 mm wide, small Hindi readable. **Passed on Windows 11 on 29 Dec: the width was measured and the small Hindi text on the 80 mm sample can be read (Waver's word)** (HP LaserJet 1005, Stage 0 app with the print fix of TASK-091): about 71 mm at screen scale 125% and at 100% (before the fix 89 mm), 150% by Waver's word only (no photo or measurement); the Hindi A4 receipt was complete, both copies, about 187 of 190 mm |
| TEST-023 | Force-stop the virtual machine 3 times during "Keep saving", note the last receipt number, press "Check after restart" | Good data each time, no half receipt, at least as many receipts as noted. **Passed on 30 Dec in a Windows 11 virtual machine on the Mac (DEC-144):** first run 3 good stops and one FAILED line from a mistyped number (7800 typed, 7434 found, the Product Owner says 7200 was meant), then started again and 3 of 3 good stops (1272, 2390 and 3179 receipts, all whole) |
| TEST-025 | Run every check on the Windows 11 PC with the HP LaserJet 1005 | All pass. **Passed on Windows 11 on 29 Dec:** speed (search 5 ms, unpaid list 600 ms, save 14 ms, memory 132 MB), 20 starts (slowest 1.0 s), locked database, 50 of 50 sudden stops, DPAPI, Light and Dark at 125%, High Contrast, minimise, maximise and close, Hindi PDF in Edge and Chrome, Collect Fee sample at 100% and 125%, and the Tab order retest (UPI reaches Reference, Cash greyed) |
| TEST-026 | Open the key test made on one PC on the other, with the Recovery Key | It opens. **Passed on 29 Dec** (copy made on the Windows 11 PC opened on the Windows 10 PC with the Recovery Key) |

---

# Step by step: TEST-221 and TEST-232 (checked against the code at 2012b7e)

## TEST-221: closing the app when a backup is due

**When a backup counts as due when you close.** The daily backup time is 13:00 (the Backup page shows "Next backup 1:00 PM"). When you close the app, a backup is due if there is no DAILY backup made on today's date, or the last one is older than the latest 13:00 that has passed. A backup made with **Back up now** counts as today's backup (so after pressing it, closing makes no new one); a copy made with **Copy to USB** does not. **Do not press Back up now before this check.** On the Windows 10 PC a DAILY backup was made at 10:45 on 27 Dec, so closing on that day is not due and shows nothing.

The app also makes a due backup by itself a few seconds after login and then every 3 minutes. That is why the check needs the right day: the backup must not already have been made when you open the app.

**The easy way (two mornings):**
1. Day 1. Keep the app open until after 1:05 PM (the Backup page shows a new "Last backup" at about 1:00 PM). Then close it, which makes no closing backup because today's is done.
2. Day 2, before 1:00 PM (any hour in the morning). Start the app and log in. Go to the **Backup** page and check that "Last backup" still shows yesterday. If it already shows today, the app made it by itself, and this check can only be done on another morning. If it shows yesterday, close the app by clicking the **X** at the top right.
3. **Expect the first time:** a message over the page, "Making today's backup. Please wait.", then the program closes by itself. Start the app again and look at the Backup page: there is one new DAILY file made at the closing time in `C:\ProgramData\SchoolManager\backups`.

**The second try (backup cannot be written). It can be done the same morning if it goes first, and nothing is pressed in between: close with the file in place (no backup is made, today stays due), put the folder back, start the app (nothing is made before 1:00 PM), close it (the backup is made). Otherwise use another day with the same start (the app open before 1:00 PM and yesterday's last DAILY backup made after 1:00 PM):**
Do not just rename the folder: the program then makes a new `backups` folder by itself and the backup works (BUG-358). Put a **file** with the name `backups` in its place instead.
1. Close the app. Open Command Prompt (Windows key, type `cmd`, Enter) and run these three lines:
```
cd /d C:\ProgramData\SchoolManager
ren backups backups-away
echo x > backups
```
(If the school chose another backup folder in setup, the Backup page shows it. Use that path instead.)
2. Start the app again, log in, then click the **X** to close.
3. **Expect:** the program still closes, even though no backup could be made. It may show "Making today's backup. Please wait." for a moment first.
4. Start the app and log in. **Expect:** on the Home page a red message "The backup could not be saved. Check that the disk is connected, has free space and is not read-only, then try again."
5. Close the app. **Put the folder back** in Command Prompt:
```
cd /d C:\ProgramData\SchoolManager
del backups
ren backups-away backups
```
Start the app again. The red message goes away after the next backup works.

**Pass:** the first close made a backup and closed. The second close closed anyway, and the next start showed the red message. Write down which day you did each part.

If the "due" morning is not easy to get, tell the Planner. The same check can be done with a Windows clock set to the next morning before 1:00 PM (turn off "Set the time automatically" in Windows Settings, set the date forward by one day and the time to 9:00 AM, after the app has made a DAILY backup that afternoon). Then set the time back automatically. This changes the PC's clock, so do it only on a test PC.

## TEST-232: the login on a real PC (8 steps of PR 27; the list below is numbered 1 to 9, and "Step N" is the PR's own number)

**Where.** `TestSchool.exe` (artifact `test-school`) makes a made-up school in `C:\ProgramData\SchoolManager` and **refuses if that folder already holds data or a key**. So it cannot be used on the Windows 10 PC as it is, without moving the installed test school out of the way. Best choice: do TEST-232 on the **Windows 11 PC**, or any PC with no School Manager data. If it is the Windows 10 PC: close the app, open `C:\ProgramData\SchoolManager` as administrator, rename the whole `SchoolManager` folder to `SchoolManager-keep`, then **run the setup file again** (SchoolManagerSetup.exe, as administrator, defaults, and on the last page take away the tick from "Open School Manager now"), because only the setup program gives every Windows user the right to change files in the new `SchoolManager` folder (BUG-360), and only then run TestSchool.exe. When all steps are done, delete the new `SchoolManager` folder and rename `SchoolManager-keep` back.

**Before the steps.** Install the `setup-file` (SchoolManagerSetup.exe, as administrator, defaults) on the PC. **On the last page of the setup take away the tick from "Open School Manager now"**, which is ticked by default. Download `TestSchool.exe` from the `test-school` artifact, but do not run it yet.

1. **Do not start School Manager before TestSchool.exe.** Starting it on a PC with no school opens the Setup wizard (licence key first), which is the first start of every school and was seen on every install. Step 3 of PR 27 ("a PC with no school says so") was replaced by the wizard in TASK-023, so it needs nothing more. Closing the wizard half-way may leave data behind, and then TestSchool.exe refuses to run.
2. Run `TestSchool.exe` by double-click. Press Enter for the small school. It prints a username and password for each role, the backup password, the Recovery Key and the password reset code. Write them on paper or take a photo. Press Enter to close.
2b. **The small school has no licence key,** so saving any setting (for example the lock time) says "This needs a valid licence key..." (RULE-16). Enter the test key first: Settings, Licence, School name `School Manager Test School`, the test licence key from DEC-89, Save. There is no name warning here: the Licence page enters a name and its key together. The name warning is on the School page (see TEST-214). After the key is saved, saving works.
3. **Step 1, the whole start.** Start School Manager. Log in as `principal` with its printed password. **Expect:** the Home page. Close the app, start it, and log in as `admin` (printed password). **Expect:** it asks you to choose your own password and a PIN ("Choose your own password and PIN"), then "Save and continue". Close and start again, then log in with the new password. **Pass:** each login works and shows the right Home.
4. **Step 2, start switches.** `--role Principal` and `--fail-page Students` were removed from the program (the PR says so). **Pass:** you cannot start the app as a role by a switch. Open Command Prompt in `C:\Program Files\SchoolManager` and run `SchoolManager.Desktop.exe --role Principal`. **Expect:** only the login card shows, never a page.
5. **Step 4, the idle lock.** Log in as `principal`. Do nothing in the app for 10 minutes (Settings, Security, "Lock the screen after (minutes, 1 to 60)", 10 by default; only the principal can change it, so set it to 1 to save time and save). **Expect:** the lock screen with PIN dots. Enter the PIN printed for `principal` (the first one). **Expect:** the page you had comes back with anything unsaved. Try again with a file or print dialog open (for example, Back up, then **Copy to USB** without a stick). The app may lock behind it, which is known.
6. **Step 5, "Log in as someone else".** Start typing something in a form (for example, the start of a new address in **Settings, School**; do not press Save), lock the screen with the **Lock / Out** button in the side menu, and choose **Log in as someone else**. **Expect:** a warning about unsaved work.
7. **Step 6, forgot password.** On the login card choose **Forgot password?** (the quiet button below **Log in**). Type the printed reset code, choose a new password, then print the new code with **Print** to your printer or "Microsoft Print to PDF". **Expect:** a new code page, and it asks "Leave without printing?" if you try to leave first. If the print fails, the page says "The page could not be printed. Check the printer, then try again."
8. **Step 7, "Unlock this PC".** First close School Manager for the first user (otherwise the second user only sees the message of TEST-216). Sign in to a **second Windows user** on the same PC and start School Manager. **Expect:** the same card with one box, "Backup password or Recovery Key" and **Unlock** (this Windows user has no key copy). Type the printed backup password. **Expect:** the login card. A wrong answer says "That password or Recovery Key..." and does not unlock.
9. **Step 8, no secrets in the logs.** Open `C:\ProgramData\SchoolManager\logs` and search all files (File Explorer search or Notepad Find) for each printed password, the PIN, the reset code and the Recovery Key. **Pass:** none of them is found anywhere in the logs (or in the problem report, Settings, "Check history").

**Pass for TEST-232:** every step does what it says and nothing is found in number 9 (the PR's step 8). Report any step that fails with a photo.

> Checked in the code at 2012b7e: the exe name is `SchoolManager.Desktop.exe`; **Forgot password?** is the quiet button under Log in; the idle setting is Settings, Security. Still unchecked on a real PC: the exact first-login words, and whether a half-closed wizard leaves data (so do not start the app before TestSchool.exe).

---

# Step by step: USB tests TEST-125 and TEST-126 (checked against the code at 2012b7e)

Needs: the Windows 10 PC with the installed test school, one USB stick (any size over 100 MB; it can hold other files), and for TEST-126 the Windows 11 PC with School Manager and a school made with the same test licence key. Log in as the principal on both. Everything in this part uses the **Backup** page (side menu, Backup).

## TEST-125: Copy to USB, and pull it out halfway
**What it checks:** if the stick is pulled out while copying, the app says so in plain words, and no half-written backup appears in the list.

First, a good copy (so you know what a good one looks like):
1. Plug the USB stick into the Windows 10 PC. In the app go to **Backup** and click **Copy to USB**.
2. A small window "Copy to USB" lists the stick, for example "USB drive (E:), 14 GB free". If it says "No USB drive was found. Plug one in, then press Look again.", press **Look again**. Choose the stick and press **Copy**.
3. **Expect:** while copying "Copying to USB. Please wait, and do not take the USB drive out.", then "The backup was copied to USB drive (E:). Eject it in Windows before you take it out." "Last USB copy" shows the new time.
4. Open the stick in File Explorer. **Expect:** a folder `School Manager backups` with one file `SchoolManager-<date>-<time>-USB.smbackup`. Eject the stick properly (right-click, Eject) and plug it back in.

Then the real check (pull it out):
5. **Warning:** pulling a stick out is rough on the stick. Use a stick without important files. Do it only once.
6. Click **Copy to USB** again and choose the stick. A small test school is copied in about a second, which is too fast to pull a stick out halfway. So, **pull the stick out at once after you press Copy**, or, easier, **pull the stick out while the Copy to USB window is still open and before you press Copy**, then press **Copy**. (If you need a longer copy, QA can tell you how to use the large test school. Ask the Planner.)
7. **Expect:** a plain message on the Backup page, in red or normal text: "The backup could not be saved. Check that the disk is connected, has free space and is not read-only, then try again." The app does not crash and does not close.
8. Look at the list "Backups on this PC" and plug the stick back in, then click **Copy to USB** and press **Look again**. **Expect:** the list shows no broken or tiny file, and the stick (File Explorer, `School Manager backups`) holds only the first good file plus, if the copy finished, a second whole file. Files whose names start with `.backup-` (a `.db` and a `.tmp`) may be left on the stick: they are not backups, and the program removes them at the first copy to this stick made **more than 24 hours** later. Only a small file whose name ends with `-USB.smbackup` is a failure: write down its name and size.
9. Copy to USB once more, to be sure it still works after the pull.

**Pass:** the message in step 7, no broken file in the list or on the stick, and the copy works again in step 9.
**Report:** a photo of the message and of the Backups list, and what you saw on the stick.

## TEST-126: restore a Windows 11 backup on the Windows 10 PC
**What it checks:** a backup made on one PC opens on another PC with the Recovery Key.

On the Windows 11 PC (with the small TestSchool school, which has no school year and so no students can be added): put a marker in place of the student: **Settings, School**, set the **Address** to `Windows Eleven Test`, Save (enter the test key first, see TEST-232). Write down the printed **Recovery Key** from TestSchool.exe. The marker is a field of the school's own data, so after the restore it must show in Settings, School on the Windows 10 PC, together with the Windows 11 logins.
1. Go to **Backup**, plug in the stick, **Copy to USB**, wait for "The backup was copied to ...", then eject the stick in Windows.

On the Windows 10 PC:
3. Plug the stick in. Log in as the principal. Go to **Backup** and click **Restore** (the principal only).
4. Click **Choose file**, open `School Manager backups` on the stick and pick the `...-USB.smbackup` file.
5. In the box enter the **Recovery Key** of the Windows 11 school (not the Windows 10 password). Click **Check backup**.
6. **Expect:** the page shows the school name and "Backup made". Because the school name is the same test name, there is no warning. (If the names differed, it says: "This backup has another school's name. Restoring it replaces the data of the school on this PC.")
7. Type **RESTORE** and click **Restore this backup**. **Expect:** "Restoring the backup. Please wait, and do not switch off the PC.", then "The backup was restored. School Manager will now start again." and press **Start again**.
8. The app starts and may ask you to log in with the logins of the Windows 11 school. Log in and open Settings, School. **Expect:** Settings, School shows the Address `Windows Eleven Test` (the marker), and the Windows 11 logins work. The Windows 10 data from before is saved as a PRE_RESTORE backup (Backup page list), not lost.
9. **Also try the wrong key:** repeat steps 3 to 5 with a wrong key. **Expect:** a plain message such as "That password or Recovery Key..." and nothing changes.

**Pass:** the restore works with the Recovery Key, the marker from the other PC is there, and a wrong key changes nothing.
**Report:** a photo of the check page (step 6) and of Settings, School with the Address.
**Caution:** this replaces the data on the Windows 10 PC. It is saved first as a PRE_RESTORE backup. If you want to get the earlier test school back, restore that PRE_RESTORE file with the Windows 10 backup password.

---

# Step by step: TEST-203, TEST-214, TEST-134, and the order of the tests

## Order that avoids trouble (important)
1. **Windows 10 PC: TEST-221 first** (tomorrow morning, see above). Its "due" rules depend on the backup records in that PC's data, and TEST-126 replaces that data with the backup from the other PC (its backup records come with it), so the backup times would change.
2. **Windows 10 PC: TEST-125 and TEST-126 after TEST-221.** TEST-125 (USB pulled out) can be done any time, as it changes nothing in the data. TEST-126 last on that PC, because it replaces the data. Restore the PRE_RESTORE backup afterwards if the Windows 10 test school is wanted back.
3. **Windows 11 PC, in this order:** (a) TEST-025 (Stage 0 app, no school needed), (b) TEST-232 with a made-up school from `TestSchool.exe` (small school), then that same made-up school is what TEST-126 uses: do its **Copy to USB** and note the printed **Recovery Key** (TestSchool.exe prints it) before starting TEST-203. Once the test key is entered (step 2b of TEST-232), the small school is called "School Manager Test School", like the school on the Windows 10 PC, so step 6 of TEST-126 shows **no** name warning. Do the Copy to USB only after step 2b. (c) **Then TEST-203**: TestSchool.exe refuses to run when data exists, so first remove the small school: uninstall School Manager and tick the box that deletes the data, type DELETE, then install again (or close the app, rename `C:\ProgramData\SchoolManager` to `SchoolManager-small`, and run the setup file again as in TEST-232). On the last page of the setup take away the tick from "Open School Manager now". Then make the large set.
4. TEST-214 last, on any PC that has the app (the Windows 11 PC after TEST-203 is best, because its school can be thrown away).

## TEST-203: speed and memory with the large set (Windows 11 PC)
**Checks:** the app starts in 5 seconds or less and does not grow past 350 MB, with a school of thousands of students.
1. The PC must have School Manager installed and **no school data**. If the PC holds a school (the small one, or the old large one made with the earlier `TestSchool.exe`), remove it first: uninstall School Manager and tick the box that deletes the data, type DELETE, then install again (or close the app, rename `C:\ProgramData\SchoolManager` to `SchoolManager-old` and run the setup file again). On the last page of the setup take away the tick from "Open School Manager now". `TestSchool.exe` refuses to run while any data is there.
2. Download `TestSchool.exe` from the artifact `test-school` of **run 52089863221** (artifact 17968684135; **not** run 52082986738, whose file makes a school that the installed app refuses) (commit 631b60e, started by hand on its own branch so that it is not merged with newer main: the Stage 1 candidate plus the fix that lets the large set finish its setup, QA-checked in PR 118; artifact kept until 3 Jan 2027). **Do not use the `test-school` file of run 51999946778 for the large set:** after the principal's login it opens the Setup wizard. Then double-click it. It asks: type **L** and press Enter for the large set. **It takes 15 minutes or more. Do not close it.** At the end it prints the logins and the codes. Write down the principal's username and password and the PIN. Press Enter to close.
3. Close School Manager if it is open. Have a phone stopwatch ready.
3b. **The large set has no licence key either** (RULE-16), so "collect one fee" in step 5 would say "This needs a valid licence key." First, as the principal: Settings, Licence, School name `School Manager Test School`, the test licence key from DEC-89, Save. Do this before step 4.
4. **Start time, 5 times:** start the stopwatch the moment you double-click the School Manager shortcut, and stop it when the **login card** (Username, Password) is on screen. Write the time. Log in, close the app, and repeat. You need 5 times. **Pass:** the slowest is **5.0 seconds or less.** **Already done on 27 December (all under 5 seconds). Skip this step unless the Planner asks for it again.**
5. **Memory:** log in as the principal. Open Task Manager (Ctrl+Shift+Esc), tab **Details**, find the School Manager program (`SchoolManager.Desktop.exe`), and add the column **Memory (private working set)** (right-click a heading, Select columns). Work in the app for **15 minutes**: open Students and scroll the list, search for a name, open five profiles, open Fees and Reports, open Daily book, collect one fee. Look at the memory number every few minutes and write down the largest. **Pass:** never above **350 MB**.
6. Report the five times, the largest memory, the PC (name, memory in GB, disk type) and a photo of Task Manager.

**Result, 29 Dec (Waver, Windows 11 laptop, 24 GB memory, NVMe disk): PASSED.** The five start times were done on 27 Dec (all under 5 seconds). The new large set (database 141.6 MB) opened at Home after the login, so the Setup problem did not come back. The private working set of `SchoolManager.Desktop` was measured every 10 seconds for 16 minutes (97 of 97 readings, the same process throughout): first 81.0 MB, highest 132.1 MB, last 119.8 MB, limit 350 MB. Waver confirmed that during the recording the Students list was scrolled, a name was searched, about five profiles were opened, and Fees, Reports and the Daily book were opened, and a fee receipt was printed. Limits of the result: the app had been open for about 13 minutes before the recording began (the opening and the login are not in the memory figures), and a 24 GB laptop does not show how a small school PC behaves.

## TEST-214: a licence key for your own school
**Checks:** the key you make with your private key unlocks the app, and the app warns before the school name is changed.
**Needs:** your private key file (from a USB stick), the licence maker window (`LicenceMakerWindow.exe`, the CI artifact `licence-maker`, link from the Planner; the Planner also gives the zip's size and SHA-256: after downloading, run `Get-FileHash` on it in PowerShell and compare, and extract to `C:\LicenceMaker`), and a PC with School Manager installed. Use a PC whose school you can throw away. Do **not** use the "Create a new key pair" part: it would make every earlier licence key stop working.
1. Double-click `LicenceMakerWindow.exe` (if Windows says "Windows protected your PC", click **More info**, then **Run anyway**). Part **1. Private key file**: press **Browse...** and choose your private key file on the USB stick. Part **2. School name**: type the name of your school exactly (for the test, use `My Own School`). Press Enter or the button **Make licence key**. **Expect:** "Licence key made." and a long key appears in part **3. Licence key**. Press **Copy** and paste it into Notepad: only the key must be pasted. **Do not post or send the key or the file.**
   Extra checks of the window (QA asks for them once): change one letter of the school name: the key and the message disappear. Make the key again, then choose a **different** file: the key disappears. (Choosing the same file again does not clear it, which is a known small gap, BUG-313.) Then choose your own file again before going on. The window shows everything at 125% scaling (the scroll bar reaches the rest). Close and open it again: the path of the key file is still there.
2. In School Manager, as the principal, open **Settings**, **Licence**. Type the **School name** exactly as in step 1 and paste the **Licence key**. Save. (To use the key for your own real school instead, repeat step 1 with its real name.)
3. **Expect:** "✓ The licence key for Your School Name is entered and works."
4. Now go to **Settings, School** (not Licence) and change one letter of the **School name** (for example, add an `s`), then Save. **Expect:** a question "Change the school's name?" with the text "The licence key was made for the old school name. With the new name it will not work until you get a new key." and two buttons **Change name** and **Keep the old name**. Press **Keep the old name**. (The warning appears only when the school has a working key that the new name would break. On a school with no working key it does not appear, by design.)
5. **Pass:** the key unlocked the app, and the School page warned before the name was changed. Report with a photo of the Licence page. 

## TEST-134: a person who has never used the app collects a fee in 15 minutes
**Checks:** that a new clerk can learn to collect a fee without help.
**Needs:** a PC with the app and either **Practice mode** (nothing to set up), or the **large set** from TestSchool.exe right after TEST-203 on the same PC (after the test key is entered, see TEST-203 step 3b). The small school has no school year, classes, fees or students, so nobody can pay in it. **Before the person comes**, log in once as the **accountant** (the principal may also collect fees, an admission clerk may not, ARCHITECTURE.md section 8) and choose its new password and PIN, so that the 15 minutes do not include that. Also needed: a person who has never seen the app (a clerk, a relative), a phone timer, and the printed user manual (or the on-screen words only).
1. Log in for them as the **accountant** (already changed, see Needs), then step away. Do not explain the screens.
2. Say only: "Please collect this month's fee from the student named ____ ." (pick a student in the list), and start the 15 minute timer.
3. Do not touch the keyboard or mouse. If they ask what to press, say "Please try, the screen tells you", and write down every question they asked.
4. **Pass:** the fee is collected and a receipt is shown or printed within **15 minutes**, with no help. Report the time, the questions they asked, and where they got stuck.

**Result, 29 Dec (Waver; the person was a relative who saw School Manager for the first time): PASSED in 4 minutes 4 seconds** (limit 15 minutes; a stopwatch photo was seen). She asked questions and got no help; which questions, whether a receipt was shown or printed at the end, and whether it was Practice mode or the large set were **not recorded** (asked of the Product Owner; to be added). Two small differences from the steps above: she was told only that a parent was paying Rs 1000 (not which student), and the student was picked at random. The first student had only Rs 300 due, so Save stayed grey for Rs 1000 and the red message under the amount explained why (by the code: "₹1,000 is more than the ₹300 that can be paid now."); she then chose another student and collected the fee. No ticket is needed for the grey button (the screen says why).

# Step by step: the Stage 0 test app (TEST-025, TEST-020, TEST-026, TEST-023)

The Stage 0 test app is a small program with made-up data. You already have it in the folder `SchoolManagerStage0` (Windows 10 PC). Copy that whole folder to a USB stick and then to the Windows 11 PC (any folder, for example the Desktop). Nothing needs to be installed. Its rows are in a list; every row has a **Run** button (automatic rows) or Yes / No / Not tested buttons (rows you judge). Results are kept when you close the app. Do not type names in the notes.

**Start it:** open the folder, double-click `SchoolManager.Stage0.exe`. If Windows says "Windows protected your PC", click **More info**, then **Run anyway**. On the Windows 11 PC the box **"This PC is the virtual machine"** at the top must be **not ticked**.

## TEST-025: every check on the Windows 11 PC (do this first), with the HP LaserJet 1005
**Needs:** the Windows 11 PC, the HP LaserJet 1005 connected and switched on, A4 paper in it, a ruler.
1. First, Windows Settings, Bluetooth & devices, Printers & scanners, choose the HP LaserJet 1005, **Print a test page**. **Expect:** it prints. If not, stop and tell me.
2. Start the Stage 0 app (see above). Choose the HP LaserJet 1005 in the **Printer** box at the top.
3. **Speed first:** press **Run** on the last row, **Speed**. It fills a large made-up school and takes several minutes. Do not touch the PC. If you already pressed another row, close the app, open it again and run Speed first. Report the time and memory numbers it shows if it shows them.
4. Then go down the list from the top, one row at a time. Wait until a row finishes before the next. **Automatic rows (Run):** "Starts and closes cleanly 20 times" (small windows open and close by themselves), "Locked database saves, reads and refuses a wrong key", "Locked database survives 50 sudden stops during a save" (a few minutes), "Windows protects the key and gives it back (DPAPI)". **Expect:** each ends with a pass. Any fail: take a photo.
5. "Recovery Key opens a copy on the other PC" and "Force-stop the virtual machine 3 times" are NOT done now (see TEST-026 and TEST-023). Leave them.
6. **Looks rows** (each: do what the row says, then press Yes, No or Not tested): "Collect Fee sample, Light" and "Dark" (open the sample; press Dark at the top), "at 100%" and "at 125%" (Windows Settings, System, Display, Scale; **close the app and open it again after changing the scale**; end at 125% or the PC's normal setting afterwards), "High Contrast" (press Left Alt + Left Shift + Print Screen, look at the sample, press the same keys to switch it off), "Tab order" (press Tab again and again: Student, Amount received, Fill, Paid by, Reference, Also pay January, Change split, Save and print), "Minimise, maximise and close", and "Maximise on the second screen" (this row is shown only when a second screen is connected; with one screen it is not in the list and needs no answer).
7. **Print rows:** "Hindi A4 receipt on the HP LaserJet 1005": press **Print**. **Pass:** the page is complete, at true size, with correct Hindi (no boxes or broken letters). "A4 receipt saved as a PDF": press **Save PDF**, open the file in **two** programs (for example Edge and Chrome). **Pass:** the Hindi looks the same and right in both.
8. **"80mm sample at true size on A4"** is TEST-020, below.
9. At the end press **Show report**. It opens a folder with `stage0-report-windows-11.txt`. Do not post the file here if it holds anything personal (it holds only the Windows version, memory, processor, screen scaling, printer driver name and results). Tell me which rows were No or failed.
**Pass for TEST-025:** every row passes except the two that are done in other tests (the Recovery Key row, TEST-026, and the force-stop row, TEST-023, which may show no answer yet) and the second-screen row when there is only one screen. The HP LaserJet 1005 rows must pass. Report the speed figure.

## TEST-020: the 80mm sample printed at true size on A4 (any PC with the printer, do it on the Windows 11 PC)
1. In the Stage 0 app, **first** choose the HP LaserJet 1005 in the **Printer** box at the top. **Then**, on the row **80mm sample at true size on A4**, press **Print 80mm**. It prints at once to that printer (no print window opens), on **A4 paper**, at true size.
2. Take a **ruler**. Measure the width of the printed receipt (the black and white strip) from its left edge to its right edge, in millimetres.
3. **Pass:** the width is **72 mm** (a little less or more than 1 mm is fine), and the **small Hindi text can be read** without a magnifying glass. Press **Yes**. If not 72 mm or unreadable, press **No** and write the measured width in the note.
4. Report: the width you measured, and a photo of the page with the ruler on it.

## TEST-026: the Recovery Key test between two PCs (needs both PCs and one USB stick; do it after TEST-025)
1. On the **first PC** (Windows 11), press **Save key test** (row "Recovery Key opens a copy on the other PC"), choose the **USB stick**. A **code** appears. **Write it on paper** (it is saved nowhere). Do not post the code anywhere.
2. Take the stick to the **second PC** (Windows 10). Start the Stage 0 app there, type the code in the box, press **Open key test**, and choose the same USB stick.
3. **Pass:** the result on the second PC says it opened. Report: the result text and a photo of the result without the code in it.

## TEST-023: force-stopping three times during "Keep saving" (never on a PC with school data, DEC-143)
**This test is done in a virtual machine, never on a real PC that holds school data** (a hard power-off three times can lose unsaved work and can, rarely, damage files or Windows). Use UTM on the Mac: on an Intel Mac, Windows 10 22H2 x64 or Windows 11 x64 (Virtualize); on an Apple-chip Mac, Windows 11 ARM64 (it runs the x64 Stage 0 app by emulation; Windows 10 ARM cannot). A virtual machine on a Windows PC (VirtualBox, with "Use host I/O cache" switched off for its disk) or a spare PC with nothing important on it also works. Make a copy of the clean machine first (Clone in UTM, or a snapshot if your version offers one for Windows), and give it no shared folder. The steps below are the exact steps.
1. In the Stage 0 app press **Keep saving**. Wait until the top of the window says "Receipt ... is saved". **Write down the last receipt number you see.**
2. **Force-stop:** in UTM press Stop and choose Force Stop (VirtualBox: Machine, Close, Power Off). Do not shut Windows down in the normal way.
3. Start the virtual machine again and open the Stage 0 app. Type the number you wrote down into the box and press **Check after restart**. **ALWAYS press "Check after restart" BEFORE "Keep saving".** "Keep saving" stops at 200,000 receipts and the next press after that wipes the data.
4. Only then press **Keep saving** again and repeat from step 1. Do it **3 times in all**.
**Pass:** after each restart "Check after restart" says the data is good, with no half receipt, and the last receipt is at least the number you wrote down. Report the three numbers and the three results.
