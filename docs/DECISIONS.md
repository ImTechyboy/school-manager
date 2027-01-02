# Decisions Log

**Status:** All planning phases (1, 1B, 2, 3 and 4) are approved. Coding may start with TASK-001.
**Last updated:** 2 January 2027, with DEC-161

## Confirmed answers: Batch 1

| ID | Question | Answer |
|---|---|---|
| Q-01 | Who is it for? | B. Many schools, each with its own separate copy and data |
| Q-02 | How many students? | C. Up to 5,000 |
| Q-03 | Which classes? | C. Nursery to Class 12, with streams and optional subjects |
| Q-04 | Country and school year | B. India, rupees. Each school picks its own months |
| Q-05 | Languages | B. English screens. Names and printouts can also use Hindi |
| Q-06 | Computers | B. One now, several later |
| Q-07 | Weakest PC | A. 4 GB memory, 1366x768 screen |
| Q-08 | Receipt printers | C. Both A4 and 80mm thermal |
| Q-09 | First version | C. Everything, including exams, payroll and expenses |
| Q-10 | Build first | A. Fees and receipts |
| Q-11 | Transport | A. First version |
| Q-12 | Library | B. Later version |

## Confirmed answers: Batch 2

| ID | Question | Answer |
|---|---|---|
| Q-13 | Hostel | C. Never |
| Q-14 | Uniform and book stock | B. Later version |
| Q-15 | Visitor log | C. Never |
| Q-16 | How often are fees charged? | A. Each school sets it for each fee type |
| Q-17 | Part payments | A. Yes, any amount. Oldest dues are paid first |
| Q-18 | Paying early | B. Only for chosen future months. No loose advance money is held |
| Q-19 | Late fines | A. Each school chooses none, fixed or daily, with days of grace and a maximum |
| Q-20 | Discounts | A. Automatic for siblings, plus manual with a reason |
| Q-21 | Who gives discounts or removes fines? | B. Accountant up to a limit set by the school, then principal |
| Q-22 | Who cancels receipts? | A. Accountant on the same day, then principal. Cancelled receipts stay on record |
| Q-23 | Payment types | A. Cash, UPI, cheque, card and bank transfer, with reference numbers and bounced cheques |
| Q-24 | Receipt numbers | A. Restart every April (financial year), like 2026-27/0001. Changed from B on 24 December 2026 to match DEC-05 and CA audits |

## Confirmed answers: Batch 3

| ID | Question | Answer |
|---|---|---|
| Q-25 | Refunds | A. Yes, with the principal's approval and a numbered refund slip. The original receipt stays unchanged |
| Q-26 | Joining mid-year | C. Each school chooses: fees from the joining month, or the full year |
| Q-27 | Staff login | A. Password, then a quick PIN to unlock |
| Q-28 | Screen lock | B. After 10 minutes. The principal can change it |
| Q-29 | Teacher logins | C. Each school chooses. Teachers see only their own classes, never fees or salaries |
| Q-30 | Principal forgets password | C. Printed recovery code, plus an optional second admin |
| Q-31 | Student attendance | A. Once a day |
| Q-32 | Correcting attendance | B. Teacher within 7 days, then principal. Every change is recorded |
| Q-33 | Staff attendance | A, expanded on 24 December 2026. The office can always mark it by hand once a day. Attendance machines are also supported (DEC-06). Payroll uses the result |
| Q-34 | Report cards | D. Each school chooses marks, grades or both for each class |
| Q-35 | Final result | A. Each exam has a set share, chosen by the school |
| Q-36 | Moving to the next class | A. Software suggests, principal decides |
| Q-37 | Sibling discount when the older one leaves mid-year | C. Each school chooses: keep it until the school year ends, or stop it from the next month |

## Confirmed answers: Batch 4

| ID | Question | Answer |
|---|---|---|
| Q-38 | Direct network link to the T-52 | B. Both file import and the direct link in the first version |
| Q-39 | Staff working hours | A. Shift groups, each with its own times |
| Q-40 | Certificates and cards | A. Transfer, bonafide and character certificates, plus student ID cards |
| Q-41 | Class timetable | B. Later version |
| Q-42 | Admission enquiries | B. Not tracked in the first version. Possible in v2 |
| Q-43 | Bringing in existing students | A. Checked Excel sheet, or typed in |
| Q-44 | Fees unpaid before starting | A. One "previous dues" amount per student |
| Q-45 | Practice mode | A. Yes, fully apart from real records |
| Q-46 | Backups | A. Automatic daily on the PC, plus a USB reminder |
| Q-47 | Backup password | A. Always |
| Q-48 | Daily cash and expenses | A. Daily book with a cash count. Not full accounting |
| Q-49 | Licence key | A. One-time key, works offline, never expires |

## Approved guardrails

Source: Gemini Helium's review, confirmed by the Product Owner on 24 December 2026.

### DEC-01: Ready for several PCs later (Q-06)
- Never share a raw SQLite database file (a database kept in one file) over a Windows network folder.
- Keep the code that reads and saves data separate from the rest of the app. A small local server, or PostgreSQL (a larger database program), can then replace it later.

### DEC-02: Light on old PCs (Q-07)
- Favour a lightweight native Windows technology. Avoid heavy memory use of the kind seen in Electron apps, which carry a whole web browser inside them.
- Every screen must fit on 1366x768 with nothing cut off.

### DEC-03: Reliable Hindi printing (Q-05, Q-08)
- Include a Hindi Unicode font with the app, so it does not depend on what the PC has installed.
- Hindi must print correctly on both A4 PDF and 80mm thermal receipts.

### DEC-04: Strict build stages (Q-09, Q-10, Q-11)
- Fees and Receipts are built, tested by QA and usable first.
- Attendance and Exams, and Transport and Payroll, come only after that.

### DEC-05: Indian years, GST and payroll (Q-04)
- Keep the academic year and the April to March financial year clearly separate on receipts and reports.
- Each fee type (fee head) has its own GST percentage, editable in Settings. The default is 0%.
- Payroll deductions are editable in Settings.

### DEC-06: Staff attendance machines (updates Q-33)
Source: Product Owner and Gemini Helium, 24 December 2026. The Product Owner's school uses a Realtime T-52 machine (USB export, LAN and Realtime SDK). Other schools may use eSSL, ZKTeco, Matrix, Hikvision or others.

**Design**
- Everything works 100% offline, as plug-ins (add-on parts).
- The core attendance module can import .csv, .xlsx, .txt and .dat files. Each school can save column-mapping profiles, which record which column holds what.
- A built-in Realtime T-52 preset gives one-click import.
- Direct network connections use one interface, `IAttendanceMachineAdapter`. New machines are added without changing core attendance or payroll.
- The first direct LAN adapter is for the Realtime T-52, and it is part of the first version (Q-38). A missing, 32-bit or incompatible vendor SDK file must never crash the main 64-bit app.
- eSSL and ZKTeco LAN adapters come later, using the same interface.
- The exact T-52 file format and SDK behaviour are NOT yet verified. They must be checked against the real machine.

**Privacy and reliability**
- Never store fingerprint or face data. Store only the Machine User ID and punch time.
- `raw_punches` can never be edited and is kept separate from `daily_staff_attendance`, which holds the worked-out result.
- Accidental double taps are ignored within a set time. The default is 2 minutes.
- First IN and last OUT use the school's shift times, grace period for Late, and Half Day limit.
- Missing OUT punches are flagged for the office to review before attendance is finalised.
- Staff are never marked Absent on holidays, weekends or approved leave because there is no punch.
- Importing the same file again never creates duplicates.
- Marking by hand always stays available.

**Approved detail**
- The vendor SDK runs in a small separate helper program. If it fails, only the helper stops, and the app shows a plain message.
- Double taps stay in `raw_punches` and are skipped only when the day is worked out, so the original record is complete.
- Approved: a punch from an unknown Machine User ID is kept and listed for the office to match to a staff member.

### DEC-07: Approved UI choices (Phase 1B)
Source: Product Owner and Gemini Helium, 24 December 2026.

| ID | Choice |
|---|---|
| UI-OPT-01 | A. Windows 11 Fluent |
| UI-OPT-02 | B. Light with a dark switch |
| UI-OPT-03 | A. Left sidebar that folds |
| UI-OPT-04 | B. Calm Teal and Warm Gray |
| UI-OPT-05 | D. Home screen changes by role |
| UI-OPT-06 | B. Balanced spacing |
| UI-OPT-07 | A. Side drawer, with full pages for long work |
| UI-OPT-08a | B. Crisp 8px corners |
| UI-OPT-08b | C. Search bar and Ctrl+K |
| UI-OPT-08c | B. No animations |

**Guardrails for UI_GUIDE.md**
1. Light and dark each get a full set of named colours that meet WCAG AA (the common standard for readable contrast). Screens never contain hex codes. The app starts in Light and remembers each user's choice. Receipts, certificates, report cards and PDFs are always white.
2. Light mode uses Primary #0F766E, Warm Gray #57534E and Background #F7F5F2, with matching low-glare dark surfaces. "Paid" is a soft tinted pill with an icon and a label, so it does not look like a teal button.
3. The side drawer is for quick views and small edits. New Admission, Collect Fee, Marks Entry, Payroll Run and the Setup Wizard are full pages. Every screen fits 1366x768.
4. Transitions are off across the whole app.
5. The sidebar has clear places for Staff and Payroll, Certificates, Backup, Settings, and Lock/Sign Out, pinned at the bottom.
6. Numbers always use Indian format (en-IN, like ₹2,16,400). Hindi works on screen and in print. "Offline • Last backup: [date/time]" is always visible in the top bar.

**Changes after the Collect Fee preview was approved** (24 December 2026)
- All five payment buttons (Cash, UPI, Cheque, Card, Bank) stay on one row at 1366x768 with the sidebar open.
- The fee table is never squeezed into a small scrolling box. The main area scrolls, and the principal's Reason box sits on one line.
- Amounts in words use Lakh and Crore, never Million. Receipts show the financial year beside the academic year when the two differ.

### DEC-08: Technology
Approved 24 December 2026.
- C# on .NET 10, WPF for screens, SQLite for data. .NET Framework 4.8 is only a last-resort fallback.
- **Stage 0 comes first:** a small test app on real Windows 10 22H2 checks .NET 10, the locked database, the Calm Teal light and dark styles, a Hindi A4 PDF and an 80mm black and white receipt.
- QuestPDF is free below US$1 million yearly revenue. Inno Setup may be used commercially without a licence, and its makers ask businesses to buy one.
- Test hardware: a Windows 11 PC with 8 GB, and an HP LaserJet 1005 for A4. An 80mm printer will be bought later.

### DEC-09: Locked live database
Approved 24 December 2026.
- The live database file is encrypted, not only the backups.
- Pinned package: `SQLite3MC.PCLRaw.bundle` 2.8.0, set to write the standard SQLCipher 4 file format. The free SQLCipher package for .NET is no longer maintained, so it is not used.
- Schools are reminded to print and store the Recovery Key, and to keep a Windows login password switched on.

- **Opening the database:** every connection must set `cipher = 'sqlcipher'` and `legacy = 4` before the key, because this package uses a different format (sqleet) by default. No other SQLitePCLRaw bundle may be in the build.
- The Setup Wizard also reminds schools to keep a Windows login password on the office PC.

### DEC-10: Separate parts
Approved 24 December 2026. Screens, actions, rules, storage and printing are separate projects. Details are in ARCHITECTURE.md.

### DEC-11: Phase 2 blueprint approved
Approved 24 December 2026, after Gemini Helium's review.
- ARCHITECTURE.md, SCHEMA.md, BUSINESS_RULES.md and UI_GUIDE.md are approved.
- Defaults N-04, N-07, N-12, N-14 and N-18 were approved first, by name. DEC-12 confirms the rest.
- **Small schools (N-18):** the Admin role can never approve or edit money. The Principal can do everything an Admin can, including users and backups, so one person can run the whole school.
- **Stage 0 test places:** Windows 10 22H2 (x64) in a UTM virtual machine on the Product Owner's Mac, for checking that things work. Real speed and HP LaserJet 1005 printing are tested on the Windows 11 PC.

### DEC-12: Task board, test plan and all defaults approved
Approved 24 December 2026, after Gemini Helium's review.
- TASK_BOARD.md (79 tickets) and TEST_PLAN.md (191 tests) are approved, in 4 stages.
- All 18 defaults, N-01 to N-18, are confirmed for now. The Product Owner may still change any of them before Stage 1 starts.
- The code is kept in a private GitHub repository.
- The Planner thread stays open for escalations, stage gate reviews and changes to these files. Only the Senior Developer edits them.

### DEC-13: One file may hold print colours
Technical decision by the Senior Developer, 24 December 2026, after a question from the Junior Developer on TASK-001.
- Hex colours are allowed in the Desktop `Theme/` folder, and in the one file `src/SchoolManager.Printing/Common/PrintTheme.cs`. Everywhere else they fail the build.
- **Why:** printed pages are always black text on white, and never follow Light or Dark. Printing also may not refer to Desktop, so it needs its own small list.
- Other printing files use the names in `PrintTheme`, never a hex value.

### DEC-14: Stricter automatic checks after the first QA review
24 December 2026. The QA Tester failed TASK-001, and the Product Owner sent the fixes. The two extra money folders were approved by Gemini Helium, as reported by the Product Owner.
- **Money code:** the rule covers every folder named `Money/`, `Fees/`, `Payroll/`, `DailyBook/` and `Transport/`. It refuses `double`, `float`, `decimal`, fraction numbers such as 1.18, and conversions to those types.
- **SQLite packages:** only `Microsoft.Data.Sqlite.Core`, `SQLite3MC.PCLRaw.bundle`, `SQLite3MC.PCLRaw.lib`, `SQLite3MC.PCLRaw.provider` and `SQLitePCLRaw.core` are allowed. Any other SQLite package fails the build until the Senior Developer approves it. This replaces the earlier note that every `SQLitePCLRaw.provider.` part is allowed.
- **Window size:** the main window must fit a 1366x768 screen at 125% scaling. This is done in TASK-016, with one new test, TEST-192. There are now 192 tests. Older test numbers never change.

### DEC-15: Automatic Windows and Linux checks on every pull request
Suggested by the QA Tester, requested by the Product Owner and approved by the Senior Developer, 24 December 2026.
- `.github/workflows/ci.yml` builds the solution and runs every automatic test on GitHub's Windows and Linux machines, for every pull request.
- A ticket cannot pass QA until both checks are green on its latest commit.
- It does not replace the checks on real PCs. GitHub's Windows machine is not Windows 10, has no printer, and its speed does not count. The Stage 0 gate still needs Windows 10 22H2 in UTM, and the Windows 11 PC with the HP LaserJet 1005.
- On Windows it also creates a second Windows user and runs TEST-011 as that user, with the folder permissions from DEC-17.
- Only the Senior Developer changes the workflow file and `.github/scripts/`. It holds no passwords or keys.

### DEC-16: Data file messages and key copies
24 December 2026. The messages were requested by the Product Owner after QA passed TASK-002 (BUG-011, BUG-012 and BUG-013). The key copy settles a conflict in ARCHITECTURE.md that the Junior Developer found.
- The exact messages are in ARCHITECTURE.md section 6. The code changes are part of TASK-011.
- **Failed first creation (BUG-011):** the app removes the empty file only if that same attempt made it. It never deletes a file that was already there. The user sees the message for the original problem.
- **Damaged data:** the message points to a backup, and the damaged file is always kept.
- **Key copies:** the copy locked with the backup password is kept on the PC as well as in every backup, so a new Windows user on the same PC can use that password. The daily backups on the PC already hold the same kind of copy, so this adds no new risk.
- The tests are TEST-193 to TEST-196. There are now 196 tests.

### DEC-17: Folder permissions and key fixes after the TASK-003 review
24 December 2026. Requested by the Product Owner from the QA Tester's report.
- **Folders:** every Windows user on the PC may change files in the `data`, `keys`, `backups` and `logs` folders. The installer sets this in TASK-050.
- **Known limit:** any Windows user on that PC could also delete those files. They cannot read the school's data without the key. USB backups protect against deletion.
- **BUG-014, BUG-015 and BUG-016** are fixed now in the TASK-003 pull request, not later, because that ticket is still open. The exact message for BUG-015 is in ARCHITECTURE.md section 6.
- The tests are TEST-197 and TEST-198. There are now 198 tests.

### DEC-18: Old key copies must always open (BUG-017)
24 December 2026. From the QA Tester's final review of TASK-003, sent by the Product Owner.
- **Risk:** a stored key copy is accepted only if it matches exactly what the app would write. If a later version wrote the same data a little differently, every saved copy would look damaged.
- **Protection:** TASK-012 adds fixed sample key copies, and TEST-199 opens them on every build. This is part of Stage 1, so it is in place before any school uses the app.
- Backups keep each copy as unchanged text.
- There are now 199 tests.

### DEC-19: GitHub is the one shared place
Requested by the Product Owner, 24 December 2026. It replaces copying files and reports between the two Claude accounts.
- **Plan files:** `docs/` and `schema/` on `main` are the only source of truth. Nobody uses uploaded copies. Only the Senior Developer changes them.
- **Handoff:** the Junior Developer writes the full Handoff Report in the pull request description, and updates it after every fix. It names the commit to review.
- **QA result:** the QA Tester posts PASS, FAIL or NOT TESTED as a comment on that pull request. It names the exact commit. Anything for the Senior Developer goes under the heading "For the Senior Developer".
- **Before a merge,** the Senior Developer reads the latest QA comment. The reviewed commit must be the latest one. A merge still needs the Product Owner's yes.
- **Decisions:** a blocker that only the Product Owner or Gemini Helium can settle becomes an Issue with the label `needs-user`. It has one question, two to four choices, a recommended choice, what is blocked, and which tab asked. Technical questions about the plan go to the Senior Developer first, not to an Issue.
- **Phone alert:** `.github/workflows/needs-user.yml` mentions the Product Owner on each such Issue. This is needed because every Claude posts under the Product Owner's own account, and GitHub does not alert people about their own posts.
- **Answers:** the Product Owner answers in the Claude tab that asked, because on GitHub nobody can tell their comment from one a Claude wrote. That Claude then writes the answer on the Issue and closes it. Lasting decisions are added to this file.
- Never put passwords, keys or real student details in an Issue, pull request or comment.

### DEC-20: Small windows, and who checks TEST-014
Technical decisions by the Senior Developer, 24 December 2026, answering the QA Tester's questions on TASK-004.
- **Smallest window:** 1080 x 560 units, not 1200 x 680. The old size could not fit a 1366 x 768 screen at 125% scaling. (Changed to 540 wide by DEC-151, so that a half-screen snap works.)
- **Payment buttons:** at least 120 wide at 1366 x 720. At least 100 wide at 125% scaling and in smaller windows. They always stay on one row.
- **TEST-014:** the automatic pictures and layout check on GitHub's Windows machine are enough for TASK-004 to pass. A person must still look on both real test PCs before TASK-008, the Stage 0 gate, can pass. The same applies to High Contrast, the keyboard and the window buttons.
- **P3 bugs** from TASK-004 are fixed in its own pull request, because later screens copy this one.

### DEC-21: The menu opens over the page in narrow windows (BUG-022)
Decided by the Product Owner, 24 December 2026.
- When the window is narrower than 1200 units, the menu button opens the sidebar over the page. The details are in UI_GUIDE.md section 2.
- This is built in TASK-016 with TEST-200. BUG-023 (the window must fit the screen it opens on, not only the main one) is fixed there too. There are now 200 tests.
- The Product Owner agreed that TASK-004 may be merged with BUG-022 (P2) and BUG-023 (P3) open. They affect only the Stage 0 sample screen, which schools never receive.

### DEC-22: Hindi in PDFs, paper tests and long fee names
24 December 2026, answering the QA Tester's questions on TASK-005.
- **RULE-20 covers how Hindi looks and prints in a PDF.** Searching and copying Hindi inside a PDF is not promised, because Chrome and Edge miss some joined words. The Excel export holds the real Hindi text.
- **Paper tests move to TASK-008.** The Product Owner decided this for TEST-017, the HP LaserJet 1005 test. The 72 mm measurement on paper for TASK-006 moves with it, for the same reason. TASK-005 and TASK-006 can pass without paper, but **the Stage 0 gate cannot**.
- **BUG-026 (long fee names)** is fixed in TASK-031, where the real receipt is built, with TEST-201. It does not hold up the Stage 0 gate.
- **Approved pictures** are compared at 200 dpi or more, because at 100 dpi a 3 changed to an 8 was missed (BUG-024).
- There are now 201 tests.

### DEC-23: Sending receipts to an 80mm printer
24 December 2026, answering the QA Tester's questions on TASK-006.
- **TASK-021 adds 80mm printing to the print service** (`IPrinterService.cs`, `PrinterService.cs`, `WindowsPrintSystem.cs`). It comes before TASK-031, and its "Print a test page" button is the first place that needs it. TASK-031 then uses it for real receipts.
- TASK-006 makes the picture only. Stage 0 does not need an 80mm printer.
- TEST-202 checks this with a stand-in for the printer. The test on a real 80mm printer stays in TASK-079, and thermal printing is marked "not yet tested" until it passes.
- **TEST-018 now includes the approved picture,** compared at the receipt's own 203 dpi. One changed digit must make it fail (BUG-028).
- There are now 202 tests.

### DEC-24: Hand tests for speed and power cuts, and the publish error
24 December 2026, answering the QA Tester's questions on TASK-007. The Product Owner approved the move.
- **TEST-022 (speed on the Windows 11 PC) and TEST-023 (force-stop the virtual machine 3 times) move to TASK-008.** TASK-007 can pass without them, but **the Stage 0 gate cannot**.
- TEST-023 also compares the last receipt number written down before each force-stop with what is found after the restart. This proves that no confirmed receipt was lost.
- **Publish error NETSDK1152** is fixed in TASK-008. Two projects send out the same Hindi font licence file, so the Desktop project stops sending its copy. Every font licence must still be in the zip.
- The number of tests stays at 202.

### DEC-25: Stage 0 memory, start-up time, and merging before the real PC tests
24 December 2026, answering the QA Tester's questions on TASK-008, at the Product Owner's request.
- **Memory (BUG-034):** the 350 MB target is compared with the highest memory in use while the timing runs. Filling 240,000 fees is not normal use, so its memory must be released first and does not count. The highest memory since the app opened is still written down, for information. A trial on Linux without the window showed why: 194 MB after filling, and 72 MB at most while timing.
- **Start to login in 5 seconds** waits for the real login screen. Stage 0 writes down its slowest start, but this does not pass or fail anything. The Senior Developer looks at the number in the gate review, as an early warning. The real test is new, TEST-203 in TASK-051, before any school gets the app. It also checks memory in the real app.
- **The Stage 0 test app may merge before the real PC tests,** once BUG-033, BUG-034 and BUG-035 are fixed, the QA Tester passes the rest, and the Product Owner says yes. The Product Owner needs the merged app to run those tests.
- **The merge is not the gate.** Stage 1 (TASK-009 and later) does not start until TEST-017, 020, 022, 023, 024, 025 and 026 have passed, both reports are in `docs/stage0/`, and the Product Owner has approved the gate. TASK-008 stays "In review" until then. (Changed by DEC-27.)
- If a real PC test finds a bug, it is fixed in a new pull request, and the tests it affects are run again on that PC with the new zip.
- There are now 203 tests.

### DEC-26: Very small data files (BUG-036)
24 December 2026, answering the QA Tester's question on TASK-008. The Product Owner approved the move.
- **BUG-036 (P3) is fixed in TASK-011,** with TEST-204. A data file cut to between 2 and 15 bytes stops the app with an error instead of a plain message. TASK-011 already changes the same file and its messages.
- **It does not hold up the Stage 0 gate.** This is an exception to the rule that P3 bugs are fixed before the stage gate. A power cut is very unlikely to leave a file this small, and the bug can never show a false "Passed".
- If the Stage 0 app closes by itself after a force-stop, the Product Owner reports it, and the test does not count as passed.
- There are now 204 tests.

### DEC-27: Stage 0 accepted from a real Windows 10 PC, and Stage 1 unlocked
25 December 2026. Decided by the Product Owner. It replaces the part of DEC-25 that made Stage 1 wait for all seven tests and both reports.

**The PC:** a real Windows 10 22H2 PC, not a virtual machine. Intel i5-2500, 7.5 GB of memory, 1366x768, HP LaserJet M1005 Class Driver. Report of 25 December 2026, 1:08 AM.

**Results, as given by the Product Owner.** The raw report file has not arrived yet. It goes in `docs/stage0/`, and the Senior Developer then compares it with this list.

| Check | Result |
|---|---|
| 20 starts | Passed, 1.0 second |
| Locked database, and Windows key protection (DPAPI) | Passed |
| 50 sudden stops | 50 of 50 good, 996 receipts |
| Collect Fee sample | Passed: Light, Dark, 100%, 125%, High Contrast, Tab order, window buttons |
| Hindi A4 print, PDF, and 80mm sample on A4 | Passed. The 72 mm ruler measurement is not confirmed yet |
| Speed | Search 8 ms, one student's fees 1 ms, unpaid list 980 ms, saving a receipt 24 ms. All targets met |
| Memory | 121 MB while timing, 131 MB at most. Target 350 MB |

**What this accepts:** TEST-017 (Hindi A4 print), TEST-022 (speed) and TEST-024 (every check on Windows 10), on this PC in place of the PCs named in the plan.

**Still NOT TESTED.** These move to TASK-051, and the Stage 1 gate cannot pass without them:
- **TEST-020:** the 72 mm ruler measurement.
- **TEST-023:** three force-stops of the virtual machine.
- **TEST-025:** every check on the Windows 11 PC. The Product Owner's message did not mention it, so the Senior Developer keeps it open.
- **TEST-026:** the Recovery Key on another PC.

**Stage 1 is unlocked.** TASK-009 and TASK-014 may run at the same time. TASK-014 makes `MoneyBox` last, because it uses the money format from TASK-009. So TASK-009 merges first.

**Known risk:** TASK-011 to TASK-013 build saving and backups on top of what TEST-023 and TEST-026 check. The Senior Developer advises doing both before TASK-012 starts. If one fails later, finished work may have to change.

### DEC-28: Commas in money boxes, year labels and pasted text
25 December 2026. Decided by the Senior Developer, answering the QA Tester's questions on TASK-009.
- **Misplaced commas are refused.** "4,50" could mean ₹4.50 or ₹450, so the app asks again and does not guess. The exact rule is in UI_GUIDE.md section 6. TASK-014 adds it, with TEST-205.
- **Year label:** a school year that starts in January is shown as one year, such as 2027 (RULE-23).
- **"One Paisa"** is the correct wording for a single paisa (RULE-23).
- **Invisible characters** in pasted names are removed, so that two names that look the same also match. The joiners that Hindi needs stay (RULE-44).
- **BUG-037 (P3)**, text with a broken character, and the invisible characters go in TASK-011, with TEST-206. **BUG-038 (P3)**, a missing test, goes in TASK-014. Both come well before the Stage 1 gate.
- There are now 206 tests.

### DEC-29: Look of the controls approved, and one display format on every PC
25 December 2026.
- **The Product Owner approved the look** of the buttons, boxes and messages in Light and Dark (Issue 12). The two approved pictures for TEST-043 are in `docs/approved/task-014/`. A later change to how these controls look needs a new approval.
- **Money boxes** refuse anything that is not a digit, a comma or ₹, and never remove it silently. A silent removal would turn 4000.50 into ₹4,00,050 (UI_GUIDE.md section 6).
- **The Senior Developer confirms the `App.xaml.cs` change** from TASK-014. The app uses the Indian format for date boxes on every PC, so 5/4/2026 can never mean 4 May on one PC and 5 April on another.
- **It does not replace `IndianFormat`.** The Windows Indian format can write "4 Sept 2026, 1:05 pm", but RULE-23 needs "4 Sep 2026, 1:05 PM". So text outside date boxes always uses `IndianFormat`.
- **TASK-010 and TASK-028 may run at the same time.** Neither needs the other, and they change different projects.

### DEC-30: Starting values in a new database
25 December 2026. Decided by the Senior Developer, answering the Junior Developer's questions on TASK-010.
- **All six starting values in TASK-010 are accepted as they are.** They are listed in SCHEMA.md section 11. The school can change them, except the System user and the settings kept for each PC.
- **Shift times of 08:00 to 14:00 are only a stand-in.** If nobody noticed them, drivers and office staff could be marked Late wrongly, and later lose pay. So in TASK-056 a shift is not used until the school has saved its times once.
- **An empty backup folder means "not set up".** TASK-013 must not treat it as a place to write files.
- **ESI as a percentage of Basic** is a starting point, not legal advice. The Senior Developer checks the base with the Product Owner before TASK-073. Rates start at 0, so nothing is taken from anyone's pay until the school types one in.

### DEC-31: Changing linked tables in a later upgrade
25 December 2026. Decided by the Senior Developer, answering the QA Tester's question on TASK-010.
- **The problem:** some later upgrades must rebuild a table that other tables link to. SQLite refuses to remove such a table while links are being checked, even for a moment. Every upgrade of that kind would fail safely, but would never succeed.
- **The decision:** link checking is switched off only while an upgrade runs, and always switched on again. Before anything is saved, a full check looks for broken links, and any broken link undoes the whole upgrade. The exact steps are in SCHEMA.md section 12.
- The Senior Developer tried it on the approved database script. With checking on, rebuilding `fee_head` and `student` failed. With checking off, and views and triggers removed first and made again, seven tables were rebuilt with every link, index and trigger kept.
- **TASK-012 makes this change,** with TEST-207, because it already builds the backup that is made before an upgrade. No school has the app yet, so nothing is at risk today.
- **BUG-049 (P3),** missing tests for the starting values, is also fixed in TASK-012.
- There are now 207 tests.

### DEC-32: Schools that start using the app in the middle of a year
25 December 2026. Decided by the Senior Developer, answering the QA Tester's question on TASK-028. The Product Owner can still change it before TASK-025 starts.
- **The problem:** previous dues are dated the day before the school started. If the app also created older fees, such as April's, previous dues were no longer the oldest, and the payment was refused. Families could also be charged twice for the same months.
- **The decision:** Setup asks "Fees start from" and suggests this month. The app creates no fee due before that month. Everything unpaid from before it goes in as one previous dues amount (RULE-24, RULE-26).
- A school that wants every month in the app chooses the first month of its school year. Then previous dues hold only last year's money.
- **A student who joins late** is never late on the first day. A fee whose due date has already passed is due on the joining day.
- `PaymentSplitter` does not change. The start date is a new setting, `fees.start_date`. No database table changes.
- TASK-011 adds the setting, TASK-023 asks for it, and TASK-025 uses it, with TEST-208.
- **BUG-048 (P3),** a missing test for ties, goes in TASK-029.
- There are now 208 tests.

### DEC-33: Answers to the notes on TASK-011
25 December 2026. Decided by the Senior Developer, answering the Coder's notes on PR 15.
- **Two permissions for the Principal:** both are right. ARCHITECTURE.md section 8 already says the Principal can do everything an Admin can, but two cells of its table did not. The table now matches: the Principal can view final results, and can reset a principal's password.
- **A limit on the second one:** a principal can reset another principal's password, never their own this way. Otherwise anyone at an unlocked PC could take over the login. For their own, they use the Password reset code. TASK-018 builds and tests this limit.
- **Settings:** an admin neither sees nor changes the settings marked P.
- **Data file:** the messages and the handling of error 26 are accepted. `OpenOrCreate` may fill an empty file, so only setup may use it. A normal start uses `Open`. If `password.json` is already on the PC, setup got past its Safety step, so a missing or empty `school.db` is a problem to report, never a reason to start a new school. TASK-023 builds this.
- **New messages and setting ranges:** accepted as written. They are in ARCHITECTURE.md section 6 and BUSINESS_RULES.md section 12.
- **Waiting for a busy file:** 5 seconds stays. Only one PC uses the data in this version.
- **A limit to know about:** the history check cannot see rows removed from the very end. Removing them needs the key to the locked data, so this is accepted.
- PR 15 needs no code change. The two lines in the test that add these permissions are no longer needed, and TASK-012 removes them.
- There are still 208 tests.

### DEC-34: QA follow-ups from TASK-011
25 December 2026. Decided by the Senior Developer, answering the QA Tester's verdict on PR 15.
- **Fee settings refuse paise.** Fees are always whole rupees (RULE-13), so a bounce charge of ₹100.50 could be saved as a setting but never charged. This covers the fine amount, the highest fine, the accountant's limit and the bounce charge.
- **BUG-050:** the test for forgotten permissions uses the QA Tester's wider rule. One action stays one class, even when a file holds several.
- **BUG-051:** names with the word key, code or passcode are removed from the history, except four safe names. A name we forgot is then hidden, not saved forever.
- **BUG-052:** the missing tests are added.
- All four are done first in TASK-012, with TEST-209 to TEST-211. That ticket writes the first real actions.
- **The full history check** must not stop others from saving while it runs. It only reads, so it does not use `BEGIN IMMEDIATE`. TASK-046 does this.
- There are now 211 tests.

### DEC-35: Making the Product Owner's signing key
25 December 2026. Decided by the Senior Developer, answering the Coder's notes on PR 16 (TASK-019). The Product Owner can still change it before the key is made.
- **Words:** the signing key is two matching keys. The **private key** makes licence keys, and only the Product Owner has it. The **public key** only checks them, so it is safe to put in the app.
- **When:** after PR 16 is merged and before TASK-023 (Setup wizard) starts. Step 1 of the wizard cannot be tested without it. Nothing before TASK-023 needs it.
- **How:**
  1. The Senior Developer builds LicenceMaker from `main` as a Windows program, and gives it to the Product Owner with short steps.
  2. The Product Owner runs `new-keys` on their own Windows PC. The private key is saved outside the project, and not in a folder that copies itself to the internet. OneDrive and Google Drive folders do that.
  3. They copy the private key file to two USB sticks and keep them in two different places.
  4. They run `make` with the name "School Manager Test School".
  5. They send back only the public key and that one test licence key.
- **Never send the private key** to anyone, any chat, GitHub or Claude. If it is ever sent by mistake before the first sale, make a new pair.
- **The test licence key may be in the project.** It works only for that made-up name, which is printed on every receipt. It is the one exception to keeping keys out of GitHub. Real schools' licence keys never go there.
- **If the private key is lost:** schools already using the app are not affected. A new pair is made, and an update must accept both public keys. The old public key is never removed.
- **If it is stolen:** the thief can make free licence keys, but cannot open any school's data.
- **No password on the private key file** in this version. A forgotten password would be the same as losing the key.
- **Two gaps closed:** no ticket made the app obey a missing licence, and none built the Licence section in Settings. TASK-023 now does both. TASK-021 shows the warning before the school name is changed.
- The installer is not built while the public key is empty, and it never contains LicenceMaker.
- PR 16 needs no code change. There are now 214 tests.

### DEC-36: Repairing a cut-off restore, and restoring before login
25 December 2026. Decided by the Senior Developer, answering the Coder's notes on PR 18 (TASK-012).
- **The problem:** if the power fails in the middle of a restore, the school's old files are set aside. TASK-012 can put them back, but nothing calls that step yet.
- **At every start, in this order:** make sure no other copy of the app is running on the PC, undo any unfinished restore, open the data, then run the quick check. TASK-013 builds the order, and TASK-016 connects it to the app's start.
- **One running copy for the whole PC,** also when another Windows user has it open. Without this, a second copy could undo a restore that is still running.
- If a restore was undone, the user is told. If it cannot be undone, the data is not opened and no file is deleted.
- **Restoring before login:** a new PC, or one with damaged data, has nobody who can log in. "Restore a backup" is then offered on step 1 of setup, or on the damaged-data message. The backup password or Recovery Key is the permission. It is never offered before login while the data is healthy. TASK-047 builds this.
- **Accepted from PR 18:** the new messages, the file names, the fingerprint in `backup_log`, keeping damaged files in `data\damaged-<time>`, and asking other Windows users for the password once after a restore with a different key.
- PR 18 needs no code change for this. There are now 217 tests.

### DEC-37: Follow-ups from PR 16, PR 17 and PR 18
25 December 2026. Decided by the Senior Developer, answering the QA Tester and the Coders.
- **BUG-054 (TASK-019):** the missing test for the version inside a licence key goes in TASK-023. That ticket also adds logging in, restoring and entering a key to `LicenceUse`, as DEC-35 allows them without a key.
- **A restore that fails and cannot be undone (TASK-012):** the app shows the message from ARCHITECTURE.md section 6, then closes. Nothing more may be saved, because the next start puts the older files back. TASK-012 gives a clear sign for this, separate from an ordinary failed restore. TASK-047 shows the message and closes the app.
- **BUG-056, 058, 060, 062 and 064** are all fixed in TASK-012 before it is merged, as the QA Tester describes on PR 18.
- **Backup page (TASK-047):** after a failed restore, it opens the file again before another try. "Back up now" first checks that a backup folder is set.
- **Principal's approval box (TASK-015):** only a principal can approve. TASK-017 supplies the real password check, and wrong tries there count with the login's wrong tries (RULE-40).
- **Lists (TASK-015):** the small new words are accepted. Windows can shut down without asking about unsaved work. (Sorting by keyboard was left out here. DEC-38 corrects that.)
- There are now 219 tests.

### DEC-38: Small items left from TASK-012 and TASK-015
25 December 2026. Decided by the Senior Developer, answering the QA Tester on PR 17 and PR 18.
- **BUG-066 (TASK-012):** the two missing backup tests go in TASK-013.
- **BUG-059, 061, 063 and 065 (TASK-015):** these four small bugs go in TASK-016. They do not hold up PR 17.
- **Sorting by keyboard:** DEC-37 left this out, which was a mistake. UI_GUIDE.md section 12 says every screen works with the keyboard alone. The headings are one Tab stop before the rows. Left and Right move between them, and Enter or Space sorts. TASK-016 builds it.
- **Changing page** with unsaved work in a drawer asks first, in TASK-016.
- **Approval box:** TASK-017 also proves that a switched-off principal is refused.
- There are now 220 tests.

### DEC-39: Merging safely, daily backups and a wrong clock
25 December 2026. Decided by the Senior Developer, answering the QA Tester on PR 17 and the Coder on PR 19 (TASK-013).
- **Merging two pull requests:** each can be green alone and still break `main` together (BUG-067). A QA PASS counts only for the version of `main` it was tested with. If another pull request was merged after that, the Coder takes the new `main` into the branch and waits for green checks before the merge. Changes only in `docs/` do not count, except ARCHITECTURE.md and BUSINESS_RULES.md, because tests read them.
- **Daily backups:** the choices in PR 19 are accepted. Only daily backups are removed. The app keeps the newest one from each of the last 14 days that have one, and from each of the last 12 such months. The other kinds stay until the school deletes them.
- **While the app is open:** backups run in the background, one at a time. When the app closes and a backup is due, it says "Making today's backup. Please wait." If that backup fails, the app still closes, and the next start shows the red message. TASK-016 builds this.
- **Wrong clock (RULE-23):** the action that saves a payment checks the clock again, not only the start of the app. If the principal confirms that the date is right, a history row is saved, and only records saved after that row are compared from then on. Otherwise, one day with a wrong future date would stop fee collection for years.
- Confirming counts as changing a setting marked P, so only the principal can do it. TASK-030 builds the check and the confirmation, and TASK-032 shows them.
- PR 19 needs no code change for these. There are now 222 tests.

### DEC-40: Small items left from TASK-013, and TASK-016 in two parts
25 December 2026. Decided by the Senior Developer, answering the QA Tester on PR 19.
- **BUG-069:** the four missing start-up tests go in TASK-016.
- **BUG-071:** the start report gets separate results for missing data, damaged data and any other data problem. A restore before login is offered only for the first two (DEC-36). Busy data or a read-only disk never offers it. TASK-016 builds this, and TASK-047 uses it.
- **TASK-016 is done in two pull requests,** because it now holds six small bugs as well as the main window. Part 1 is the six bugs and sorting by keyboard. Part 2 is the window itself, and starts after part 1 is merged. The QA Tester checks each part, and the ticket is Done after part 2.
- There are now 223 tests.

### DEC-41: When the data cannot be unlocked at the start
25 December 2026. Decided by the Senior Developer, answering the QA Tester on PR 20 (BUG-070).
- **The problem:** damage to the first page of `school.db` looks exactly like a wrong key. Both say "This data could not be unlocked." The app must not offer a restore at once, because the data may be healthy and only this PC's saved key wrong. An older backup would then replace good, newer data.
- **The decision:** yes, this can lead to a restore, but only after asking for the backup password or Recovery Key.
  1. If the answer is wrong, the app says so and asks again. No restore is offered.
  2. If it is right and the data opens, the data was healthy. The app saves a new key copy for this Windows user and goes on to login.
  3. If it is right and the data still does not open, the data is damaged. The damaged message is shown, with **Restore a backup**.
  4. If both `password.json` and `recovery.json` are missing or damaged, the answer cannot be checked. The restore is then offered too. It needs the password or Recovery Key of the backup itself.
- In every case the old file is kept.
- **A gap closed:** no ticket built the box where a new Windows user on the same PC enters the backup password. It is the same box.
- **Who builds it:** TASK-016 part 2 adds a separate start result, `DataNotUnlocked`. TASK-017 builds the box. TASK-047 adds the restore. PR 20 does not wait for this.
- There are now 224 tests.

### DEC-42: Three checks on a real PC move to TASK-051, and test switches are removed
25 December 2026. Asked by the Product Owner, and decided by the Senior Developer after the QA Tester's verdict on PR 21 (TASK-016 part 2).
- **These wait until TASK-051:** TEST-192 (the window at 1366x768 with 125% scaling), TEST-216 (one running copy, also with a second Windows user) and TEST-221 (closing while a backup is due). TASK-016 can pass QA and be Done without them.
- **Why:** they need a person at a real Windows PC. TEST-221 also needs a school's data, and the app cannot make that until the setup wizard (TASK-023) exists. The layout, the backup runner and the start-up order already have automatic checks.
- **The Stage 1 gate cannot pass without them.** None may stay NOT TESTED.
- **Try them early:** right after TASK-023, on any Windows PC. A fault in the lock or the closing backup is cheaper to fix then.
- **`--role` and `--fail-page`:** TASK-017 removes both from the app. `--role Principal` would otherwise be a way around the login. A switch that picks a role, a user or a page may never be in the app again. Screen checks belong in `tools/Gallery`.
- **This does not make PR 21 pass.** BUG-073 and BUG-075 must be fixed first. The seven small bugs (BUG-077, 079, 081, 083, 085, 087 and 089) are fixed in the same pull request, because they are in the same files.
- **Accepted from PR 21:** Reports is shown to every role that may export something, "Last backup: none yet", and buttons that are switched off until their ticket is built.
- There are now 225 tests.

### DEC-43: BUG-091, and TASK-017 in two parts
25 December 2026. Decided by the Senior Developer after TASK-016 was merged (PR 21).
- **BUG-091:** if this Windows user may not read the data folder, the app wrongly says that a restore did not finish. TASK-017 fixes it, because it works on the same start results.
- **TASK-017 is done in two pull requests,** like TASK-016. Part 1 is BUG-091 and the rules behind the login, with no screens. Part 2 is the screens, and removing `--role` and `--fail-page`. It starts after part 1 is merged. The ticket is Done after part 2.
- **A test school for testers:** after TASK-017 nobody can open the app without a real user, and the setup wizard (TASK-023) comes later. So part 1 also makes `tools/TestSchool`, a small separate program. It creates a made-up school with one user for each role. It never touches data that is already there, and it is never given to schools.
- **On a PC with no school yet,** the app shows "School Manager is not set up on this PC yet." until TASK-023 replaces that with the wizard.
- **TASK-020 and TASK-049 can run at the same time as TASK-017.** Their listed files do not overlap. TASK-049 also switches on **Save problem report** on the problem screen, which TASK-016 left off.
- There are now 227 tests.

### DEC-44: How to open the About page
25 December 2026. Decided by the Senior Developer, answering the Coder of TASK-049. The Product Owner can still change it.
- **The problem:** UI-46 (About and problem report) is for everyone, but it was listed only inside Settings, which most roles cannot open.
- **The decision:** a small info button in the top bar, just left of the theme button. Every role sees it, and it opens the About page like any other page. Its name and hover text are "About and problem report". It can be reached with Tab.
- About is no longer a section of Settings, so there is one way to open it. The menu does not change.
- TASK-049 builds the button. There are still 227 tests. A Gallery check proves that every role can open it.

### DEC-45: Correcting and removing sections and subjects
Decided by the Senior Developer, 25 December 2026, after the Coder's question on TASK-020. A typing mistake must not stay forever.

- **Rename:** the principal can correct the name of a section, and the name and Hindi name of a subject, at any time. Records point to the section or subject, not to its name, so the new name also shows in older records. A name that is already used is refused, also when only the capitals differ.
- **Remove a section:** only if nobody was ever in it, no attendance was marked for it, and no teacher is linked to it. A student who has left still counts. Otherwise the app refuses and says why.
- **Remove a subject:**
  - Studied by a class, or linked to a teacher, in a school year that is not closed: refused. The message says to untick it for those classes, or take it off the teacher, first.
  - Used only in closed years: hidden (`is_active` = 0). It stays in the old results, but is not offered any more.
  - Never used: deleted.
- Adding a subject with the name of a hidden one brings the hidden one back.
- Main or activity is not changed afterwards. A subject added as the wrong kind is removed and added again.
- Every rename, removal, hiding and return writes a history row with the old and new value.
- TASK-021 builds this, with TEST-228. TASK-020 (PR 23) does not wait for it and does not change.
- The Coder's readings in PR 23 are accepted: a stream can be chosen for any class; schools cannot add streams in the first version; each class and stream has its own list of subjects; "has students" means a student who has not left, in a year that is not closed; an admin sees one line instead of the classes and subjects.

### DEC-46: Notes from the reviews of TASK-017, TASK-020 and TASK-049
Decided by the Senior Developer, 25 December 2026, from the QA verdicts on PR 22, PR 23 and PR 24.

- **BUG-078, BUG-080, BUG-082 and BUG-084 (problem report)** are fixed in TASK-021, with the fixes and the test in the QA verdict on PR 22. TASK-021 now has two pull requests:
  - Part 1 is only these four fixes. It does not need TASK-020, so it can start at once.
  - Part 2 is the rest of the ticket, after TASK-020 is merged.
- **BUG-078, more exactly:**
  - Private values of only 1 to 4 digits are not looked for.
  - A printer whose name fails the scan is written as "name left out".
  - `tables.txt` and `backups.txt` hold only the app's own words, numbers and dates, so names are not looked for there. Everything else is still looked for.
  - A one-word name that is also a word in a log still stops the report. Refusing a clean report is safer than letting a name out.
- **The scan also looks for** a staff member's UAN, ESI number and bank IFSC. Tests also prove that a failed save leaves no half file, and that the licence line is right with and without a valid key.
- **BUG-105 (main button in the footer)** is built in TASK-020. A page gives its main button to the window through `IPageFooter`. The window shows it in the footer and presses it on Ctrl+S. Every later page uses the same way, and never makes its own footer.
- **Approving with a password someone else gave:** the approval box refuses a principal who must still choose their own password. The message is "Log in and choose your own password first, then approve." It does not count as a wrong try. So an admin who reset a principal's password cannot approve money with it in the box. This goes in TASK-017 part 2, so PR 24 does not change for it.
- There are now 230 tests, with TEST-229 (TASK-017) and TEST-230 (TASK-021).

### DEC-47: Small notes from PR 23 and PR 24
Decided by the Senior Developer, 25 December 2026, answering the QA Tester. Neither pull request changes for these.

- **BUG-111 and BUG-113** (rare mix-ups on the Classes and Subjects pages when the data is busy) go in TASK-021 part 2, with the fixes and tests in the last QA verdict on PR 23. That part changes the same pages.
- **Two people editing:** the rule in SCHEMA.md section 2 stays, also for pages that save a whole list at once. The page remembers the `row_version` of each row it read. If one changed row has a newer version, nothing is saved and "Someone else changed this. Reload and try again." shows. Only one copy of the app runs today, but sharing over a network is planned for later. TASK-021 part 2 adds this to `ClassStore`, with TEST-231.
- **A key file that Windows does not allow the app to read:** its message also says to ask the computer person to check the permission, in the same words as the message for the data file. TASK-017 part 2 adds this.
- There are now 231 tests.

### DEC-48: Notes from PR 25
Decided by the Senior Developer, 25 December 2026, answering the QA Tester. PR 25 does not change for these.

- **BUG-115** (one missing test for the problem report) and **BUG-117** (the keyboard loses its place after a report is made) go in TASK-021 part 2, with the test and the fix in the QA verdict on PR 25.
- The general rule from BUG-117, for every page: when the app switches off the button that has the keyboard, it puts the keyboard on the next sensible box or button when the work ends.
- There are still 231 tests.

### DEC-49: Holidays, and the other choices in PR 28
Decided by the Senior Developer, 25 December 2026, answering the Coder on TASK-021 part 2.

- **Holidays:** an admin can add, change and remove them, like the principal. BUSINESS_RULES.md section 12 already lets an admin set the weekly days off, and an admin runs attendance (N-18). Holidays were missing from that section by mistake. The question about days that are already marked, and the history row, are the same for both roles. This changes PR 28, and TEST-057 covers it.
- **Paper for 80mm receipts:** paper of 71.5 to 85 mm with at least 71.9 mm that can be printed is accepted, because some printers call 80mm paper 72 mm. The real printer is tested in TASK-079.
- **Rename and Remove** save at once, and ask for Save first if the page has unsaved ticks. Accepted.
- **No "someone else changed this" check** for single settings, or for the one save right after a list could not be read again. Accepted for the first version, because only one copy of the app can run. It must be looked at again before the app is shared over a network.
- Leaving holidays out of the attendance percentage belongs to the attendance tickets.
- There are still 231 tests.

### DEC-50: Notes from PR 26 and PR 27
Decided by the Senior Developer, 25 December 2026, answering the QA Tester and the Coders on TASK-024 and TASK-017 part 2.

- **Main contact:** must have a phone number, when a student is admitted and after every edit. Otherwise saving is refused with "The main contact needs a phone number." Fee reminders and the unpaid list use this phone.
- **TEST-064 is corrected.** It did not agree with RULE-36, which warns about a shared phone only when the first name is also the same. Twins with different first names are not duplicates. The app suggests them as brother and sister instead.
- **Typed phone numbers:** dashes, dots and brackets are removed too, and 91 in front of 10 digits is removed even without the plus. Staff often paste numbers like this. The result must still be exactly 10 digits. RULE-36 now says so.
- The three points above change PR 26. The Coder's other readings there are accepted, with the limits from BUG-090 and BUG-092.
- **Locking while a Windows file or print box is open** is accepted. The app cannot see typing in those boxes. Nothing is lost, and the login or PIN brings the work back.
- **The login on a real PC:** TASK-017 can be Done without it. The 8 steps are TEST-232, in TASK-051, and may not stay NOT TESTED there. They should be tried soon after PR 27 is merged, with a made-up school from `tools/TestSchool`. The Senior Developer prepares a test copy for the Product Owner.
- The other choices in PR 27 are accepted: one password box with **Show**, only the school name on the login card for now, and the new words.
- There are now 232 tests.

### DEC-51: Notes from the reviews of PR 26 and PR 28
25 December 2026. Asked by the Product Owner, and decided by the Senior Developer.

- **A hidden subject added again as the other kind** (main or activity) is refused, and nothing is saved. The message is "Dance was used before as a main subject. Add it as a main subject, or use another name." (or "as an activity" both times, the other way round). Changing the kind would change old results, because main subjects count in the average and activities do not.
  - This makes DEC-45 exact: a wrong kind is put right by removing and adding again only if the subject was never used.
  - The Coder adds it to PR 28, and TEST-228 covers it.
- **`pc.json` and a second Windows user:** the installer gives every Windows user the right to change files in the `SchoolManager` folder itself, and everything inside inherits it, `pc.json` included. The app replaces `pc.json` by writing a new file beside it, so the right on the file alone would not be enough. TASK-050 builds this, and TEST-197 now changes a printer setting as the second user.
- **Phone numbers:** the 10 digits left after cleaning may not start with 0. A number typed with two zeros in front was accepted with a digit missing. **File names of added documents** are cleaned as in RULE-44. TASK-041 does both, with TEST-233, before the first screen where they are typed.
- There are now 233 tests.

### DEC-52: Boxes are off while a page saves
Decided by the Senior Developer, 25 December 2026, after the QA Tester's last note on PR 28.

- On every page, the boxes that belong to a button are switched off while that button's save runs, and the keyboard comes back afterwards (DEC-48). So nothing typed in that moment is lost.
- **Add holiday** does not do this yet. TASK-022 fixes it, because it works on the Settings pages next. PR 28 does not change.
- There are still 233 tests. The Gallery check for the Calendar page covers it.

### DEC-53: Fee setup details for TASK-022
Decided by the Senior Developer, 25 December 2026, answering the Junior Developer's questions.

- **Terms:** a term fee has 2, 3 or 4 equal terms, counted from the first month of the school year. Each is due in the first month of its term. A once-only fee is due in the first month of the school year.
- **One choice for each fee type:** how often, the due day, and all students or new students only are the same for every class in that year. Only the amount differs by class.
- **Streams:** a plan is for exactly one class and stream, and "no stream" counts as its own. There is no fallback. The grid shows a row for every class and stream that has a section this year, and for any other that already has amounts, so no missing amount is hidden.
- **Once any student has a fee from a plan,** the school cannot change how often it is charged or who pays it, and cannot empty its amount. The amount and the due day can change:
  - Only due dates after today change. Earlier ones stay as they were, so a student who joins late gets the amounts that applied in those months.
  - A due date never moves to today or earlier. That month keeps its old date, so nobody is suddenly late.
  - The plan and the unbilled fees change in one transaction (TASK-025).
- **Amounts added during the year:** a student who already has fees gets the new fee only for due dates after today. A student with no fees yet gets everything in RULE-24. TASK-025 builds this.
- **Hiding a fee type** is refused while it has amounts in an open school year. Copying from last year leaves hidden types out.
- **Fixed types:** Previous dues, Late fine and Bounce charge cannot be moved, renamed or hidden. Transport can be moved in the order, because it takes part in the split, but it has no column in Class amounts. Its amount comes from the bus stop in Stage 3.
- **Sibling discount:** two percentages, for the 2nd child, and for the 3rd child and later. The choice for when the older child leaves (`fees.sibling_leaves`) is on the same tab.
- **Accountant:** opens Settings and sees only the Fees section, without being able to change it. No other role gains anything.
- **New tab "Other rules" in UI-20:** three settings had no page after setup: the mid-year joiner choice, the accountant's limit and the bounce charge. TASK-022 builds the tab.
- What a student pays for a term that began before they joined is DEC-54.
- There are now 236 tests, with TEST-234 to TEST-236.

### DEC-54: Joining in the middle of a term
Chosen by the Product Owner, 25 December 2026.

- With the setting "from the joining month", a student pays the **full fee for the term they join in**, and every later term. Terms that ended before they joined are not charged.
- That term's fee is due on the joining day if its own due date has passed (DEC-32).
- Example: terms start in April, August and December. A child who joins on 15 May pays the April term in full, due 15 May.
- TASK-025 builds this, with TEST-237. There are now 237 tests.

### DEC-55: Notes on the backup page (PR 29)
Decided by the Senior Developer, 25 December 2026, answering the Junior Developer's hand-over note.

- **A failed USB copy** shows its message on the Backup page, and does not turn Home red. The red message on Home is only for a daily backup or **Back up now** that failed. A failed copy never counts as the last USB copy, so the USB reminder still comes on time.
- The other six readings in that hand-over note are accepted too.
- PR 29 does not change. There are still 237 tests.

### DEC-56: Users page and Switch on (PR 31)
Decided by the Senior Developer, 25 December 2026, answering the Junior Developer's questions.

- **Users** is the last tab in Settings, for the Principal and Admin.
- **Switch on** is added for a switched-off user, so a wrong press can be put right and a person who comes back keeps the same login and history.
  - Whoever may switch a user off may switch them on: an admin only for the clerks' logins, and the principal for everyone.
  - It makes a new password, shown once and changed at the next login. The old password stops working. It is written to the history.
  - The question before **Switch off** no longer says that it cannot be undone.
- The other choices in the hand-over note are accepted: nobody switches off their own login or changes their own role, the last active principal keeps that role, and an admin sees principals only to reset a password, and no other admins.
- The Coder adds this to PR 31. There are now 238 tests, with TEST-238.

### DEC-57: Notes from the first review of PR 29
Decided by the Senior Developer, 25 December 2026.

- **Restoring when the data is damaged:** the window opens in this PC's own backup folder and the user picks the file. This is what "offers to restore the latest good backup" in ARCHITECTURE.md section 6 means. The app cannot read the chosen backup folder then, because that setting is inside the damaged data.
- **BUG-133 (P3)** is fixed in TASK-050. A running USB copy, and its last message, are kept outside the page, so leaving the page never hides a failure.
- **BUG-135 (P3)** gets its missing test in TASK-050 too.
- There are still 238 tests.

### DEC-58: Notes from the last review of PR 29
Decided by the Senior Developer, 25 December 2026.

- TASK-047 is Done. PR 29 passed QA and was merged.
- **BUG-137 (P3),** a missing test for a backup folder that cannot be read, goes in TASK-050 beside BUG-135.
- **TEST-125, 126, 217 and 219** passed their automatic parts, but still need a real USB stick, a real restore and two real PCs. They must pass before the Stage 1 gate, TASK-051.
- There are still 238 tests.

### DEC-59: Two choices on the fee setup page (PR 30)
Decided by the Senior Developer, 25 December 2026, answering the Junior Developer's hand-over note.

- Once students have a fee from a plan, a change that can reach no later due date is refused with a message, instead of saving nothing.
- **Copy from last year** fills the boxes it has amounts for, and leaves the other boxes as they are. Nothing is kept until **Save**.
- PR 30 does not change. There are still 238 tests.

### DEC-60: Notes from the reviews of PR 30
Decided by the Senior Developer, 25 December 2026.

- **BUG-102's fix is right:** if one class cannot take the new due day on any later date, the whole save is refused, the new amount included. The user can then save the amount alone.
- **BUG-104 (P3)** goes in TASK-025. When day 31 cannot be used only because the month left is shorter, the message ends with "Enter 30 instead." (or the last day of that month). It is still refused, because a fee type must have one due day for every class.
- **The number shown must be the number changed.** The count of unbilled fees before a save, and the save itself, choose the fees with the same code. TASK-025 does this for class amounts, and TASK-026 for the sibling discount.
  - If the oldest child has left and the school keeps the discount until the year ends, the younger children still count (RULE-02).
- PR 30 does not change. There are still 238 tests.

### DEC-61: Fee creation details for TASK-025
Decided by the Senior Developer, 25 December 2026, answering the Junior Developer's questions.

- **Opt out of a fee** is for the principal only, because it lowers what a student owes.
- **Previous dues:** for a student already in the app, only the principal can add or correct them. While a student is being imported, whoever may import (UI-13) also saves the previous dues in the sheet, in the same transaction.
- **Changing class:** unbilled fees of the old class are cancelled, and the new class's fees are made. Billed fees stay.
  - If nothing is billed yet, everything in RULE-24 is made again. If something is, only fees due after today are made.
  - A month already billed for a fee type in the old class is never charged again in the new class.
- **Correcting the admission date:**
  - To a later date: unbilled fees that no longer fit are cancelled. A billed fee stays owed, and the principal can use a discount.
  - To an earlier date: the missing months are made, due on the day of the correction, so nobody is suddenly late.
- **Saving class amounts** also makes the missing fees of that class's students, by DEC-53. If there are any, the question adds "It also makes 40 new fees."
- **"Finish setup first."** stops an admission while `fees.start_date` is empty. It stops saving class amounts only if there are enrolled students.
- **GST** is worked out on new and changed fees. A changed GST rate changes the unbilled fees it counted.
- **Paid towards:** a fee with any line on a valid receipt counts as billed, even if the money was refunded later.
- There are now 239 tests, with TEST-239.

### DEC-62: A principal is told after Switch on too (PR 31)
Decided by the Senior Developer, 25 December 2026, as the QA Tester recommended.

- When another principal switches a principal on again, the history gets a password reset line as well as the switch on line. So that principal is told at the next login, as after any other reset (DEC-33).
- The Coder does this in PR 31, together with the fixes for BUG-139, 141, 143 and 145. TEST-238 also covers it.
- **The Print to PDF test** in Windows CI failed several times on this branch, for a reason not yet known. If it fails again, it gets its own bug number and a place on the task board. It may never be skipped.
- There are still 239 tests.

### DEC-63: Notes from the reviews of PR 31 and PR 32
Decided by the Senior Developer, 25 December 2026.

- TASK-018 is Done. PR 31 passed QA and was merged.
- **BUG-147 (P3)** goes in TASK-023, with the fix and the test in the last QA verdict on PR 31.
- **BUG-110 (P2):** Fee types and Class amounts lose the keyboard after Ctrl+S. It is fixed in PR 32, because Auto-fill had the same fault (BUG-108). The same check covers all three tabs.
- **Auto-fill page:** all seven readings in the hand-over note of PR 32 are accepted. An empty box shares Others, and 0 is a real percentage.
- **A new fee amount and discounts (TASK-026):** when an unbilled fee changes, its discounts are worked out again on the new amount, in the order of RULE-02. A rupee discount stays the same, but is never more than what is left.
- **The Print to PDF tests** now take turns with the other printer tests. The cause of the earlier failures is not proven. If one fails again, the Coder keeps the log and tells the Senior Developer (DEC-62).
- There are still 239 tests.

### DEC-64: A correction never loses a fee (PR 33)
Decided by the Senior Developer, 25 December 2026, after the first review of PR 33. It completes DEC-61.

- **The main rule:** when a correction cancels an unbilled fee and the student still owes that fee type for that period, the fee is made again. If its day has passed, it is due today. This settles BUG-149.
- **Changing class:** if the old class's fee for a month is cancelled and the new class's due day has already passed, the month is charged once, at the new class's amount, due today.
- **A correction that makes an old student a new admission:** the fees for new students only are made too, due today if their day has passed. A fee due before `fees.start_date` is still not made.
- **An opt-out that is undone:** the fee comes back from the period running today, due today if its day has passed. The period is the month, the term, or the whole year for a once-only fee. Earlier periods are not charged, because the student did not take part then.
- **BUG-151 (P3):** the missing tests are added in PR 33, except number 5 (GST after a discount), which goes in TASK-026.
- There are now 240 tests, with TEST-240.

### DEC-65: A fee type added in the middle of a month
Decided by the Senior Developer, 25 December 2026, answering the QA Tester's question on PR 33.

- The app stays as it is. If a fee type is added during a month, an undone opt-out or an earlier joining day may also charge that student for that month, by DEC-64 and DEC-61.
- It is rare, the fee is shown on the student's page, and the principal can take it off with a discount. A special rule would make the fee code harder to check.
- TASK-025 and TASK-029 are Done. PR 33 and PR 32 passed QA and were merged. There are still 240 tests.

### DEC-66: Late fine details from the first review of PR 34
Decided by the Senior Developer, 25 December 2026.

- **Fees already paid never get a fine from new settings (BUG-112).** If the fees of a due date are paid and no fine was saved, the fine was zero and stays zero.
- **A receipt saves the late fine of every due date it touches,** before its own lines, also when it does not pay that fine. TASK-030 does this, as step 3 of RULE-27. Without it, a paid date would lose its fine.
- **The accountant's limit (BUG-114)** counts a discount or a removed fine in the school year of the fee it belongs to, whenever it is given. A fee with no school year of its own, such as previous dues, counts in the school year in which the discount is given.
- **After a whole fine is removed,** a daily fine goes on growing from the next day while the fees are unpaid (RULE-25).
- **If a discount takes off the last unpaid part,** the fine stops at the day of the last payment.
- There are now 241 tests, with TEST-241.

### DEC-67: Ending a discount, and choices in PR 35
Decided by the Senior Developer, 25 December 2026, answering the Junior Developer's questions.

- **A discount can be ended,** because a wrong one could not be put right before. RULE-03 already says that a cancelled adjustment no longer counts towards the limit. A reason is always needed, and it goes to the history. There are two ways:
  - **End discount** (principal and accountant): it stops for unbilled fees. Billed fees keep it.
  - **Cancel discount** (principal only), for a discount given by mistake: it is also taken off billed fees that are not fully paid. A fully paid fee is opened again only as DEC-68 allows.
- What is taken off no longer counts towards the accountant's limit. The fees are worked out again by RULE-02, and late fines follow RULE-25.
- TASK-026 builds the action in PR 35, with TEST-242. TASK-040 puts the two buttons on the student's Fees tab, beside each discount.
- **A percentage discount that grows with its fee** needs no new approval. The principal made the fee larger, and the discount counts towards the limit for the next one.
- The other choices in the hand-over note of PR 35 are accepted.
- There are now 242 tests.

### DEC-68: Leaving, coming back and cancelled discounts (PR 35 and PR 36)
Decided by the Senior Developer, 25 December 2026, after the first reviews of both.

**Discounts (PR 35)**
- **Cancel discount** is refused for a fee only if the fee is fully paid and a payment on it came after the discount was given. So a 100% discount given by mistake on a partly paid fee can be put right, and a fee that a family paid off at the lower price stays closed.
- What an accountant gave stops counting towards the limit if that person later becomes a principal. This one case is accepted, because the database does not keep old roles.

**Leaving and coming back (PR 36)**
- **Take back** is accepted, for the principal and admin.
- **A wrong "Mark as left"** is undone by a return on the day after the leaving date. Exactly the fees that this leaving cancelled come back, each with its own amount, due today if its day has passed (BUG-116).
- **A student who really leaves** still owes every month or term they attended. A fee is cancelled only if both its due date and its first due date in the class's plan are after the leaving date. So a fee that only a correction made due later is not lost.
- **A fee that is part paid and late** shows "Overdue". The amount paid is beside it.
- The other readings in the hand-over note of PR 36 are accepted.
- There are now 243 tests, with TEST-243.

### DEC-69: Notes from the last review of PR 35
Decided by the Senior Developer, 25 December 2026.

- TASK-026 is Done. PR 35 passed QA and was merged.
- **BUG-157 (P3),** two missing tests for **Cancel discount**, goes in TASK-030, because that ticket makes and saves real receipts.
- There are still 243 tests.

### DEC-70: Details of saving a payment (TASK-030)
Decided by the Senior Developer, 25 December 2026, answering the Coder before the work starts.

- **Earlier receipt date (RULE-05):** only the principal, with a reason, which is kept in the history row. It uses the same permission as changing a receipt's split. A later date than today is always refused. What is due, and the late fines, are worked out as of the receipt date. Every payment already saved still counts, whatever its date.
- **On the screen (UI-14):** the date is today. **Change date** asks for the date and the reason, and opens the principal's approval box when somebody else is logged in. TASK-032 builds it.
- **Closed or earlier financial year:** allowed in the same way. If the financial year of the receipt date has no row yet, the save makes it, in the same transaction.
- **School year on the receipt:** the current one. If the receipt date is before the current school year starts, it is the school year that contains the date, if there is one. A student who has left can still pay old dues, and the receipt shows the last class.
- **Balance still due:** everything due up to the receipt date and still unpaid, with late fines. Later months are not in it.
- **Future months:** ticked by due date, with all the fees of that date in full. They must be the next ones in order. The amount must equal everything due plus the ticked months.
- **GST in a line:** work out the GST for all the money paid on that fee so far, this line included: paid x GST / fee, rounded to a rupee. Take off the GST in the earlier lines that still count. The result is never below 0 or above the line. So the lines never add up to more than the fee's GST, and the line that finishes the fee completes it.
- **A bounce charge** is filled as a regular head of its due date, in the priority order. It never earns a fine.
- **The same request id with other details** (student, amount, date, payment type or lines) is refused. The first receipt is not returned.
- **Wrong clock:** compare with the time of the newest history row, receipt or backup, as the start check does. The time a receipt was saved counts, not its receipt date.
- There are now 244 tests, with TEST-244.

### DEC-71: New admission details, and Excel and Print of lists
Decided by the Senior Developer, 25 December 2026, answering the Coder of TASK-041 and the QA Tester on PR 36.

- TASK-040 is Done. PR 36 passed QA and was merged.
- **Fees card of UI-12:** everyone who can admit a student sees it: the principal, an admin and an admission clerk. It shows only what this class costs for the year. It is a price list for the parent, not money owed. An admin and an admission clerk still see nothing about what any saved student owes or has paid, brothers and sisters included. The action checks the permission to create a student, so the role table does not change.
- **Address** is an optional box in the Student card.
- **A section has no limit on students.** No approved rule sets one, so "a full section" is taken out of TASK-041. A class without a section is still handled.
- **Collect fee** buttons in the student drawer (UI-10), the Fees tab (UI-11) and the success page (UI-12) are added by TASK-032, together with the page they open.
- **Import** on the Students page is added by TASK-042.
- **Excel and Print** on the Students, Receipts and Expenses lists had no ticket. TASK-045 adds them, because the Excel file and the table report exist by then. They follow the filters, and show only for roles with O in the role table.
- There are now 245 tests, with TEST-245.

### DEC-72: Late fine when a receipt has an earlier date (BUG-118)
Decided by the Senior Developer, 25 December 2026, answering the QA Tester and the Coder on PR 34. It completes DEC-70.

- The late fine is worked out as of the receipt date. If a fee of the same due date already has a payment with a later date, it is worked out for the day of the latest such payment. That fee was still unpaid until then, so the fine was still growing (RULE-25).
- Example: due 10 December, 5 days of grace, ₹10 a day. Tuition is paid on 24 December. Then transport gets a receipt dated 20 December. The fine is ₹90, not ₹50.
- Once all the fees of the date are paid, the fine stays fixed, also when the fine settings change.
- PR 34 fixes it with its own test. TASK-030 tests it again with real receipts. There are now 246 tests, with TEST-246.

### DEC-73: The setup wizard starts before the public key arrives
Decided by the Senior Developer, 25 December 2026, on the suggestion of the Coder. It changes the start time in DEC-35. The rest of DEC-35 stays.

- TASK-027 is Done. PR 34 passed QA and was merged.
- **TASK-023 is done in two pull requests.** Only the second one waits for the Product Owner's public key and test licence key.
- **Part 1, now:** the 10 steps, saving after each step, the recovery sheet and codes, the Licence section in Settings, the new `LicenceUse` entries, and BUG-054 and BUG-147. The public key is passed in, so the checks use a pair made inside the test, as `LicenceTests` does. Such a pair is never saved, printed or put on GitHub.
- `AppPublicKey` stays empty in part 1. So the real app refuses every key, and nobody can pass step 1. There is no way around it for testers, hidden or not.
- **Part 2, when the text arrives:** the real public key, the block on saving without a valid key, TEST-212 and TEST-213. The block comes last, because with an empty public key it would stop all saving.
- TASK-023 is Done only after part 2. TASK-050 waits for it.
- **TASK-037** uses `WorkOut` for late fines, because `v_student_dues` shows a saved fine as it was saved (QA note on PR 34).
- There are still 246 tests.

### DEC-74: Notes from the review of PR 37 (New admission)
Decided by the Senior Developer, 25 December 2026, answering the Coder and the QA Tester.

- TASK-041 is Done. PR 37 passed QA and was merged. TASK-042 is Doing.
- **BUG-159, BUG-161, BUG-163 and BUG-165 (all P3)** go in TASK-042, in their own commit before the import, each with its test.
- **BUG-163:** Ctrl+N is handled in one shared place. A page names its "new" button, and the key presses it when it is shown and on. The Users page uses the same way. Later pages get it too.
- **The Coder's 8 readings are accepted.** The ones that matter to users:
  - The Fees card shows one line for each fee type with the year's total, then the first due date and its amount.
  - The admission number cannot be typed. If somebody else saves first, the student gets the next number.
  - A student who has left is also suggested as a brother or sister. Staff decide.
  - A class without fees gives a warning, and the student can still be admitted. The fees are made when the class's amounts are saved.
  - Documents are added in the profile, not on this page.
- **Admission numbers after an import:** the app goes on after the highest imported number that has only digits. Otherwise it would start at 0001, and could give a new student the number of an old one who is not in the file (RULE-17). The check page says it before the import: "New students will get numbers from 5001." TASK-042 builds and tests it.
- **Real PC:** no automatic check goes from the screen to the real data in one run. TEST-247 in TASK-051 does one admission by hand. There are now 247 tests.

### DEC-75: Linking brothers and sisters who are already in the school
Decided by the Senior Developer, 25 December 2026, answering the Coders on PR 39 and PR 40.

**The gap.** The sibling discount is automatic (Q-20), but until now only New admission could link brothers and sisters. A school that imports its students would give no sibling discount at all, and a forgotten link could not be put right.

- **TASK-042 is done in two pull requests.** PR 40 is part 1 and does not change for this. Part 2 builds the points below, after PR 39 and PR 40 are merged. TASK-042 is Done after part 2.
- **In the import (UI-13):** the check page lists the students who have the same parent phone, in the file and in the school, as groups. Each group has a tick box, and **Tick all** ticks every group. Nothing is ticked at first, because a phone can belong to a hostel or a neighbour. The ticked groups are linked in the same transaction, before the fees are made. So the first fees already have the discount.
- **In the profile (UI-11), Details tab:** a **Brothers and sisters** list with **Link** and **Remove**, for everyone who can edit a student. **Link** finds a student by name, admission number or phone, and shows those with the same phone first. If both already have brothers and sisters, the two groups become one, after a question that names them all.
- **Fees:** a link or a removal changes only unbilled fees, as for every other change (RULE-02). For a month already billed, the principal can give a manual discount. Removing somebody by hand stops the discount from the next unbilled fee, whatever `fees.sibling_leaves` says, because that setting is for a child who leaves the school.
- **History:** each link and each removal is one history row for each student whose group changes.
- **Setup, step 10 (UI-03):** part 2 also switches on **Import students** and **Add a student**. **Try Practice mode** is switched on by TASK-048.
- **Accepted:** the Coders' other readings in the reports of PR 39 (choices 1 to 8) and PR 40 (points 1 to 8).
- There are now 249 tests, with TEST-248 and TEST-249.

### DEC-76: Notes from the reviews of PR 38, 39, 40 and 41
Decided by the Senior Developer, 25 December 2026, answering the QA Testers and the Coders.

**Setup (TASK-023)**
- Part 1 is merged (PR 39). BUG-167, BUG-169 and BUG-171 go in one small pull request now, because they do not need the public key.
- **A password forgotten between steps 4 and 5:** the login that setup shows gets **Start setup again**. It works only while step 5 is not finished, `password.json` and `recovery.json` do not exist, and there are no students, fees or receipts. The app asks first: "This removes the school's details and the login you made. Nothing else has been saved. Start setup again?" Then it removes the unfinished data and goes back to step 1. After step 5 it is never offered, because the printed reset code works then. It is in the same small pull request.

**Installer (TASK-050), in two pull requests**
- **Part 1, now:** everything except making the real setup file: the Inno Setup script, the folders and permissions, update and uninstall, the build script with its check of the public key, and BUG-133, BUG-135 and BUG-137. The checks may compile the script straight into a temporary folder. That file is never kept or given to anyone. The build script itself still stops while the public key is empty, with no switch around it.
- **Part 2,** after TASK-023 part 2: the real setup file, and TEST-130, TEST-131 and TEST-197 on real PCs.

**Saving a payment (TASK-030)**
- TASK-030 is Done. PR 38 passed QA and was merged. The 8 choices in its report are accepted.
- **TASK-032:** fixes BUG-120 (a receipt date before the year 2000 is refused in plain words). Future months can be ticked only in order. The page takes a new request id as soon as anything on it changes, the reference included. Only a repeat of the very same press keeps the id.
- **TASK-036** tests the GST of a payment made after a part refund (TEST-251).

**Real receipts (TASK-031)**
- The Senior Developer looked at the receipt pictures of PR 41 and approves them for the tests. The Product Owner can still ask for changes. The choices in its report are accepted, except number 2.
- **A reprint keeps the language of the first print,** because a reprint always matches (RULE-27). The snapshot saves whether Hindi names were on. TASK-032 adds this, before any real receipt exists.
- **A reprint of a bounced receipt** says BOUNCED where a cancelled one says CANCELLED. TASK-035 adds it.

**Import (TASK-042)**
- **The next admission number (DEC-74)** counts every number in the file that has only digits, also in the rows with problems. Otherwise a new student could get the number of a row that is corrected later. Part 2 does this, so that PR 40 is not held up.
- A very large file that is refused slowly can wait.
- There are now 251 tests, with TEST-250 and TEST-251.

### DEC-77: Receipts merged, letters that can be printed, and updating before setup is finished
Decided by the Senior Developer, 25 December 2026, answering the QA Tester on PR 41 and the Coder of TASK-050.

- TASK-031 is Done. PR 41 passed QA and was merged. TASK-032 is Doing.
- **BUG-173 and BUG-175 (P3)** go in TASK-032. There, a receipt longer than one page also repeats the month at the top of the next page when its fees go on, such as "December (continued)".
- **Only English and Hindi letters can be printed** in this version. Letters of other alphabets would print as empty boxes. So names of students and parents with such letters are refused, in the student form and in the import: "Use English or Hindi letters. Other letters cannot be printed." English letters with accents are fine. TASK-042 part 2 builds one shared check. Another alphabet needs its own font later.
- **An update backs up and upgrades at the first start,** as ARCHITECTURE.md section 11 says. Until now nothing did this at a normal start. TASK-050 part 1 adds it. An older app refuses newer data at the start too.
- **An update before step 5 of setup is finished:** there is no backup password yet, so no normal backup can be made. The app copies the locked data file first, then upgrades. If the upgrade fails, the copy is put back. If it works, the copy is removed. This is allowed only under the same conditions as **Start setup again** (DEC-76). In all other cases, no backup means no upgrade (RULE-19). TASK-050 part 1 builds it, before the first upgrade script exists.
- **Checks on GitHub:** the Windows check also runs `.github/scripts/test-installer.ps1` when that file is there, and may take 45 minutes (the limit was 30 minutes until PR 232, DEC-149). The setup files it makes are deleted at the end.
- There are now 253 tests, with TEST-252 and TEST-253.

### DEC-78: "Tick all" in the import, and the next tickets
Decided by the Senior Developer, 25 December 2026, answering the QA Tester and the Coder on PR 44.

- TASK-042 is Done. PR 44 passed QA and was merged. Its 7 readings are accepted.
- **"Tick all" leaves out groups of more than 6 students** (a change to DEC-75). Some schools type one made-up phone, such as 9999999999, for everybody without a phone, and one press would give nearly all of them the sibling discount. The page says: "Groups of more than 6 students are not ticked. Check their phone number first." They can still be ticked by hand.
- **BUG-128 (P3)** and this change go in one small pull request for TASK-042 now, with TEST-254.
- **Two tickets start before TASK-032 is merged.** TASK-034 (Coder B) and TASK-037 (Coder A, after PR 45) first build the parts that do not touch the Collect fee page: the actions, the queries, the slips and the Excel file. Their pull requests go to QA only after PR 43 is merged and taken in.
- **The choices in the reports of PR 43 (1 to 9) and PR 45 (1 to 5) are accepted.** Whether each pull request passes is still for the QA Tester to say.
- There are now 254 tests.

### DEC-79: Tabs on the Fees page
Decided by the Senior Developer, 25 December 2026, answering the Coder of TASK-034.

- UI_GUIDE did not say where Receipts, Cheques and Unpaid fees open from. The menu item **Fees** gets tabs: **Collect fee** (shown first), **Receipts**, **Cheques** and **Unpaid fees**. Each tab comes with its own ticket. Until then it is not shown.
- The tabs stand in the line of the page's title, so that Collect fee loses no height at 1366 x 720 (TASK-032).
- Leaving Collect fee with something typed asks first, as when leaving any page with unsaved work.
- Alt+F and every **Collect fee** button go straight to the first tab.
- TASK-034 builds the tabs. TASK-037 and TASK-035 add theirs. There are still 254 tests.

### DEC-80: Notes from the merges of PR 43, 45 and 46
Decided by the Senior Developer, 25 December 2026.

- TASK-032 is Done. PR 43 passed QA and was merged. PR 45 (TASK-050 part 1) and PR 46 (TASK-042) are merged too. TASK-033 is Doing.
- **BUG-183 (P3),** a missing test for the copy before an upgrade, goes in TASK-050 part 2.
- **An upgrade that fails and is tried again** makes a new full backup each time. TASK-050 part 2 keeps the backup that was already made, if the data has not changed since.
- **PR 43 was merged while its last check was running,** and without PR 46 in it. QA tested both together on Linux, and all tests passed. The Senior Developer starts the Windows check on `main` by hand after such a merge.
- There are still 254 tests.

### DEC-81: A payment that is undone after the student left
Decided by the Senior Developer, 25 December 2026, answering the QA Tester and the Coder on PR 47.

- TASK-034 is Done. PR 47 passed QA and was merged. Its 9 choices are accepted. TASK-035 is Doing, and also fixes BUG-185 and BUG-187.
- **The case:** a student pays ahead and leaves. Then the receipt is cancelled, or its cheque bounces. The months after leaving would become unpaid, although RULE-24 says that a student who left does not owe them.
- **The rule:** when a receipt of a student who left is cancelled or bounces, the app applies the leaving rule again, in the same transaction. The fees that this makes unpaid are cancelled as "Left school" if both their due date and their first due date in the class's plan are after the leaving date (DEC-68). It uses the same code as **Mark as left**. Fees of the months the student attended are owed again.
- If the student is taken back later, these fees come back with the others that the leaving cancelled.
- A bounce charge is still owed. It is not a fee for a month.
- **A refund** does not use this rule. There, the principal chooses **Fee cancelled** or **Due again** for each line.
- There are now 255 tests, with TEST-255.

### DEC-82: Unpaid fees, a changed split, and what an admin sees in the history
Decided by the Senior Developer, 25 December 2026, after the reviews of PR 48 and PR 49.

- TASK-037 is Done. PR 48 passed QA and was merged. Its 8 choices are accepted. TASK-043 is Doing, and also fixes BUG-130.
- **The Excel phone list says when a student left,** in a column of its own with the leaving date. Otherwise staff may write to the parents as if the child still came to school. The reminder slip does not say it. TASK-043 adds the column.
- **TASK-033:** the 6 choices of PR 49 are accepted. The reason box stays right above the footer and does not scroll. UI-14 said both.
- **BUG-189 (P3),** the setup check that failed once on Windows, goes in TASK-046: `SettingsCheck.Until` stops with a clear message when its time is over. The check is never skipped.
- **History (TASK-046):** an admin can open the history, but the role table gives an admin no access to fees, receipts, expenses, salaries and settings marked P. So for such rows an admin sees who, when and what kind of change, but not the values: "Only the principal can see the details." The query leaves the values out, not only the screen.
- There are now 256 tests, with TEST-256.

### DEC-83: Cheques merged, and details of refunds
Decided by the Senior Developer, 26 December 2026, answering the Coder of TASK-036.

- TASK-035 is Done. PR 50 passed QA and was merged. Its 8 choices are accepted.
- **BUG-132 and BUG-134 (P3)** go in TASK-036.
- **Refunds (TASK-036):**
  - The refund date is today. An earlier date cannot be chosen, because the cash leaves the drawer today.
  - The page opens from **Refund** in the receipt's drawer. Only the principal sees it, and there is no approval box for others.
  - The voucher prints in this PC's receipt layout. It can be printed again from the drawer and then says DUPLICATE.
  - While the PC's date looks wrong, no refund is saved (RULE-23).
  - The same press twice gives one voucher.
  - A refund cannot be undone, so the page asks once before it saves, with the amount and the student's name.
  - A cash refund is refused on a day whose cash count is closed (RULE-30). TASK-039 checks the same for every other kind of entry.
- There are still 256 tests.

### DEC-84: Quick search, and two tickets that start in parts
Decided by the Senior Developer, 26 December 2026, answering the Coder and the QA Tester on PR 51.

- The 7 choices of PR 51 (TASK-043) are accepted. **F1** gets its key together with its help pages, in TASK-079.
- **BUG-191 and BUG-193 (P3)** go in TASK-045 part 1, so that PR 51 needs no new check.
- **TASK-045 (reports) is done in two pull requests.** Part 1 starts now: the report page, the one table layout, the Fees reports without refunds, the Students reports, and **Excel** and **Print** on the Students and Receipts lists. Part 2 comes after TASK-036 and TASK-039: refunds, the daily book, the expenses, and the Expenses list. TASK-045 is Done after part 2.
- **TASK-048 (Practice mode) is done in two pull requests as well.** Part 1 can start now: the sample school from code and `practice.db` with its own key, so that a real backup never contains it. Part 2 comes after TASK-044: the way in, the PRACTICE bar, **Reset practice data**, and the setup wizard's button. Coder C takes part 1 after TASK-046.
- **Why:** the refunds, the daily book and the cash count can only be built one after another. Without parts, two Coders would wait.
- There are still 256 tests.

### DEC-85: The practice school
Decided by the Senior Developer, 26 December 2026, answering the Coder of TASK-048 part 1.

- **Its date:** the practice school starts on 24 December 2026 on the day it is made, and moves on one day for each real day. The PC's own date is used only to count those days.
- **What it holds:** part 1 fills what the app can show: classes, students, fees, bus fees, discounts, fines, receipts and cheques. Bus fees may be written straight into their tables until Stage 3 has its own actions. Each later ticket that adds a kind of record (refunds, daily book, staff, attendance, exams) also adds its lines of TEST_PLAN.md section 4 to the sample school. If TASK-036 is merged before this part, this part adds the refund. If not, TASK-038 adds it.
- **Class 2 has a third section, C,** because Meera Nair is in it.
- **Logins:** one user for each role, all with the same known practice password and PIN. They work only in the practice school.
- **Its key** is kept apart from the school's keys. If the practice school cannot be opened, or the app is newer, it is made again. This may only ever remove `practice.db` and its own files, never the school's file.
- **Backups:** none can be made of a practice school, and one is refused at restore.
- The large set of 5,000 students is made in TASK-051.
- There are still 256 tests.

### DEC-86: Exam months of the sample school, and the History page
Decided by the Senior Developer, 26 December 2026.

- TASK-043 is Done. PR 51 passed QA and was merged.
- **The sample school's Exam fee is due in April, August and December.** TEST_PLAN.md section 4 said June, September and December, which three equal terms from April cannot give (DEC-53). The named amounts for December do not change.
- **TASK-046:** the 5 choices of PR 52 are accepted. The History tab is in Settings, just before Users.
- There are still 256 tests.

### DEC-87: Late fines after a refund, and the History page merged
Decided by the Senior Developer, 26 December 2026, after the reviews of PR 52 and PR 53.

- TASK-046 is Done. PR 52 passed QA and was merged.
- **BUG-144 (P3),** the screen check of the History page that sometimes fails by chance, goes in TASK-048 part 1.
- **TASK-036:** the 6 choices of PR 53 are accepted. BUG-195 (missing tests) is fixed in PR 53.
- **Late fine after "Due again":** it is worked out from the old due date, as if the fee was never paid. A bounced cheque and a cancelled receipt already work this way. If the school does not want the fine, the principal can remove it.
- **The refund page says so:** when a line is set to **Due again** and the school has a late fine, one line of text says "This fee will be unpaid from its old due date, so a late fine can be added."
- There are still 256 tests.

### DEC-88: Refunds merged, and the order of the next tickets
Decided by the Senior Developer, 26 December 2026, after the merge of PR 53.

- TASK-036 is Done. PR 53 passed QA on its latest commit and was merged.
- **Next in line:** TASK-038 (daily book and expenses) can start now. TASK-039 waits for TASK-038, and TASK-044 and TASK-045 part 2 wait for TASK-039. TASK-048 part 2 waits for TASK-044.
- **TASK-023 part 2 and TASK-050 part 2** still wait for the Product Owner's public key and test licence key (DEC-35, DEC-73, DEC-76).
- There are still 256 tests.

### DEC-89: The signing key has arrived, and an intermittent screen check
Decided by the Senior Developer, 26 December 2026.

- **The Product Owner made the signing pair (DEC-35)** and sent only the public key and the test licence key. The private key was not shared. Issue 57 is closed.
- **Public key** (safe to put in the app; for `LicenceKey.AppPublicKey` in TASK-023 part 2):
  `MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEmlJ3tMz9CUpfY8Wyk9LUKtSW9Ew6fovH3ZlcS6qy7tz0nCSdjVzra6Cy/lZtn206U8XOeoC4KgM52riYujkY2Q==`
- **Test licence key** for the name "School Manager Test School" (the one exception to keeping keys out of GitHub, DEC-35; for TEST-212 and TEST-213):
  `AVNjaG9vbCBNYW5hZ2VyIFRlc3QgU2Nob29s.P5isBZtsj4En5-8gvGelfgUgeR9mk9jZJ1OEz5bfD8o5myDcXSK3dzMhem7js105kbx2k6-jZS4bvTHTDE4whw`
- **TASK-023 part 2 can start now,** and **TASK-050 part 2** follows it. If the test licence key does not verify against the public key, the Coder stops and tells the Senior Developer. Nobody asks for the private key.
- **TASK-045 part 1 (PR 54):** the Auto-fill Gallery check failed once on Windows with "saving from a box lost the keyboard", and passed on the next commit with no change to it. It is treated as **P2** until the cause is known (BUG-110 is the precedent). Coder A repeats the check in a loop and finds out whether the app or the check is at fault. A missing wait in the check makes it P3, fixed like BUG-144. A real loss of the keyboard is fixed in the app. The QA Tester gives it its BUG number.
- There are still 256 tests.

### DEC-90: Password reset without a licence key, and a time zone check
Decided by the Senior Developer, 26 December 2026, answering the Coder of PR 60 and the QA Tester of PR 55.

- **Password reset without a valid licence key works.** RULE-16 lets logging in work without a key. A user who forgot the password cannot log in without a reset, so the reset is part of logging in. The reset code is still needed, and it is still a single-use code. This is a reading of RULE-16, not a new rule, and RULE-16 does not change.
- **BUG-197 (P2, PR 55)** is fixed in the code. The regression check is one more Linux step in `ci.yml` that runs only the sample school tests with `TZ=America/Los_Angeles`, because a test cannot change the PC's time zone. The Planner adds it after PR 55 is merged, and it is skipped on branches without that test file.
- There are still 256 tests.

### DEC-91: What works without a licence key (PR 60)
Decided by the Senior Developer, 26 December 2026, answering the QA Tester on PR 60. RULE-16 and DEC-90 do not change.

- **A new Recovery Key** works without a key. It keeps backups usable, and it saves no school record.
- **Choosing the backup folder** works without a key. RULE-16 says backing up always works, and a school whose old folder is gone could not back up otherwise. Only the backup folder setting is allowed. Every other setting is still refused.
- **Resetting another user's password** is refused without a key. It changes who can use the school's data. The user who forgot their own password still resets it with the code (DEC-90).
- **Printing a saved receipt or refund voucher again** works without a key (BUG-158). It saves nothing.
- **BUG-154 (P1), BUG-156 (P2), BUG-158 (P2) and BUG-160 (P2)** are fixed in PR 60, with the QA Tester's tests: every action is run once without a key and the database must not change. **BUG-162 (P3)** is fixed there too, with a read that failed not being kept.
- There are still 256 tests.

### DEC-92: The daily book (PR 58)
Decided by the Senior Developer, 26 December 2026, answering the QA Tester on PR 58.

- **Expense dates (BUG-174):** an expense date can be no earlier than the start of the previous financial year, and the day box stops at the year 2000. No rule sets this. It keeps a mistyped year out of the records.
- **Opening cash after a day that was never counted,** and **what the UPI, card and bank totals include,** change RULE-30 and how the school's money is shown. They wait for the Product Owner (Issues 63 and 64). PR 58 follows RULE-30 as it is written. Only TASK-039 follows the answer to the first.
- **BUG-170** must be fixed before TASK-039 is Done, and the code of PR 58 already refuses to cancel a cash entry after the day is counted.
- There are still 256 tests.

### DEC-93: Reports, part 1 merged
Decided by the Senior Developer, 26 December 2026, after the reviews of PR 54.

- **TASK-045 part 1 is merged** (PR 54, QA PASS on 6bf83f3). TASK-045 is Done only after part 2. **BUG-146 (P2),** the keyboard lost after a save, is fixed in `KeyboardPlace.Return`. BUG-191 and BUG-193 are fixed too.
- The 9 choices of PR 54 are accepted. The discounts and removed fines report is for the principal only, because it is about the staff.
- **Unpaid fees says when a student left.** The report shows a "Left on" column with the leaving date, on the screen, in Print and in Excel, for the same reason as the phone list in DEC-82. The reminder slip does not say it. This goes in TASK-045 part 2.
- **BUG-148, BUG-150 and BUG-152 (all P3)** go in TASK-045 part 2, before the stage gate. They may be fixed earlier in a small pull request.
- There are still 256 tests.

### DEC-94: The daily book merged, and two choices of the Product Owner
Decided by the Product Owner on 26 December 2026 (Issues 63 and 64), and recorded by the Senior Developer.

- TASK-038 is Done. PR 58 passed QA and was merged.
- **Opening cash carries forward.** Opening is the last counted amount plus all cash in and out on the days since that count. A day that was never counted loses nothing. RULE-30 says so now. Counts made every day give the same result as before.
- **UPI, card and bank show three lines:** received, paid out (refunds and expenses paid that way) and net. Cash keeps its one expected-cash figure. RULE-30 says so now.
- **Both changes go in TASK-039,** which can start now. PR 58 followed the old words. TASK-045 part 2 uses the same three lines in the daily collection against the daily book (TEST-121).
- There are still 256 tests.

### DEC-95: Home screens in two parts
Decided by the Senior Developer, 26 December 2026.

- **TASK-044 is done in two pull requests,** because the three home screens mostly need nothing from the cash count. Part 1 can start now: the screens, `HomeQueries`, the 14-day bars, "Needs you", and every number that does not need the cash count of TASK-039. Part 2 comes after TASK-039: the counted cash and the "day not counted" lines. TASK-044 is Done after part 2.
- **TASK-048 part 2** still waits for TASK-044 to be Done.
- There are still 256 tests.

### DEC-96: Counted days and cancelling (PR 67)
Decided by the Senior Developer, 26 December 2026, answering the Coder of TASK-039.

- **Cancelling a cash receipt while today is counted is refused, also for the principal.** RULE-28 says the cancelling shows on today's cash book, and RULE-30 and DEC-83 refuse every new cash entry on a counted day. So the principal reopens today first, with a reason. A receipt from an earlier counted day can still be cancelled by the principal, because its reversal lands on today. The two rules fit together, and RULE-28 does not change.
- **Back-dated cash entries:** a new cash entry is refused for any date on or before the latest closed count, not only for the counted date itself. Otherwise the money is in no expected total. The principal reopens the latest count to enter it. This goes in PR 67 or a small pull request after it.
- There are still 256 tests.

### DEC-97: Reports part 1 follow-up, and the home screens
Decided by the Senior Developer, 26 December 2026.

- **PR 65 is merged.** BUG-148, BUG-150, BUG-152 and BUG-201 are fixed, and the "Left on" column is in Unpaid fees (DEC-93). **BUG-203 (P3),** the keyboard lost when Print finds no rows, goes in TASK-045 part 2.
- **TASK-044 part 1 (PR 68):** today's receipts show a Time column, as UI-05 draws it. The time comes from the receipt's `created_at`, shown in the PC's time. The admin's Home stays as it is, because UI-05 to UI-08 name no home for the admin. Nothing is built for it in this ticket.
- There are still 256 tests.

### DEC-98: The setup wizard is Done
Decided by the Senior Developer, 26 December 2026, after the merge of PR 60.

- **TASK-023 is Done.** PR 60 (part 2) passed QA on its latest commit and was merged: the real public key, the block on saving without a valid licence key, TEST-212 and TEST-213, and the fixes of DEC-91. The 10-minute finish of the wizard is a person's check at the Stage 1 gate (TASK-051).
- **TASK-050 part 2** (the real setup file) can start now.
- The home screens of PR 68 must work without a licence key: the last admissions are read with a permission that is not a saving action (BUG-196).
- There are still 256 tests.

### DEC-99: Count cash merged, and the real-PC tests of the installer
Decided by the Senior Developer, 26 December 2026, after the reviews of PR 67 and PR 70.

- **TASK-039 is Done.** PR 67 passed QA and was merged. BUG-170 is closed. TASK-044 part 2 and TASK-045 part 2 are no longer held up by it.
- **BUG-205 (P3):** the principal cannot reopen an earlier counted day while a later day is counted. The drawer says "Days up to <date> are counted too. Reopen those first, starting with the latest." This follows DEC-96. The wording of "Cash to bank" on a counted day no longer offers UPI, card, bank or cheque.
- **BUG-207 (P3):** the four behaviours with no test get one test each. BUG-205 and BUG-207 are fixed before the Stage 1 gate, in TASK-045 part 2 or a small pull request.
- **Expenses list (TASK-045 part 2):** the Money report "Expenses by category" is the Expenses list, with Print, PDF and Excel. No new screen.
- **Setup files for real PCs:** CI keeps `artifacts/*.exe` of the Windows check for 7 days, as the artifact `setup-file`. It holds the program and the public key only. The Product Owner uses them for TEST-130, TEST-131 and TEST-197.
- **TEST-130 on real PCs** checks that the update runs, the app starts at the higher version, and all data is there. The Product Owner makes a manual backup first. The backup that the update makes itself happens only when the data layout changes (replaced by DEC-109: every update makes it), and the automatic tests of TASK-050 cover that (DEC-80, BUG-183).
- There are still 256 tests.

### DEC-100: Reports and home screens, part 2 (PR 73, PR 74), and Practice mode
Decided by the Senior Developer, 26 December 2026, answering the QA Tester.

- **TEST-121 compares what the two reports share, and these differences are meant.** The daily collection goes by the receipt date. The daily book never changes a day that has passed. A cancelling shows on the day it is made (RULE-28), and a cheque is on the day it clears (RULE-04). So, for one day:
  - **UPI, card and bank received:** equal, on every day without a later cancelling.
  - **Cash:** the daily collection equals the cash in from receipts less the cash receipts cancelled on that same day. The daily book shows both, as cash in and cash out.
  - **Cheques:** not compared for one day. The daily collection puts a cleared cheque on the date of its receipt, and the daily book on the day it cleared.
  - A receipt cancelled on a later day is still in the daily book of its own day, with the reversal on the later day, and the daily collection leaves it out. None of this is a bug.
  - TEST-121 runs on days without these cases, and PR 73 adds one case for each row above.
- **The three lines of DEC-94** (received, paid out, net) are only compared with the daily collection in TEST-121. The daily collection report itself does not change.
- **TASK-044:** a day counts as "not counted" only if cash moved on it, it is before today, and no later day is counted. Both lists look back 14 days and show the newest three. A counted gap stays under "Needs you" for 14 days, also when its note explains it, because the principal opens it to read the note. No new state is added.
- **Practice mode (TASK-048 part 2):** the way into Practice mode for a school that is set up is a **Try Practice mode** button on the login screen. Leaving Practice mode starts the app again. Printer choices made in Practice mode still change this PC's settings, because they are not school data.
- **BUG-186, BUG-188 and BUG-190 (P3)** are fixed in the documents: the examples added to TEST-106 and TEST-109 (no new tests), the daily book lines in UI-22, and RULE-28. UI-01 now names the Try Practice mode button.
- **BUG-208 (P1)** (the solution does not build with the newest main) is fixed in PR 74 by taking main in. **BUG-213 (P2), BUG-215 and BUG-217 (P3)** are fixed in PR 73, the P2 first.
- **TASK-044 is Done.** PR 74 passed QA and was merged. The way into Practice mode from Home is not needed (DEC-100), so TASK-048 part 2 has nothing left to wait for.
- There are still 256 tests.

### DEC-101: Notes from the Product Owner's tests on a real PC, and the user manual
Decided by the Senior Developer, 26 December 2026, answering the Product Owner's notes.

- **TASK-050, real PCs (Issue 76, closed):** Windows 11 on an ARM virtual machine passed TEST-130, TEST-131 and TEST-197. **Windows 10 22H2 is not tested yet.** TASK-050 stays Doing until it is, and it goes on the final checklist.
- **New admission, the fee line:** the code makes fees from the **later** of the admission month and the school's start month (`fees.start_date`, DEC-32). This is what RULE-12 and RULE-26 already say, and the code (`StudentFees.For`) does it. A student admitted in July to a school that started in April gets fees from July, all overdue if it is now December. A student whose admission date is **before** the school's start month gets fees from the start month, and earlier months are covered by previous dues, which the school enters once. So there is no question for the Product Owner. UI-12 gets one helper line under the Fees card, shown only when the admission month is before the start month. A Coder builds it in a small pull request.
- **The reset sheet shows the principal's username,** so that a school is never locked out by forgetting it. The Product Owner asked for this, and a Coder builds it.
- **The user manual** is `docs/USER_MANUAL.md`, in plain words, written by the Planner. Its Stage 1 draft exists now and is checked against the finished build. Stage 2 and Stage 3 chapters are added when those stages are done. It can be saved as a PDF.
- There are still 256 tests.

### DEC-102: Two finished actions get a screen, and the manual fixes (PR 84)
Decided by the Senior Developer, 26 December 2026, answering the QA Tester on PR 84.

- **BUG-218 (P2):** `PreviousDuesAction` has no screen, so a student added by New admission can never get previous dues, and a wrong amount from the import cannot be corrected (RULE-26). **BUG-220 (P2):** `RemoveFineAction` has no screen either, so RULE-03 and the report of removed fines cannot be used. Both go on the Fees tab of the profile, as part 2 of TASK-040, which is Doing again. TASK-051 depends on TASK-040 for this. The lines are in UI-11. They do not add tests, and they use TEST-110 and TEST-111.
- **Who:** the principal enters or corrects previous dues, until money is paid towards them. The accountant removes a fine up to the limit in Settings. Above the limit the principal enters their password in the same drawer, as RULE-03 says (BUG-226, fixed in DEC-103). The limit counts discounts and removed fines together, for each student and school year. Nothing is left for a later stage.
- **The manual (BUG-222, BUG-224):** it now says that backups already made need the old Recovery Key or their backup password. It uses the real button names, says that a Windows login password is needed, and says to write down the username. The reset sheet shows the username only after the Coder's change, and the manual says so.
- There are still 256 tests.

### DEC-103: Two rulings on Practice mode (PR 81)
Decided by the Senior Developer, 26 December 2026, answering the QA Tester and Coder B on PR 81.

- **The button on Home stays.** DEC-100 said a way into Practice mode from Home is not needed. It was built, it works, and it only starts the practice school, which has its own logins and never touches the real data. It stays as built. The Try Practice mode button on the login screen (UI-01) is still the main way in.
- **Step 1 of setup asks before it clears typed work.** When a school name or licence key is already typed and the person chooses Practice mode, the app asks first: "Going to Practice mode clears what you typed. Go on?" with **Go on** and **Stay**. It asks only when something is typed. "Restore a backup" on the same page does the same, with its own words: "Restoring a backup clears what you typed. Go on?" and the same two buttons, **Go on** and **Stay**. **Stay** closes the box and changes nothing. **Go on** clears the typed name and key and then opens Practice mode or the restore as before. Leaving Practice mode starts the app again, so nothing typed is kept.
- **Who builds it:** one small Coder change, a P3, after PR 81 and PR 85 are merged, because all three change `EntryWindow.xaml.cs`. It is added to TASK-048 and uses the existing practice tests. There are still 256 tests.
- **Real PCs:** going in and out of Practice mode on a real Windows PC stays on the Product Owner's checklist (TEST_PLAN section 6).

### DEC-104: TASK-048 is Done (PR 81, PR 89)
Recorded by the Planner, 26 December 2026.

- **TASK-048 (Practice mode) is Done.** Part 2 (PR 81) and part 3 (PR 89, the question before clearing typed setup work) passed QA and are merged. Going in and out of Practice mode on a real Windows PC stays on the Product Owner's checklist (TEST_PLAN section 6).
- **TASK-051 waits for TASK-040 part 2** (PR 90, now merged) and the Product Owner's Windows 10 test of TASK-050. The guard tests (PR 92), the three follow-ups (PR 93), the small P3 bugs and the last screen check are in DEC-106, DEC-107 and DEC-108.

### DEC-105: A window for the licence maker (TASK-080)
Requested by the Product Owner, 26 December 2026, who prefers not to use the command line.

- **New ticket TASK-080, Stage 2, P2:** a small one-window program in `tools/` to make licence keys: pick the private key file, type the school name, press **Make licence key**, copy the key. Creating a new key pair is behind a clear warning.
- **The command line stays** as it is. The tool is never in the school installer (DEC-35) and never stores or sends the private key.
- **When:** right after TASK-051 is passed. It does not hold up Stage 1 or the Stage 2 gate.
- **Counts:** 80 tickets. There are still 256 tests, because the window is checked with examples in TEST-054 and TEST-055.

### DEC-106: Guard tests for PR 86, and the last screen check (TEST-133)
Decided by the Senior Developer, 26 December 2026, after QA's pass on PR 86.

- **P3 from QA on PR 86 (logged, not blocking):** nothing would notice if the two fixes were lost. A Coder adds two short tests: (1) after a long change is opened in the History panel, the text is not scrolled and the outline, with 3 pixels around it, is inside the visible part; (2) in `LargeSetTests`, the first message of the test school tool starts with "Do not close this window", and nothing is said when `MakeAsync` gives null. These use existing test IDs (TEST-133 and the large-set test), so there are still 256 tests. It must be done before TASK-051 closes. Coder D does it in its own small PR (PR 92), so that the review of PR 90 is not restarted.
- **TEST-133 (all 7 points of UI-section 12, on every Stage 1 screen):** it is done once, at the end, on the finished build. It cannot be called passed screen by screen, because PR 90 (Previous dues and Remove fine) still adds screens.
  - **Already checked in earlier passes:** the reports, the daily book and Count cash (PR 82), the setup wizard and photo screens in Light and Dark, the History panel, and the Practice mode screens.
  - **Still to check on the finished build:** Previous dues and Remove fine on the Fees tab, the New admission fees line, the question boxes in setup step 1 (PR 89), the reset sheet with the username (PR 85), and one pass over every other Stage 1 screen with the Gallery pictures.
  - **Who:** QA does one final TEST-133 sweep with the Gallery pictures, after PR 90 and the guard tests are merged, before TASK-051 is passed. A Coder is only woken if QA posts a FAIL. Waver looks only at what a picture cannot show: Hindi marks, and Light and Dark on the real Windows 11 PC (already on the checklist in TEST_PLAN section 6).

### DEC-107: TASK-040 part 2 passed QA (PR 90): three small follow-ups
Decided by the Senior Developer, 26 December 2026, after QA's pass on PR 90. QA found two P3 bugs and one gap. None blocks the merge. The three are one small follow-up PR (Coder B), which must be merged before TASK-051 is passed. There are still 256 tests.

- **BUG-230 (P3):** when the school uses a **daily** fine and the fee is still unpaid, the Remove fine drawer says one line: "The fee is still unpaid, so the fine starts to grow again tomorrow." The money is right (RULE-25). The manual says the same in one sentence in the chapter on removing a late fine.
- **BUG-228 (P3):** `PreviousDuesAction` is given the amount that the drawer showed. If another amount is saved by then, it refuses with `ConcurrentChange.Message` ("Someone else changed this"), as TEST-111 expects. Checked by the existing TEST-111.
- **Edit is gone without a word:** when money has been paid towards previous dues, the line that explains it is shown in place of **Edit**, using the words of `PreviousDuesAction.AlreadyPaid`.
- **TASK-040 is Done.** Part 2 (PR 90) is merged. The three follow-ups above are in PR 93, and PR 93 must be merged before TASK-051 is passed.
- **Not changed:** the History tab line for a removed fine stays as it is. The Fees tab already shows the reason and the name.

### DEC-108: Small P3 bugs before the Stage 1 gate, and four rulings
Decided by the Senior Developer, 26 December 2026, answering QA's notes on PR 91 and earlier PRs. PR 82 and PR 92 are merged.

**P3 bugs still open, and who fixes each (all before TASK-051 is passed; none is a new ticket or test):**

| Bug | What | Who |
|---|---|---|
| BUG-209 | The picture step in CI could hang for 30 minutes | Planner, done in this change: the step stops after 6 minutes, and the test school step after 10 |
| BUG-211 | The plan says two things about the backup before an update | Settled by the Product Owner in Issue 94: DEC-109. The code change is TASK-050 part 3 |
| BUG-233 | No test checks which username is on the sheet after a reset | Coder B, in the Gallery, as QA described |
| BUG-235 | The fees-start line does not follow the date while no section is chosen | A Coder, with BUG-237, in one small PR |
| BUG-237 | From the school's second year, the fees-start line can name the wrong month | A Coder, with BUG-235: see the ruling below |
| BUG-239 | No test covers the setup question (DEC-103) | Coder B, with a property as `AskToLeave` has, then the checks QA listed |
| BUG-228, BUG-230 | PR 93 | Coder A, already in PR 93 |

**Rulings**
- **BUG-237:** the line names the month the fees really start: the later of the school's start month and the first month of the current school year. It is shown only when that month is later than the admission month. UI-12 and the manual say so. Example: the school began in August 2026, it is June 2027, and a student who joined in July 2026 is entered now. The line says "Fees start from April 2027, the start of this school year. Anything owed before that is entered as previous dues."
- **BUG-235:** the line follows the date and the class at once, and goes away when no section is chosen.
- **The reset sheet (RULE-41):** the sheet now holds the principal's username and the password reset code together (DEC-101). Whoever holds it can take over the principal's login, so the manual tells the principal to keep it locked away, as it already does for the Recovery Key.
- **DEC-99 is corrected:** BUG-205 and BUG-207 are already fixed in `main` (PR 72).
- **BUG-209 also:** the three new CI steps use `!cancelled()` instead of `always()`, so that a run stopped by a newer push really stops.

### DEC-109: Every update makes a backup first (Issue 94, BUG-211)
Decided by the Product Owner, 26 December 2026, answering Issue 94 with "Go with B".

- **The rule is as in the brief (REQ-68, RULE-19, ARCHITECTURE.md section 6):** every update makes and checks a backup first, even when the data layout does not change. This replaces the sentence in DEC-99 that said the update backs up only when the layout changes.
- **What an update is:** the first start of a program with a higher version than the one the school's data was last used with. A first start on new data, a restore, and a start with the same version are not updates.
- **The backup:** the same PRE_UPDATE backup that a layout change makes today, checked by opening it. It is made before anything is changed.
- **If the backup cannot be made or does not open (for example, the disk is full):** nothing is changed and the new program does not go on. The window says in plain words: "A backup could not be made before the update, so nothing was changed. Free some space on this PC, then start the program again. If this keeps happening, ask for help." The school's data is exactly as it was. No password, key or path is shown. (BUG-232: this backup is always written in the program's own folder on this PC, never in the backup folder that the school chose, because that folder may be on a drive that is not there now. The Backup page cannot be reached at that moment, so the message never tells the user to choose another folder. If the folder is missing, the program makes it again.)
- **A school that has not finished setup (BUG-234):** before step 5 of setup there is no backup password, so no backup can be made. The locked copy of DEC-77 is made instead, as today, and the update goes on.
- **While the backup is made,** the window says "Please wait. Making a backup before the update.", like the Practice mode window, so that the program does not look frozen.
- **How an update is known (Coder B's second proposal, accepted):** the version of the program that last finished starting the data is kept in the data file's own header, as SQLite's `PRAGMA user_version`, written as `major * 1,000,000 + minor * 1,000 + patch`. Nothing else uses `user_version` today. It needs no setting, no table, no migration and no entry in SCHEMA.md or BUSINESS_RULES.md. It is in the file itself, so it comes back with a restored backup.
  - **Stored number lower than the running program, or 0 on data that already exists** (every school before this change): it is an update. Make the backup, upgrade, then write the new number. Each existing school gets one backup at its first start after this change.
  - **Equal:** a normal start. **Higher** (an older program opens data that a newer one used and that it can still read): no backup, and the number is left as it is. If the data layout is newer than the program, the start stops as today (ARCHITECTURE.md section 6).
  - **A new school** only writes the number. **A restore** only writes the running version's number: the restored data was just backed up by the restore itself, and the layout upgrade still makes its own backup when the layout changes.
  - **A test must show that the number is kept in a backup and comes back from a restore.** If a backup way does not keep it, that way writes it again afterwards.
- **A failed start that is tried again** on data that has not changed makes no second backup, and keeps the first one (DEC-80).
- **Who builds it:** Coder B, as TASK-050 part 3, after PR 96. It is a small change next to `MigrationRunner.Upgrade` and its caller. TEST-130 says again "a backup was made first". There are still 256 tests.
- **RULE-19, ARCHITECTURE.md section 6 and REQ-68 are right as they are.**

### DEC-110: Stage 2 starts while the Stage 1 gate stays open
Decided by the Product Owner, 26 December 2026, so that the team is not idle overnight.

- **TASK-050 and TASK-051 stay open.** They are not marked Done until the Product Owner has run the Windows 10 check and the final Stage 1 build. The installer and gate items stay strictly open.
- **Stage 2 starts as soon as PRs 98, 99 and 100 have merged.** The rule "a stage does not start until the gate before it is passed" is set aside for this, and only for this. TASK-052 (Staff records) and TASK-080 (the licence maker window) now depend on "Stage 1 code merged" instead of TASK-051. **The Stage 2 gate, TASK-070, now also needs TASK-051 passed.**
- **The build the Product Owner tests:** once Stage 2 merges to `main`, a new setup file from `main` is no longer a pure Stage 1 build. So the exact `main` commit after PR 100 merges, and before any Stage 2 merge, is the Stage 1 candidate. The Planner starts a CI run on that commit, keeps its setup file (7 days), and records the commit, the run and the link in the thread. The Product Owner tests that file. If a Stage 1 bug is found, it is fixed on `main` as usual, and the Planner records a new candidate.
- **First Stage 2 tickets:** every Stage 2 ticket except TASK-052 and TASK-080 depends, directly or not, on TASK-052. So Coder A takes TASK-052. Coder B, after PR 100, takes TASK-080 (a separate tool, no shared files with TASK-052), then TASK-053 or TASK-056 once TASK-052 has merged (their files are different).
- **Small bugs:** BUG-241 was withdrawn by QA (its own mistake). BUG-233 and BUG-239 (PR 96), BUG-235 and BUG-237 (PR 97) and the three follow-ups of DEC-107 (PR 93) are merged. BUG-209 is fixed. BUG-211 is DEC-109, with BUG-232 and BUG-234, in PR 100.

### DEC-111: Stage 2 order of work, and TASK-080 moves to Stage 3
Decided by the Product Owner, 26 December 2026. This replaces the "First Stage 2 tickets" line of DEC-110.

- **TASK-080 (the licence maker window) is now Stage 3, P2.** It is a separate tool, never in the installer, and it holds up no gate.
- **Order of work:** Coder A takes TASK-052 (Staff records), then TASK-056 (Machines, shifts and leave). Coder B takes TASK-053 (Teacher logins and home), then TASK-054 (Mark student attendance). A third coder may start later on TASK-061 (Exams, shares and grades) or TASK-067 (Certificates), once TASK-053 and TASK-054 have merged. Files of these tickets do not overlap.
- **Draft until the candidate is recorded:** the automatic merger merges a pull request as soon as CI is green and QA passes it. So Stage 2 pull requests stay in draft until the Planner has told both coders that the Stage 1 candidate build (DEC-110) is recorded.
- **Overnight:** a question that is not critical is parked, and the other independent tickets keep going.

### DEC-112: Staff details, leave rights and staff-day rules (Planner rulings, confirmed by the Product Owner)
Ruled by the Planner on 26 December 2026 for TASK-052, TASK-056 and TASK-057. ARCHITECTURE.md section 8 does not settle the first two, so the first was **confirmed by the Product Owner on 27 December 2026** (Issue 109, "go with the recommendations"). The second was decided by the Product Owner (Issue 107). Bank and tax details are one line in `RolePermissions`.

- **Bank, PAN, UAN and ESI numbers (confirmed by the Product Owner):** the Principal and the Accountant can see them, and only the Principal can change them. The Admin never sees them. They are never written to the history, which says only "Bank and tax numbers changed". If the Product Owner wants the Accountant to change them too, it is one permission.
- **Leave (decided by the Product Owner in Issue 107, "add an option to choose, because different schools need different options"):** each school chooses in Settings who may add and cancel staff leave: (A) the Principal only, (B) the Principal and the Admin, or (C) the Principal, Admin, Accountant and Receptionist. The setting is `staff.leave_by`, and the default is A (the row for it in the settings table of BUSINESS_RULES section 12 comes together with the code in PR 104, because TEST-210 compares that table with the code), which is what the role table of ARCHITECTURE.md section 8 gives today (only the Principal has "approve"). Only the Principal changes the setting, and the change is written to the history. Leave that is added is approved leave, with no second step, and whoever adds it is kept as the approver. The history names who added and who cancelled it. Someone who may add leave sees the Leave part of the staff drawer, and the other roles that can view staff see it read-only. The Leave part is also reachable from the Staff attendance page, because a Receptionist cannot open UI-37. (QA's BUG-240 is fixed: the first wording said the table gave four roles approval.)
- **Left staff (confirmed by the Product Owner, Issue 109):** the Principal can still correct the bank and tax numbers of a staff member who has left, so the final salary can be paid (BUSINESS_RULES, RULE-39: someone who leaves is paid for the days in between). The other details of a left staff member are read-only.
- **Staff records:** the staff number is `S` and 4 digits (`S0001`) from the STAFF series of TBL-06. Rejoining keeps the number and sets the join day to the new day. Old dates stay in the history. A login that was switched off stays off. Marking someone left needs no reason. The last principal with an active login can never be marked left or have the login switched off.
- **Shift hours:** changing which shift a person follows applies from its date. Editing a shift's hours changes only days that are not final yet, and a final day never changes. The hours box says so.
- **Join day:** rejoining sets the join day to the new day. Later tickets (TASK-057, TASK-073) must not use the join day to decide which old days or salaries exist. Old days are found from the history and the records, not from the join day.
- **Staff day (TASK-057):** one punch is saved as ABSENT with the review reason "Missing OUT", and the day cannot be finalised until the office fixes it. "Within the double-tap time" includes exactly that many minutes.

### DEC-113: The Stage 1 candidate build for the Product Owner's Windows 10 test
Recorded by the Planner on 26 December 2026, as DEC-110 asks.

- **Commit:** `main` at `2012b7e316e9912ff31f4219729da2e009d73805` (after PR 100, before any Stage 2 merge).
- **CI run:** 51999946778 (started by hand on `main`), Windows and Linux both green. https://github.com/ImTechyboy/school-manager/actions/runs/51999946778
- **Files:** `setup-file` holds `SchoolManagerSetup.exe` (1.0.0, first install) and `SchoolManagerSetup-update-test.exe` (1.0.1, for the update test; the build checks that the program inside has the version of the setup file, BUG-236). `test-school` holds the test school tool. Both are kept until 2 January 2027.
- **To do by the Product Owner:** the Windows 10 install, update and uninstall checks (TEST-130, TEST-131, TEST-197). TASK-050 and TASK-051 stay open until then.
- **If a Stage 1 bug is found,** it is fixed on `main` as usual, and the Planner records a new candidate here.

### DEC-114: Planner rulings after QA of PRs 103, 104 and 108
Ruled by the Planner on 26 December 2026.

- **Staff screen (UI-37):** a list with a drawer that has tabs along the top (Details and Leave now; Salary, Attendance, Advances and Payslips later) is accepted. UI-37 is changed to say so. No profile page is needed.
- **Logins on the staff screen:** the Principal sees every login. The Admin sees only the logins the Admin may manage on the Users screen (never other admins). The Accountant has no access to Users, so the Accountant sees no login column and cannot link or unlink a login.
- **Bank and tax numbers:** the Principal and the Accountant see them, only the Principal changes them, and the Admin never sees them (DEC-112). UI-37 now says so. For a staff member who has left, the Principal can still change them, with a Save button of their own (BUG-261). The rest of a left staff member's details are read-only, and a joining day later than the leaving day is refused in the action as well as on the screen (BUG-259).
- **`staff.leave_by`, the third choice:** the Receptionist has no page for staff until TASK-058 builds the Staff attendance page (UI-27). Until then, the choices offered in Settings are "Principal only" and "Principal and Admin". "All office staff" is offered when TASK-058 lands. The code keeps the three values. The choice has a **Save** button like the other settings, and it is saved only when pressed (BUG-270). The settings row (BUG-272) is in the branch `claude/project-thread-9z4frn`, to be merged into PR 104.
- **The last principal (QA's question on PR 103):** only a principal who has not left and whose login is on counts. The last such principal can never be marked left, and the login can never be switched off or unlinked. A principal who has left but still has a login does not count, so one working principal always remains. It is a small follow-up (in PR 104 or later), not a reason to hold PR 103.
- **Keyboard and lists:** a choice that changes a right or a setting is saved only by a Save button, and never at each step of an arrow key (BUG-258 in PR 108, BUG-270 in PR 104).

### DEC-115: Who finalises a staff day (TASK-057, TASK-058)

Ruled by the Planner on 27 December 2026 from RULE-33, UI-27 and the role table of ARCHITECTURE.md section 8.

- **Finalising a day** uses the Edit right on staff attendance. That is the Principal, Admin, Accountant and Receptionist, the same people UI-27 is for. Nobody can finalise a day while any row needs review.
- **Changing a final day** is the Principal only, with a reason, and never after that month's payroll is final.
- **Re-running days:** `WorkOutDaysAction` takes a staff member (or all) and a date range. TASK-057 calls it when leave is saved or cancelled, when a shift's hours or a planned shift change are saved, and when a holiday or weekly day off is added or removed. TASK-057 also calls it when a Machine User ID is matched to a staff member (the matching comes from TASK-056), for the days of that person's raw punches. TASK-059 calls it after a punch import and TASK-058 after a hand mark. Punches never change a hand mark, and nothing changes a final day. RULE-33 keeps its order: a holiday, weekly day off or approved leave still comes before a hand mark, so a hand mark of Absent on a day that later becomes a holiday turns into HOLIDAY (BUG-277). **The hand mark is kept, not overwritten:** the day shows HOLIDAY while the holiday stands, and if the holiday, day off or leave is taken away again, the hand mark comes back (QA advice on PR 111). There is **no new column** (BUG-285): the stored row of a hand-marked day is never rewritten. Its status stays the hand mark and its source stays MANUAL. Every reader (UI-27, the monthly report, payroll) works out the shown day with `PunchDay.WorkOut`, where the holiday, weekly day off or approved leave comes first. Coder A's `DayFacts.ByHand` is the way in. TASK-058 and TASK-075 say so. **A final day is not worked out again (BUG-328):** finalising a day writes the worked-out status into the row. A final day is read exactly as it is stored, and only days that are not final are worked out again. A holiday added or removed later never changes a final day. The hand mark is then no longer needed for that day.
- Examples go inside TEST-143 to TEST-146. No new test IDs.

### DEC-116: The Windows 10 test of the installer (TASK-050)

Reported by the Product Owner on 27 December 2026, with photos, on a real Windows 10 PC with the Stage 1 candidate of DEC-113 (run 51999946778).

- **TEST-130 (install, add data, update):** passed. The window "Making a backup before the update" showed for about a second before the program opened, then the login came, and all the data was there. The folder `C:\ProgramData\SchoolManager\backups` held a `PRE_UPDATE` backup (about 1 MB, made at the update time) next to the daily backup.
- **TEST-131 (uninstall, then install again):** passed. The students and fee details were still there.
- **TEST-197 (a second Windows user):** passed. Receipts saved by the second user showed for the first, settings changed by one user were the same for the other, and a backup made by the second user was seen by the first and is in the backups folder.
- **The PC:** Windows 10 Pro, version 22H2, build 19045.6466 (from winver).
- **Later the same day:** the second user saw the "Unlock this PC" card and entered the backup password once, so the "asked only once" point of TEST-197 passed on Windows 10 as well. TEST-192 passed (display at 125%, the whole Home window above the taskbar). TEST-216 passed (the same user starting again brought the same window back, another Windows user got "School Manager is already open for another Windows user on this PC. Close it there first.", and after End task the app started normally with the data).
- **Not reported:** whether a manual backup was made before the update. It is not recorded as done.
- **TASK-050 is Done.** Windows 11 passed on 26 December (Issue 76) and Windows 10 22H2 on 27 December. TASK-051 stays open for the other real-PC checks (the list with steps for the Product Owner is `docs/STAGE1_REAL_PC_CHECKS.md`).

### DEC-117: Real-PC results of 27 December and what they showed

Reported by the Product Owner, with photos, on a Windows 10 22H2 PC and a Windows 11 PC, with the Stage 1 candidate of DEC-113. The steps are in `docs/STAGE1_REAL_PC_CHECKS.md`.

- **TEST-125 passed on Windows 10.** A USB stick was pulled out during the copy. The message was "The backup could not be saved. Check that the disk is connected, has free space and is not read-only, then try again.", no broken backup was listed, and a later copy worked. Two working files stayed on the stick (`.backup-<guid>.db` of about 1 MB, locked with the data key, and an empty `.backup-<guid>.tmp`). They are not backups: the list and Restore ignore them, and the first copy to that stick made more than 24 hours later removes them. **Accepted as designed (BUG-060). No Stage 1 fix and no new candidate build.**
- **The small made-up school of `TestSchool.exe` has no licence key,** so every save is refused until the tester enters the test key (RULE-16). It is accepted as it is. The large set has no licence key either, so TEST-203 and TEST-134 also say to enter the test key first. The small made-up school has no student, school year, classes or fees, and the large set has all of them, so a fee is collected in Practice mode or in the large set, and a changed address in Settings, School is the marker in TEST-126. The real-PC steps say to enter the test key first.
- **The warning for a changed school name is on Settings, School,** and only when the school has a working key that the new name would break (RULE-16). The Licence page enters a name and key together and does not warn. TEST-214 is done on the School page.
- **Corrections to the real-PC steps (QA's BUG-358, BUG-360, BUG-362):** a renamed backup folder is simply made again, so TEST-221 puts a file named `backups` in its place. The setup's last page has "Open School Manager now" ticked, which starts the app before `TestSchool.exe`. A renamed `SchoolManager` folder needs the setup run again, because only the setup gives every Windows user the right to change files there. The `.backup-` working files may stay on a pulled stick.

### DEC-118: More real-PC results of 27 December, and the large set bug

- **TEST-232 on the Windows 11 PC (small made-up school):** steps for the first login, the first login of `admin`, the lock after 1 minute with the PIN, the "Leave without saving?" warning, the missing start switches, forgot password with the reset code, and the second Windows user ("Unlock this PC") all worked. The log search found no printed password in the logs. The search for the reset code and for the PINs is **not finished** and stays open until the Product Owner reports it.
- **TEST-214, name warning:** seen on Settings, School ("Change the school's name?", with the expected words). The part with the Product Owner's own school key is still to do and waits for the licence maker window (TASK-080).
- **TEST-126, Windows 11 half:** the small school was copied to the USB stick with Copy to USB. The restore on the Windows 10 PC waits until TEST-221 is done there.
- **TEST-203, start times:** the large set made by the first `TestSchool.exe` started in 3.44, 2.90, 2.41, 2.57 and 2.35 seconds to the login card (all under 5 seconds). After the principal's login it opened the Setup wizard instead of Home, because the tool saved step 3 of setup (Years) and never marked setup finished. **Fixed in PR 118** (tools only, QA PASS on faf4979). The large set for memory and "collect a fee" must be made again with a new file (run 52089863221 started by hand on the branch of PR 119, commit 631b60e, which is the Stage 1 candidate with only that fix; a build from `main` makes database version 2, which the installed Stage 1 candidate refuses, DEC-109). The five start times need not be repeated.
- **TEST-023** is written for a virtual machine. The Product Owner has a real Windows 10 PC, so it may be done there with a 5-second power-button hold, which is a stronger test. **(Withdrawn, see DEC-143: no real PC with school data is powered off for a test.)**
- **Accepted, not fixed (P3):** the small made-up school has no licence key, school year, classes, fees or students (tester tool only).

### DEC-119: Attendance rulings from QA's questions (TASK-054, TASK-057)

Planner rulings of 27 December, from QA's note on PR 110 and Coder A's questions on PR 122.
- **Past attendance edits (RULE-09):** every edit of a day that is already marked records the old value, the new value, the user and the time. A **reason** is asked for only after the 7 days a teacher may edit. The code and TEST-138 already do this, and the rule text now says so.
- **Seconds (RULE-33):** the seconds of a machine punch are cut off before any rule, so 08:20:30 counts as 08:20. Late, double tap and half-day limits all use whole minutes.
- **Staff with no shift (RULE-33):** no automatic row for a day without a punch, leave or hand mark, and none before the first shift, and none before a person first joined or between leaving and coming back. A day with punches but no shift is ABSENT with the review reason "No shift", and it cannot be finalised until the office gives a shift.
- **Licence maker window (TASK-080):** PR 117 is merged. CI keeps it as the artifact `licence-maker` (LicenceMakerWindow.exe, 7 days). TEST-214 uses it. Choosing the same key file again does not clear a shown key (BUG-313, P3, accepted).

### DEC-120: Staff days without a row and the salary run (QA BUG-329)

Planner ruling of 27 December. A staff member with no shift has no row for a day without a punch, leave or hand mark (DEC-119). RULE-39 needs every day finalised, so before a salary run is prepared the app lists every paid staff member with such days or with a day not finalised. The office gives a shift or marks the days by hand, and the run starts only when the list is empty. Nobody is paid for days nobody checked. **Days before a person first joined, after they left, and between leaving and coming back are not counted and are never in the list** (QA BUG-408; someone who joins on the 16th is paid for the days in between, RULE-39). Coming back changes the joining date, which must not decide which old days exist (DEC-112, BUG-410). This is built with TASK-075 and TASK-076 (Stage 3).

### DEC-121: Certificate look: ready designs or the school's own letterhead (TASK-081)

Requested by the Product Owner on 27 December 2026: "Keep 1 and 3 as a choice. Either they can choose or they can upload their own letterhead and the app prints on top."
- **In:** a school chooses one of the ready designs (the standard one is the default) or uploads its own A4 letterhead picture, and the app prints the details on top of it.
- **Out:** a logo and wording editor, show or hide of lines, and Word or PDF templates. They are risky for official certificates and each school would need help.
- **Print area:** the school sets the space its header and footer need (defaults 40 mm and 25 mm). Nothing is printed in that space. If the details do not fit, the app refuses to issue and says why (TASK-081 step 4).
- **Separate ticket:** TASK-081, Stage 3, P2, holds up no gate. TASK-067 is not delayed. It is built after TASK-067 is merged.
- **Counts:** 81 tickets. There are still 256 tests, because the examples go into TEST-168 and TEST-169.

### DEC-122: Who may enter marks (TASK-062, Coder B's question)

Planner ruling of 27 December, from the specification: UI-31 says "T for own subjects" and TASK-062 says "A teacher can enter marks only for their own subjects and sections".
- "Own" means a `section_teacher` row for that exact section and subject. Being the class teacher of a section (`class_section.class_teacher_id`) alone does not allow marks. That teacher can type remarks and activity grades for the section's students. Any teacher listed in `section_teacher` for a section, with or without a subject, can also type remarks and activity grades for that section (UI-33, "T for own classes").
- The Principal and Admin can enter marks for every subject. The Principal can list a class teacher for a subject in the section setup, to give them that subject.
- The check is in the action, not only on the screen. TEST-155 gets the example "a class teacher with no listed subject is refused marks and allowed remarks" (no new test IDs).
- If the Product Owner prefers that class teachers enter marks for every subject of their class, it is a small change later.

### DEC-123: TEST-214 on the Windows 11 PC, and the damaged zip

Reported by the Product Owner on 27 December 2026 (late evening India time).
- **TEST-214 with the licence maker window:** a key made in the window for the Product Owner's own school name was entered in Settings, Licence and gave "✓ The licence key for (the school's name) is entered and works." The name warning was then shown on Settings, School after adding an `s` ("Change the school's name?", with **Change name** and **Keep the old name**). He pressed **Keep the old name**, and Settings, Licence still said the key is entered and works. **TEST-214 passed on the Windows 11 PC.** The same key should also work on the Windows 10 PC, because it is made from only the school's name and the private key. This was explained to the Product Owner, not tried on that PC.
- **The first licence maker zip was damaged on the way to the PC** (it had the right size and a different SHA-256, so GitHub's copy was fine). A later download worked. To avoid a repeat, the steps now say to compare the size and `Get-FileHash` with the numbers the Planner gives, and to extract to `C:\LicenceMaker`.
- The keys and codes visible in the Product Owner's photos are not copied into any document.

### DEC-124: The T-52 is read directly, inside the app (changes DEC-06; TASK-060, TASK-077, TASK-078)

Requested by the Product Owner on 27 December 2026, after tests on his own machine (read-only reads over the network; a plain TCP link with no file or DLL of the maker). Facts are in the Planner's plan in the project folder; they are not copied here.
- **DEC-06 is changed by this decision:** the built-in preset and the maker's SDK are not used any more; the direct read is built into the app.
- **No separate helper for the T-52.** The reader is built into the app with time limits and size limits. The Product Owner agreed on the condition that other machines can be added later: one interface, `IAttendanceMachineAdapter`, is used for all machines, and the helper program is kept for a later machine that needs a maker's file (ARCHITECTURE section 10).
- **Start now.** The T-52 tickets may start in parallel with Stage 2 (like DEC-110).
- **Tickets:** TASK-077 (reader and pretend machine), TASK-078 (storage, job, screens), TASK-082 (Fix Clock), TASK-083 (Reset Admin, waits), TASK-084 (large-log test and trial, before the release), TASK-085 (Staff today view), TASK-086 (late first punch). **TASK-060 is closed:** there is no sample file, and column matching (TASK-059) is the file route. 86 tickets, one closed. There are still 256 tests (examples go into existing tests).
- **Protocol notes for reading are public** in `docs/T52_READ_PROTOCOL.md` (no address, no data of persons, no Reset Admin), so QA and the coder use the same text. The clock layout is added there before TASK-082 starts.
- **Reading never changes the machine.** The only changes the software may ever make are Fix Clock and Reset Admin, each started by an authorised person, never on a timer and never during a read. No request that deletes punches, users or fingerprints exists.
- **Not ready for staff** until a large log has been read on the real machine (TASK-084). Until then the schedule is off by default and the Machines tab says so.
- **Bad dates and repeats are stored,** not dropped. A bad date is not marked in the table (raw punches never change): it is decided each time a day is worked out, against the PC time of that moment, left out of the day and listed for review. No new attendance rule otherwise (RULE-33).
- **Staff today view and late first punch (agreed by the Product Owner):** the Home card shows Present, Late, On leave, Not arrived yet and Absent from the punches. A first punch after a cut-off set by the Principal (minutes after the shift start) is saved with its real time, the day is Absent and needs approval, and the Principal chooses Late, Half day or Keep absent with a reason. Nobody punches again. An undecided day cannot be finalised and blocks the salary run. The Home order of staff is a Principal setting (problems first by default).
- **The repository:** the Product Owner keeps it public until version 1 is finished (he cannot pay for a private one now) and then makes it private. Until then the Reset Admin commands, the machine's address and any network detail stay out of the repository, and TASK-083 waits until the repository is private. "Make the repository private" is a step after the release of version 1 (TASK-079). Before that the Planner reduces the CI minutes, because a private repository has a free limit and the Windows job is long.

### DEC-125: ID card houses, styles and printer PDFs; marks questions (TASK-087, TASK-088, TASK-089, TASK-064, TASK-068)

Requested by the Product Owner on 27 and 28 December 2026. The design details and pictures are in `docs/approved/task-088/` (`design-spec.md` and the pictures); the tickets carry what the coders need.
- **A House field on the student.** A school defines its houses once (name and one of six colours); each student may have one. Cards print in the house colour and always carry the house name in words, so they work in black and white. A school without houses uses one school colour (the default).
- **Three upright card styles ship** (Band header, Round photo, Side stripe), and the school picks one style and one colour (10 school colours) in settings (TASK-088).
- **ID card address:** a separate short address of at most 28 characters on one line, required at admission (an old or imported student with no full address is saved with it empty and the "check" flag), copied from the full address until edited by hand, and never changing the full address. Old students get a cut copy and a "check" flag; the school fixes them before printing. The Product Owner accepted 28 characters because a longer address makes the photo smaller. No back side.
- **Printer PDFs** (TASK-089): a school that uses an outside printer exports finished cards class by class, as A4 sheets of 9 (default) or one card per page with bleed. The Excel list and photo folder were offered but not asked for, so they are not built.
- **A line that does not fit** shrinks down to 6 pt; if it still does not fit, the student is listed under "Check these before printing" and the line is never cut silently. Cards are placed with a 4 mm gap (170 x 264.8 mm on A4), so a colour that runs 2 mm past the cut line never touches the next card. Only the 10 school colours are offered, not a school's own colour.
- **TASK-068 keeps its own scope.** The first-card preview on UI-35 that QA asked for (BUG-448) moves to TASK-088.
- **QA's two questions on PR 131:** the **Enter marks** button on the teacher's Home is added by TASK-064 (until then teachers use Exams). DEC-122 stays as it is: any teacher of the section (with or without a subject) may write the remark, there is one remark for each student and exam, and the history shows who changed it. No change to the program.

### DEC-126: Report cards use the Marks permissions (TASK-065)

Planner ruling, 28 December 2026, answering Coder B.
- **No new permission row.** Viewing and printing a report card need only **V** of the existing "Marks and remarks" row in the section 8 table (printing needs no O, so a teacher who may view a card may print it). Principal and Admin see every class. A teacher sees and prints cards only for sections where they have a `section_teacher` row or are the class teacher (a class teacher with no `section_teacher` row keeps access, because the report card is the class teacher's document, DEC-122). The Accountant and clerks have no access.
- **Why:** a new row would add a permission area in code and in the hard-coded permission test, for the same people who may already read the marks. Nothing is printed that a person could not already see on screen.
- **Cards before all marks are in (QA BUG-510):** the card leaves out the result line and shows the percentage of the exams that have marks per subject, with the note "Not all marks are in yet"; written into UI-33.
- **TEST-163 pictures:** the coder makes the pictures for Marks, Grades and Both (the Printing tests write PNGs when `SCHOOLMANAGER_SAVE_RECEIPTS` is set), hands them to the Planner, who shows them to the Product Owner. After approval the Planner adds them under `docs/approved/task-065/` and the test compares with them. **Approved by the Product Owner on 28 December 2026** (Marks, Grades and Both pictures; they are in `docs/approved/task-065/`).

### DEC-127: Hand marks by the Principal on a waiting late day (TASK-086)

Planner ruling, 28 December 2026, answering QA's questions on PR 149.
- **Plain Mark selected by the Principal** on a day that waits for a late-punch decision is allowed. It is a hand mark by the Principal, so it counts as the decision (RULE-33). Both ways are fine: the decision window writes "Late first punch decided" with a reason, and the plain mark writes "Staff day marked" without one. Nobody else may mark that day.
- **Mark everyone present by the Principal in the morning** counts as the approval for anybody who comes late that day, because a hand mark by the Principal made earlier always wins.
- The setting row `attendance.first_punch_cutoff_minutes` moves from the "Settings that tickets add" list into the table when PR 149 merges; the Planner removes the list line after the merge (BUG-459).

### DEC-128: Start a new school year: Coder B's readings confirmed (TASK-066)

Planner ruling, 28 December 2026, from RULE-11, RULE-35, UI-45 and the ticket.
- **Confirmed as Coder B read them:** UI-45 is a Principal-only tab in Settings; steps are saved as rows of a new year that is not current until Start; a student with no decision (neither the Principal's nor a finalised class's suggestion) blocks Start and is listed in Check; a promoted student goes to the same section name of the next class, and a missing section is listed in Check and can be added in the Classes step; Class 12 pass is PASSED_OUT and Class 12 repeat stays; sections, class teachers, class subjects, section teachers, fee plans (due dates moved by whole years, 29 February becomes 28 February) and sibling discount rules are copied, exams are not; the old academic year is not closed; the last step is a backup and then one transaction; old charges are untouched.
- **Roll numbers:** use the same way a new student gets a roll number at admission today. If admission has no such way, order by name within the new section.
- **Undo (RULE-35):** "can be undone until money is paid or attendance is marked" is not part of TASK-066 (no acceptance criterion or test needs it). Do not build it now; the Planner records it as a later item.
- **Left students** are not moved. **Students on the waiting list or with a transfer certificate** are not in the moving-up list.

### DEC-129: T-52 part 2 questions (TASK-078, QA on PR 153)

Planner ruling, 28 December 2026.
- **Machine time on Test connection (BUG-475):** the reading protocol has no clock request, so part 2 shows the PC time and says "the machine's own time comes with Fix Clock". The machine time and the difference are added by TASK-082, when the clock layout is written into `docs/T52_READ_PROTOCOL.md`.
- **Who must be signed in:** the timer reads only while somebody is signed in who may import punches (Principal, Admin, Accountant or Receptionist, the roles that may import punches in the rights table). With only a teacher or an admission clerk signed in nothing is read. That is accepted: the next read gets every missed punch, so nothing is lost, and the late-punch decisions need the Principal anyway.

### DEC-130: New school year: streams and new fee amounts (TASK-066, QA on PR 155)

Planner ruling, 28 December 2026, answering QA.
- **Streams:** a student moving from a class without streams into a class with streams is placed by the Principal in the Moving up step, for each student or for a whole section with changes for single students (written into UI-45). Until placed, Check names the student and Start is refused.
- **Fee amounts:** fees usually go up in a new year, so the step "copy fee amounts" lets the Principal type the new amount for each copied fee line (whole rupees) before Start. After Start, DEC-53 applies as usual, so no page needs to tell the school to start early.
- **Undo (BUG-469):** unchanged, DEC-128: not built in TASK-066; the page honestly says "This cannot be undone".

### DEC-131: Staff today view choices (TASK-085, Coder A)

Planner ruling, 28 December 2026, accepting the coder's choices.
- The **Today** tab is the last tab of UI-27, after Review punches, so existing tab positions stay.
- "Off today" staff are listed but not counted. A half-day hand mark counts as Present with the note "Half day".
- With no machine on the link, the Absent and Not arrived yet counts still show, from hand marks and imported punches.
- The setting `home.staff_today_order` sits on the Leave tab of Settings, next to the first punch cut-off. Its table row goes into BUSINESS_RULES section 12 in the same pull request as the code (TEST-210 checks both). The Planner's docs PR cannot carry it first, because the test then fails without the code.

### DEC-132: Undo of the new school year comes after version 1

PO ruling (Waver), 28 December 2026: undo of "Start new school year" (RULE-35) is not built in version 1. It is planned for v1.1 or v1.2. Until then the page says "This cannot be undone" and the way back is restoring the backup made before Start (DEC-128). Stage 2 gate and TASK-066 are not held for it.

### DEC-133: Staff today shows "Not known" (TASK-085, QA on PR 159)

Planner ruling, 28 December 2026. When the machine could not be read in time and a person has no punch and no hand mark, the card shows "Not known" (grey, not counted, not Absent), so a broken link is never shown as a day of absence. UI-06 has the words.

### DEC-134: Stage 3 (Bus and Payroll) may start before the Stage 2 gate

PO ruling (Waver), 28 December 2026, 21:11 local: "Start the stage 3". All of Stage 2 is merged in code. TASK-071 to TASK-076 (Bus, salaries, advances, payslips, payroll run) may now be built, in parallel with the PC checks.
- **What stays:** the gate TASK-070 (Stage 2 release) is not passed by this; it still needs TASK-051 (the real-PC checks) and QA's last pass. The version 1 gate TASK-079 still needs all of Stage 3, TASK-084 and the checks. If a PC check finds a Stage 2 problem, the Stage 3 work may need changes.
- **Order inside Stage 3:** Bus is TASK-071 then TASK-072; Payroll is TASK-073, then 074, 075 and 076. The two chains are given to different coders so they do not touch the same files. Each ticket's "Depends On: TASK-070" now means "Stage 2 code merged (DEC-134)".
- **Open PO question:** TASK-073 step 4 (how the school works out ESI) is still to be asked of the PO by the coder who builds it, as a GitHub Issue labelled `needs-user` (DEC-19). The default until answered is DEC-30.

### DEC-135: Bus fees: due dates and changes (TASK-072)

Planner ruling for RULE-24 (Transport) and RULE-38, asked by the Bus coder and made clear after the QA review of 28 December 2026. It follows RULE-24 ("one charge for each month from the start date") and does not change what the Product Owner decided. If the Product Owner wants a different way for part-month changes, it is changed by a new decision.
- **Due date:** each month's bus charge is due on the earliest monthly due date of that month in the student's class fee plan. If the class has no monthly fee, it is due on the 1st of the month. The joining-day rule and the fees start date (DEC-32) apply as for other fees. The month label is written like other monthly fees.
- **Which stop and which fee:** the fee of a month comes from the stop the student has on the 1st of that month, or on the day the student starts the bus if that is later in the month. The amount is that stop's monthly fee.
- **Starting the bus in a month:** that month is charged in full (RULE-24).
- **Changing the stop during a month:** the change counts from the next month. The month in which it happens keeps the old stop and its fee, even if that month is not billed yet.
- **Stopping the bus during a month:** the stop ends the day before. The month in which it happens is still charged, because the student used the bus in it. Later months that are not billed are cancelled.
- **Billed months:** a month that is already billed (due date arrived or money paid) never changes (RULE-24, RULE-38). This is a second rule, on top of the rules above.
- **Leaving school:** unpaid bus fees due after the leaving date are cancelled (RULE-24).
- **Example (TEST-175):** the class pays on the 15th. On 10 January a student changes from a ₹800 stop to a ₹1,000 stop. January is ₹800, February is ₹1,000. If instead the student starts the bus on 10 January at the ₹1,000 stop, January is ₹1,000. If the student stops the bus on 10 January, January is still charged and February is cancelled.

### DEC-136: Who may give and cancel a staff advance (TASK-074)

Planner ruling, 28 December 2026, from the permissions table in ARCHITECTURE section 8 ("Salaries, advances and payslips": Principal V C E A O, Accountant V C E O), asked by the coder of TASK-074:
- The **Principal and the Accountant** may view, give (C) and change (E) a staff advance, and print (O).
- **Cancelling an advance** that has been given needs the **Principal** (A), because cash may already have been paid out. The Accountant cannot cancel one.
- Every advance, change and cancel is written to History with who did it. A cash advance goes in the Daily book (BookSource.StaffAdvance).
- The current code lets only the Principal give or cancel. It must be changed so the Accountant may give and change, as the table says. The Product Owner can ask for a stricter rule by a new decision.

### DEC-137: Payslip and salary payments (TASK-076)

Planner rulings of 28 December 2026 for the coder of TASK-076, and the Product Owner's approval of the payslip picture:
- **Approved picture:** the Product Owner (Waver) approved the A4 page with two payslips on 28 December 2026 ("Yes approved", GitHub Issue 184). The picture is `docs/approved/task-076/payslip-a4.png` (made-up school, names and amounts). The staff number is the same on both slips only because the test data is made up.
- **Logo:** the school logo is drawn small at the top left of the payslip when the school has one, as on the A4 receipt. A school without a logo prints exactly as in the picture.
- **Hand-added lines:** a line added by hand to a payslip is written to History with who added it and the staff member's name.
- **Salaries paid other than cash (RULE-30):** salaries and advances paid by UPI, card or bank (a cheque counts as bank) are on the paid-out line of that method, so its net is right. Cash stays in the cash count as before.
- **Take back this payment:** only the Principal may take back a "paid" mark, with a reason. It writes History and a reversing line in the Daily book. Nothing is deleted.

### DEC-138: Bus fee rule approved, bus stop in a new school year, and who approves an advance (TASK-072, TASK-074)

Planner rulings of 28 December 2026:
- **DEC-135 is approved by the Product Owner.** Waver answered "Yes" at 20:44 UTC on 28 December 2026 to the question whether a month with a change in the middle is charged in full and the change counts from the next month.
- **New school year (RULE-38):** a student who moves up or repeats keeps the bus stop. The stop is copied to the new enrolment from the first day of the new year, and the bus fees follow the DEC-135 rules. A student who stopped the bus, or who left school, has no stop in the new year. This is one extra step in the new-year code (TASK-066) made by the coder of TASK-072 in a small follow-up PR.
- **Column `approved_by` of a staff advance (BUG-617):** it holds the user who gave the advance. The Principal and the Accountant may both give one (DEC-136), so it does not mean that the Principal approved it. The name of the column stays, so no migration is needed.
- **Advance paid by cheque (BUG-613):** it counts as bank in the Daily book, as in DEC-137, both when given and when cancelled.
- **Hand test of one whole month (TASK-076, QA 28 December 2026):** before the Stage 3 gate (TASK-079) a person runs one whole month of salaries on a real Windows PC: attendance, prepare the run, make it final, pay, take a payment back, print the payslips. This is one of the Stage 3 hand checks for Waver; it adds no new test ID.
### DEC-139: ESI rate stays 0 for this school (Issue 173, TASK-073)

PO answer (Waver), 29 December 2026, 05:10 UTC: "No my school doesn't pay ESI as of now."
- **Ruling:** the ESI rate stays at 0 for this school, so nothing is taken from anyone's pay for ESI. The app keeps the starting rule of DEC-30 (a percentage of Basic), which is built in TASK-073. No code or document change is needed.
- **Still open, not needed now:** how ESI should be worked out if a school does pay it (Basic only, or chosen salary parts). The PO has not decided. It becomes a question only if a school asks for it, and then it is a new `needs-user` Issue (DEC-19).
- **Closes** the open PO question in DEC-134.

### DEC-140: Print size diagnostic for the HP M1005 driver (Issue 168, TASK-090)

Planner ruling of 29 December 2026, at the request of Coder B after the Product Owner's retest of the print fix (PR 169):
- **What the PO saw:** on the HP LaserJet M1005 class driver (Windows 11, screen scale 125%) the 72 mm sample still prints about 1.23 times too big. Our drawing is exact: the page is 210 x 297 mm at 600 dpi. Changing the Windows display scale made it fine, so the enlargement happens after our drawing and follows the Windows scale.
- **Ruler pages (TASK-090):** a diagnostic button in the Stage 0 test app only, with no change to real printing. The PO measured the first 9 bars: all printed 100 mm, so a plain drawing is right. The 80 mm sample still printed 89 mm wide, so the problem is in how a picture (bitmap) is sent to the printer. Coder B added pages that send a picture the way receipts are sent.
- **Next:** when the PO reports which pages are right, the Planner opens a fix ticket for the real printing code (TASK-091, DEC-141). TEST-020 stays open until the PO prints 72 mm at normal scale and confirms it.
- **No new test ID.** The Stage 0 build for the PO comes from the workflow `.github/workflows/stage0.yml` (manual start, any branch).

### DEC-141: Pictures print through StretchDIBits (Issue 168, TASK-091)

Planner ruling of 29 December 2026, after the Product Owner measured the third ruler build (TASK-090) on the HP LaserJet M1005 class driver:
- **Finding:** drawn bars and pictures sent with the plain Windows calls StretchDIBits and SetDIBitsToDevice are exact. Pictures sent through GDI+ DrawImage print about 1.25 times too big, which follows the Windows screen scale of 125%.
- **Ruling:** the fix is a real printing change and has its own ticket, TASK-091. `WindowsPrintSystem.Draw` sends pictures through StretchDIBits in device dots. It is built in the same PR as TASK-090 (PR 194), because it uses the same helper. QA reviews both tickets in that PR.
- **Rules for the fix:** every output that uses `Draw` keeps its size, place, margins, colours and Hindi text. Existing printing tests pass unchanged. PDF output does not change. No new test ID. TASK-091 must be Done before the version 1 gate TASK-079.
- **Checks by hand:** TEST-020 (80 mm sample and Hindi A4 page on the HP M1005 at 125%) and, before TASK-079, one receipt, one report card and one ID card printed from the real app.

## Fee rules requested in the Batch 2 review

All lines below were approved after Gemini Helium's review on 24 December 2026.

### RULE-01: Order in which a payment clears dues (Q-17, Q-18)
- Confirmed: the oldest unpaid dues are paid first.
- Confirmed: "oldest" means the earliest due date. "Previous dues" from before the software count as oldest.
- Confirmed: if several fees share a due date, they are shared out by the school's auto-fill mode (RULE-22). The late fine for that date is paid last.
- Confirmed: the clerk cannot skip an older due to pay a newer one.
- Confirmed: future months can be ticked only when this payment also clears everything already due. Each future month must be paid in full, so no loose advance is held.

### RULE-02: Sibling and manual discounts together (Q-20)
- Confirmed: the sibling discount is taken from the full fee first. The manual discount is then taken from what is left.
- Confirmed: total discounts can never be more than the fee. GST, if any, is worked out on the amount after discounts.
- Example: fee 1,000, sibling 10%, manual 20%. 1,000 - 100 = 900, then 900 - 180 = 720 to pay.
- Confirmed: fees already billed or paid are never changed when a sibling leaves.
- Confirmed (Q-37): each school chooses in Settings whether the remaining child keeps the discount until the school year ends, or loses it from the next month.
- Confirmed: a manual discount can be a percentage or a fixed rupee amount. It can never be more than what is left after the sibling discount.
- Rounding: see RULE-13.

### RULE-03: Accountant's limit for discounts and fines (Q-21)
- Confirmed: the limit is stored in Settings, a reason is required, and every approval is written to the audit trail (the permanent history of changes).
- Confirmed: the limit is a rupee total for each student in each school year, covering manual discounts and removed fines together. This stops a large discount being split into small ones.
- Confirmed: only the principal can change the limit, and that change is also recorded.
- Confirmed: the principal has a report of total discounts and removed fines given by each staff member.

### RULE-04: Cheque, UPI, card and bank payments (Q-23)
- Confirmed: a cheque is Pending, Cleared or Bounced.
- Confirmed: a bounced cheque reverses the payment cleanly, with an optional bounce charge.
- Confirmed: UPI, card and bank payments have an optional reference or UTR number (the bank's number for a transfer).
- Confirmed: a receipt is given when the cheque is received and says "Subject to cheque clearance". The dues are reduced at once.
- Confirmed: if it bounces, the receipt stays on record marked Bounced, and exactly the dues it paid become unpaid again with their original due dates. Late fines are then worked out as if that payment had not been made.
- Confirmed: each school sets the bounce charge in Settings. The default is no charge. It is added as a separate fee.
- Confirmed: a Cleared cheque can be changed to Bounced only by the principal, with a reason.
- Confirmed: a refund is blocked while its cheque is Pending. The cheque must be Cleared first.
- Confirmed: the Daily Collection Report shows Pending cheques separately from money received (cash, UPI, card, bank and Cleared cheques).

### RULE-05: Receipt numbers (Q-24)
- Confirmed: numbers restart every 1 April and start with the financial year, like 2026-27/0001.
- Confirmed: the number has at least 4 digits and simply grows after 9999 to 10000. A school with 5,000 students may pass 9,999 receipts in a year.
- Confirmed: the receipt date decides the financial year. The academic year is printed separately on the receipt.
- Confirmed: cancelled and bounced receipts keep their numbers, which are never used again.
- Confirmed: a receipt cannot be dated in a closed or earlier financial year. Only the principal can override this, with a reason.

## Rules approved in the Batch 3 review

Confirmed by the Product Owner after Gemini Helium's review, 24 December 2026.

### RULE-06: Refunds (Q-25)
- The principal picks the refund mode: cash, UPI or bank. It starts on the original payment mode.
- A reason is required. Each refund gets its own Refund Voucher number, linked to the original receipt.
- A refund can never be more than the net amount paid. A voided receipt cannot be refunded.

### RULE-07: Login and PIN (Q-27)
- After 5 wrong PIN tries, the PIN is locked and the full password is required.
- Passwords and PINs are stored only as hashes (scrambled so they cannot be read back).
- Restarting the app always requires a full login.

### RULE-08: Resetting the principal's password (Q-30)
- A recovery code works once and is stored only as a hash. A new code is created after use.
- Resets by a second admin are written to the audit trail.

### RULE-09: Correcting past attendance (Q-32)
- After 7 days, only the principal or an admin can edit.
- Every past edit records the old value, new value, user, date and time, and reason (the reason only after the 7 days, see DEC-119).

### RULE-10: Exam shares and missed exams (Q-35)
- Exam shares must add up to 100% before results can be finalised.
- Absent counts as 0 by default.
- For medical leave approved by the principal, either the exam is left out and the other shares are rescaled, or re-test marks are entered.
- Approved: if every exam is left out, no result is calculated and the student is flagged for the principal.

### RULE-11: Promotion with unpaid fees (Q-36)
- The software warns if fees are unpaid. If the principal promotes anyway, the dues move forward as arrears from the earlier session.

### RULE-12: Defaults for "each school chooses"
- Q-26: fees from the joining month onward.
- Q-37: keep the sibling discount until the current school year ends.

### RULE-13: One rounding rule everywhere
Requested in the review. Approved on 24 December 2026.
- Money is stored in whole paise, never as a decimal fraction.
- Every calculated amount (percentage discount, GST, late fine, salary part) is rounded to the nearest whole rupee. Exactly 50 paise rounds up.
- Rounding happens once, on each calculated amount, before it is added or subtracted.
- Example: 10% of 1,255 is 125.50, which becomes 126.

### RULE-14: Transfer Certificate with unpaid fees
- The unpaid amount is shown as a warning. Only the principal can allow the certificate, with a reason.

### RULE-15: Fee reminders
- Printed reminder slips, plus an Excel phone list for WhatsApp or SMS tools.

## Rules approved with the requirements

Confirmed by the Product Owner after Gemini Helium's review, 24 December 2026.

### RULE-16: Licence key and school name (REQ-10)
- When checking the key, spaces at the ends and capital or small letters in the school name are ignored.
- The app warns before the school name is changed, so a small edit does not make the key invalid by accident.

### RULE-17: Possible duplicate students (REQ-22)
- Warn only. Never block, because twins and children with the same name are real.
- Match on name and date of birth, or parent phone and first name, or SRN/APAAR ID if entered.

### RULE-18: Rounding on receipts (REQ-39, RULE-13)
- Partial payments must never leave a leftover balance of paise.
- Receipts show a clear Round-off line where rounding changed the total.

### RULE-19: Installing, updating and removing (REQ-67)
- The database is backed up automatically before any update changes it.
- Uninstalling never deletes school data unless the user confirms twice.

### RULE-20: Problem reports and exports (REQ-70, REQ-75)
- Problem reports never contain passwords, PIN hashes, recovery codes or licence keys, or student and parent details.
- Hindi must export correctly to Excel (.xlsx, or CSV in UTF-8 with BOM) and to PDF.

### RULE-21: Password-locked daily backups (Q-47)
- Daily backups run without asking staff for the password. The key is stored securely on that PC.
- Opening or restoring a backup on another PC needs the backup password or the Recovery Key.
- The Setup Wizard shows a strong "Print and keep safe" warning. If both the password and the recovery code are lost, the backup is locked forever.

### RULE-22: Auto-filling the amount received (Collect Fee)
Requested by the school clerk. Approved by the Product Owner and Gemini Helium, 24 December 2026.

**Flow:** The clerk types one total. The software shares it across the fee heads and shows Due, Auto-Allocated and Remaining, a Paid / Part paid / Overdue pill, "Balanced: ₹X / ₹X ✓" and a live white receipt preview.

**Modes:** The principal chooses one in Settings. Clerks cannot change it for a receipt.
- **Mode A, Priority Order (Setup Wizard default):** fill each head in the school's order, up to what is owed.
- **Mode B, Proportional:** share across unpaid heads (not the late fine) in the ratio of their unpaid balances.
- **Mode C, School Percentages:** the principal sets a target for each head. A head never gets more than it owes. Money left over, or meant for a head the student does not have, spills into the other unpaid heads.

**Order**
- The oldest unpaid month is cleared first, then the next (RULE-01).
- The late fine of a due date is filled last, after its regular heads.
- Future months can only be paid in full, after everything due is cleared.

**Permissions:** The boxes are read-only for accountants and clerks. Only the principal can change the split for one receipt, with a required reason and an audit entry.

**Exactness**
- The lines must add up to the Amount Received exactly. Save is off if they do not, or if the amount is above what is allowed.
- Rounding uses the Largest Remainder Method. Every share is first rounded down to a whole rupee. The rupees left over go one each to the heads with the largest fractions. A tie goes to the later head.
- The final lines are stored for each receipt, head and month. Reprints, refunds and bounced cheques use the stored lines. The formula is never run again.
- The printed receipt shows the split by head.

**Details approved on 24 December 2026**
- P1: the amount is typed in whole rupees.
- P2: in Mode C, spilled money is shared again by the same percentages among heads that still have room. Heads without their own percentage share "Others" by what they owe.
- P3: replaced by the Largest Remainder Method above. No head takes more than ₹1 of rounding.
- P4: the principal's override moves money between the regular heads of one month. It cannot skip an older month, fill the late fine early, or go above what a head owes.

### DEC-142: An AI helper is a future idea for version 3 or 4

Requested by the Product Owner (Waver), 29 December 2026, 07:38 UTC. It is an idea only: **no ticket, nothing is built now, and it must not delay version 1 or any stage.**
- **What the PO wants:** a small AI helper in version 3 or 4 that helps with tasks such as importing Excel files and tells the data about fees, students and so on whenever asked.
- **Starting thoughts (not approved in detail):** no model training is needed. The AI only understands the question, and the app finds the numbers itself with its normal rules and permissions, so it can only show what the person asking may see (ARCHITECTURE.md section 8). It only reads data. For Excel it suggests which columns match and a person checks before anything is saved. It never writes a password, PIN, key or personal detail to a log.
- **To decide before it starts, with its own approved decision:** whether it runs on the school PC or online (student data privacy, cost, Hindi quality, memory on a small PC). Version 1 stays 100% offline (RULE-15).

## Future v2 ideas

Requested by the Product Owner, 25 December 2026. These are ideas only. They do not change the first version (v1) or its 80 tickets, and no v1 ticket may build or prepare for them.

- **Optional add-ons,** starting with WhatsApp and SMS reminders for parents and teachers.
  - Each add-on runs as a separate program, outside the main app. It reuses the idea of the separate helper from DEC-06 and TASK-077, so a failing add-on cannot stop the app.
  - It is off until a school chooses to turn it on, and its use is written to the history.
  - It receives only what one message needs. It never gets the database location, keys or passwords.
- **v1 stays 100% offline.** Fee reminders in v1 are printed slips and an Excel phone list (RULE-15).
- **To decide before v2:** sending a message needs the internet and shares phone numbers with an outside company. This needs its own approved decision first.

### DEC-143: TEST-023 is never done on a PC with school data (29 Dec 2026)
Planner ruling after the Product Owner said the real Windows 10 PC is a school computer with important data and will not be cut off from power.
- **TEST-023 is a force-stop of a virtual machine**, as TEST_PLAN.md says. The earlier note that it may be done on the real Windows 10 PC with a 5-second power-button hold (written on 28 December, under TEST-203) is **withdrawn**: no real PC with school data is powered off for a test.
- **Where:** UTM on the Product Owner's Mac (Intel Mac: Windows 10 22H2 x64 or Windows 11 x64; Apple-chip Mac: Windows 11 ARM64, which runs the x64 Stage 0 app by emulation, while Windows 10 ARM cannot), or a virtual machine on a Windows PC with the host disk cache off, or a spare PC with nothing important on it.
- **What it blocks:** TEST-023 is a required check of the Stage 1 gate (TASK-051) and through it TASK-079. It may wait until the other hand checks are done. Nothing else is blocked by it. TEST-025 already passed 50 of 50 sudden stops of the app, and TEST-221 and TEST-232 passed; TEST-023 adds the hard stop of a whole machine during saving.
- **Dark mode (P2, found by the Product Owner on 29 Dec):** the Staff attendance page showed a white panel and default Windows tabs in Dark mode (the tab controls had no theme style). QA's numbers BUG-646, 648, 650 and 652 belong to the fix (PR 208). The automatic Gallery check now also fails in Dark when text has too little contrast on its background.

### DEC-144: TEST-023 passed in a virtual machine (30 Dec 2026)
Planner record, from the Product Owner's photos of the Stage 0 test app in a Windows 11 virtual machine on the Mac.
- **First run:** check 1 found 2813 receipts (written down 2200), check 2 found 4847 (4831), check 3 **FAILED** (7434 receipts found, 7800 written down), check 4 found 8439 (8200). Every receipt was whole with no missing number. The Product Owner says the number meant was 7200 and 7800 was mistyped. That is from memory and the number was not photographed. It fits the other checks, where more receipts were found than written down (by 613, 16 and 239; with 7200 the difference would be 234).
- **Second run:** the Product Owner pressed "Start this test again", which clears the count and keeps the earlier lines in the report. Check 5 found 1272 (written down 1200), check 6 found 2390 (2200), check 7 found 3179 (3160). Every receipt was whole with no missing number. The row shows Passed (3 of 3 good force-stops).
- **Ruling:** TEST-023 is **passed**, and the mistyped check 3 stays in the report as it happened. The test app keeps one failure until the test is started again, so the first run could not pass, which is the intended rule.
- **How it works (checked in the code):** the saving program writes "saved N" after receipt N is committed, for every receipt, with write-ahead logging and full sync, so the number on screen is never ahead of the disk. A written-down number higher than the receipts found would mean a mistyped number or a real loss, which is why a clean second run was asked for.
- **What is left:** TEST-023 no longer blocks the Stage 1 gate (TASK-051) or TASK-079.

### DEC-145: Stage 1 checklist lines ticked on the Product Owner's word (30 Dec 2026)
Planner record, from the Product Owner's answers of 30 December and QA's notes on PR 211.
- **Ticked in `TEST_PLAN.md` section 6, Stage 1:** the licence key unlocked the app, a new school set up in about 10 minutes, the end-of-day cash count, a newer version kept the data, and each role saw its own Home screen. All five are the Product Owner's own word.
- **Ticked in Stage 0 (QA's BUG-677):** TEST-020, TEST-025 and TEST-026, with their dates. "I sent back the report from each PC" stays open with a note.
- **Left open, with a note on the line:** the private key on two sticks (backups on two sticks is not the same thing), the split over several fees (amounts not confirmed), and the setup and photo screens in Light and Dark (the photo screens were not named).
- **Still not done by the Product Owner:** cancel a receipt, bounce a cheque, make a refund (steps sent), TEST-219 (needs the Product Owner's choice), and TEST-247. QA does TEST-133.
- **TEST-132, the made-up month,** passed in CI (QA, PR 211), so that line of TASK-051 can be ticked.
- **BUG-667 (P3, the CI log hides retry lines): fixed in PR 206** (corrected in DEC-146; this line first said "accepted"). **BUG-677 (P3): fixed here.**

### DEC-146: corrections to the Stage 1 checklist and the small Gallery faults (30 Dec 2026)
Planner record, from QA's verdict on PR 213 (BUG-679, BUG-681, BUG-683) and the tab fixes of PRs 212 and 214.
- **Reopened (QA's BUG-681):** "each role's Home screen" is open again until the Product Owner says whether each number opened the list it came from. "Set up a new school in under 10 minutes" is open again, because the Product Owner said "about 10 minutes". Both are in DEC-145 as ticked; this entry replaces that.
- **Ticked (QA's BUG-683):** TEST-192 and TEST-216 (Windows 10, DEC-116), TEST-221 (DEC-143). In TASK-051, TEST-125, 126 and 217 have passed, so only **TEST-219** is open on that line.
- **Report from each PC:** stays open; `docs/stage0/README.md` takes the place of those reports and the Product Owner may close the line.
- **Faults in the Gallery, all P3 and found by QA:** BUG-654 (outline of the first tab cut on the left) fixed in PR 212. BUG-666 (top of the outline cut on Students and Staff) and BUG-668 (the "Unpaid leave" heading loses 2 px at 1080 x 560) fixed in PR 214. BUG-670 (the smallest-window check looked at the wide page) and BUG-672 (the Staff column too narrow for an ordinary name) are in a small pull request of Coder C.
- **Rule:** a further purely cosmetic P3 on this page is logged and ruled later; it does not hold the Gallery pictures for TEST-133.

### DEC-147: more passed tests ticked, and one more small Gallery fault (30 Dec 2026)
Planner record, from QA's verdicts on PRs 215 and 216.
- **Ticked (QA's BUG-674 and BUG-676):** in TASK-051 the lines for TEST-192, 216 and 221 and for TEST-232; in the Product Owner's checklist the backup restored on the other PC (TEST-126, 29 Dec) and the first-time person who collected a fee (TEST-134, 29 Dec, 4 minutes 4 seconds).
- **BUG-670 and BUG-672** are fixed in PR 215. The final Gallery pictures for TEST-133 are the ones of PR 215's run.
- **BUG-685 (P3, with 40 staff the new name check on the Month tab finds no name and says nothing):** logged and ruled for later. It is a weak check, not a visible fault, so it does not hold the pictures.
- **Still open for Stage 1:** TEST-219 (the Product Owner's choice), TEST-133 (QA looks at the pictures), TEST-247 (a real PC), cancel receipt, bounced cheque and refund by hand, the two lines reopened in DEC-146, the report, and every line still empty in TEST_PLAN section 6, Stage 1 (QA's BUG-687).

### DEC-148: Stage 1 and Stage 2 hand checks passed on 30 Dec, TEST-219 by the automatic check, and what the checks found (30 Dec 2026)
Planner record. The Product Owner's own words are the source for the results. Everything was done in Practice mode on the Windows 11 laptop, on a build older than PRs 218 to 225.
- **Passed (Stage 1 checklist):** cancel a receipt (5,000 unpaid again), bounced cheque (2,500 unpaid again), refund (voucher R-0002), admit a student and see the right fees (TEST-247: the sister was offered, 1,800 now plus 4,650 later equals the 6,450 on the form, the picture survived closing the app. The same check found that a student chosen for one section was saved in the other: the mouse wheel and the trackpad changed the focused drop-down list, fixed in PR 218. Nobody has repeated the admission since then, so that is an open line below), and the Home page (each number opened a list, tried as several roles: "mostly every option"; the Product Owner asked for it to be marked as working).
- **Passed (Stage 2 checklist):** a punch file imported twice, a missing OUT shown for review, marks and results and a report card saved as a PDF (the real paper print stays in TASK-079), a Transfer Certificate with dues needing the principal, and the bus-stop fee (totals only). The new school year (check 7) and the salary month (check 9) wait for the `--stage2` school below.
- **TEST-219 (the Product Owner's choice, 30 Dec 14:40 UTC):** the Product Owner chose that the AUTOMATIC check counts and that no hand test is done. It was not seen on a real PC. The automatic part (BackupPageTests and the Gallery's BackupCheck.Restoring) was green on 30 Dec with main at 8b95d72 (QA, PR 226). QA checks it again on the final Stage 1 build, after the open pull requests are merged. This closes DEC-145's open line.
- **Rulings:** (1) The Practice school's own date starts on 24 Dec 2026 and moves one day per real day (DEC-85), so a punch file is dated 24 Dec and a Thursday is a day off until it is unticked in the shift. (2) The wording "Add them under Settings, Subjects" on Exam setup is right: the page is named Subjects. (3) For a report card, remarks are saved BEFORE results are finalised; an unlock is by the principal on the Results page with a reason. (4) `TestSchool.exe --stage2` (PR 224) makes a made-up school, in an empty data folder only, for the new-year and salary checks. It is not the Practice school and changes no rule. It is used on a PC that has no real school data.
- **Fixed by coders (QA passed):** closed drop-down lists changed value on the mouse wheel and the trackpad (P2, PR 218); a fee due today read "Not due yet" and now reads "Due today", Info, dot (P3, PR 218, added to UI_GUIDE.md); the staff drawer's buttons were clipped (PR 218); segmented buttons and Profile tabs at 125% (QA's BUG-689 and BUG-691, PR 222); the salary "saved" message came before the list was read again, which failed the Gallery check on main (Issue 180, PR 223). QA's P3s BUG-678, 680, 682, 684 and 686 were fixed in PR 219.
- **In progress:** window edges when maximised and the Windows 11 snap layouts (PR 220, QA's BUG-688, 690 and 692); trackpad and wheel scrolling over text boxes, date boxes, tables and the Exams and Transport pages, and the scroll speed to follow the Windows setting (PR 221); QA's P3s BUG-695 and BUG-697 for the photo change (a small pull request of Coder B). **Merged:** the ID card and report card photo now fills its frame by a centre crop (PR 225, 30 Dec 14:48 UTC); `TestSchool.exe --stage2` is in PR 224.
- **Logged, ruled later (P3, after Stage 1):** the white Windows title bar in Dark mode (no dark title bar is asked for from Windows); a clerk's "Issue and print" on a Transfer Certificate stays active when dues are owed (the save is refused); "Save as PDF" on certificates and report cards (a PDF printer set to A4 works today); the Practice school should come with a few subjects so Exams can be tried; the report card's "50% (absent 0 of 1 days)" should show half days; Finalise should warn when students have no remark, because remarks lock with it; ID card photo position chosen by the user; BUG-685 and BUG-693 (QA's weak-check notes).
- **Still open for Stage 1:** admit one student again on a build with PR 218, choose a section, turn the wheel over the list, and check the section on the profile (QA's BUG-706); the Product Owner's other checklist lines, TEST-133 (QA looks at pictures from a build with all these fixes), and the report. Not copied here: photos, names and phone numbers from the checks.

### DEC-149: the 30 Dec afternoon: scroll, windows, the new-year school and the CI limit (30 Dec 2026)
Planner record, from QA's verdicts on PRs 220 to 232. It finishes the "In progress" line of DEC-148.
- **Merged on 30 Dec (each after QA PASS on its exact head, both CI checks green):** PR 220 (window edges when maximised, the Windows 11 snap layouts; QA's BUG-688, 690 and 692 fixed), PR 229 (QA's BUG-698, a quick second click on the maximise button), PR 227 (QA's BUG-695 and BUG-697, the photo change), PR 224 (`TestSchool.exe --stage2`; QA's BUG-694, 696 and 702 fixed: Class 4 no longer passes out, and Class 5 has a Tuition fee of 1,000 so its fees are made), PR 223 and PR 230 (the Gallery faults of Issue 180: the salary drawer ordering and the Payroll "marking a payslip as paid says nothing" check, which looked too early), PR 221 (the wheel and the trackpad reach the page over text boxes, date boxes and tables; the speed follows the Windows "lines to scroll" setting; QA's BUG-699 P2, the import page tables moved 3 pixels a notch, and BUG-701 P3, a wheel beside an open list scrolled the page, were fixed before the PASS) and PR 232 (the Windows job may take 45 minutes).
- **A real Windows screen is not the Linux or Wine screen:** the app window overhangs its screen by 8 pixels on every side when maximised on real Windows (Coder C, PR 229), so the padding of PR 220 is needed. QA's Wine measure of 0 pixels was not the real value.
- **CI limit raised from 30 to 45 minutes (PR 232, QA's BUG-710 closes with this record):** the Windows job of the main build 52800727679 was cancelled at 30 minutes and 3 seconds in its last steps, with every test already passed, because two or three runs shared the machines. Tests take about 22 minutes of the Windows job. Making it faster comes before the repository goes private, when the free minutes of a private repository count (TASK-079, DEC-124). The limit is not a reason to skip a test.
- **A random red, not waived (Issue 231):** `ClockTests.A_cancel_after_the_pause_still_resumes_the_machine` in the T-52 Attendance tests failed once on Linux in PR 221 (`Assert.False(machine.Paused)`) and passed on its one re-run. It is a race and it is fixed by a coder (TASK-084 owner), not skipped.
- **Main builds of 30 Dec:** run 52800727679 was cancelled at the 30-minute limit and its files must not be used (it still holds `gallery-pictures`, `setup-file` and `test-school`, but without PR 221; only `licence-maker` is missing). Run 52812729432 (main at b4c4d8b, with PR 224) is green and holds `setup-file`, `test-school`, `gallery-pictures` and `licence-maker`. Run 52824352005 (main at 3e04ea3, with all of the above including PR 221) is the build for the Product Owner's scroll-speed check on the laptop and for QA's TEST-133.
- **Still open:** the scroll and trackpad feel on the Product Owner's laptop (Transport, the four Exams tabs, the import page, and the speed against the Windows setting); TEST-133 (QA looks at the pictures of run 52824352005, which the Product Owner downloads for QA); the Stage 2 hand checks 7 (a new school year) and 9 (a salary month), done on a PC with an empty data folder from the `--stage2` school; BUG-706 (admit a student again, choose a section, turn the wheel over the list); the rest of the Stage 1 report. Not copied here: photos, names and phone numbers from the checks.

### DEC-150: the laptop scroll check (31 December 2026)

- **Scroll fix works on the Product Owner's laptop:** with the setup file of run 52824352005 (main at 3e04ea3, PR 221) the Product Owner reported on 31 Dec that gestures work fine and the scrolling speed is fixed. The pages tried were not named and the import page is not confirmed, so the import page stays on the open list. This closes the scroll and speed part of the open item in DEC-149; the other lines of that item stay open.
- **Wording fix (QA's BUG-703, P3):** the line about run 52800727679 in DEC-149 now says it was cancelled and its files must not be used, because it holds three of the four files without PR 221.

### DEC-151: full screen, ID cards, and two faults from the laptop (31 December 2026)

Results from the Product Owner's Windows 11 laptop in Practice mode, with the setup file of run 52824352005.

- **Confirmed fine by the Product Owner:** the full screen window (PR 220: the top bar shows whole when maximised); the ID card on screen, where the wide photo fills its frame (PR 225); the photos inside the card. An old PDF seen in a video was most likely made before PR 225, so it proves nothing.
- **Fault 1, Issue 235 (PR 237):** on Fees, Receipts, with a receipt's side panel open, the Total at the bottom was cut short with dots. Rule from now on: a money total is never shortened with dots in any table. The fix is in the shared table, so Receipts, Unpaid fees and the student Fees tab are covered. QA failed the first version (BUG-705, P2): an open side panel still hid part of the total. The ruling is in DEC-152. Cheques, Reports, Payroll and Transport have no total row of their own. The proof is in the existing UI-15 and UI-16 checks, with no new test ID. The Product Owner should look again on the laptop after it merges.
- **Fault 2, Issue 236 (PR 238):** with the Windows 11 snap layouts, choosing 50-50 left School Manager about 70% of the screen wide, because the smallest window was 1080 units wide (70% of a 1920 screen at 125% scaling). The smallest window width is now **540** units, so half a screen works at 1920 x 1080 (100%, 125%, 150%) and at 1366 x 768 (100%, 125%). Below 820 the top bar drops the app and user names and the search box shrinks; tabs and footer text wrap. Pages narrower than 1080 keep a 992 width and scroll sideways, with nothing cut (PageLeast in the shell; it was 940 before PR 238's fix for BUG-716 and BUG-720). The window height rule is unchanged (560). Known limits, accepted until the Product Owner says otherwise: 1366 at 150% (half is 455 units) is below 540; the setup wizard keeps 1080. The existing TEST-200 shell check now also runs at 960, 768, 683, 640, 546, 540 and 1080 wide in both themes, with no new test ID. The Product Owner should snap the real window once at 125%. UI_GUIDE.md section 2 is updated.
- **Wording fix (QA's BUG-712, P3):** the DEC-150 heading is now the same level as the other decisions.
- **Still open:** the import page scroll; TEST-133; the Stage 2 hand checks 7 and 9; the 13 checklist answers.

### DEC-152: the list stays visible beside an open side panel (31 December 2026)

The Planner's ruling on QA's BUG-705 (P2) in PR 237, Issue 235.

- **Rule:** when a side panel is open on Receipts or Unpaid fees, the list gets a right margin as wide as the panel, so the panel never lies over the list. UI_GUIDE section 6 already says the list stays visible. Wide text columns may shrink with dots. Amounts and totals never do.
- **Proof:** the existing UI-15 and UI-16 checks compare the right edge of every total with the left edge of an open panel (red before the fix, green after). No new test ID.
- **Added after QA's later rounds on PR 237 (BUG-717, BUG-719, BUG-725), accepted by the Planner:** (1) the rule covers every list that has a total row and can have a side panel beside it, so also the Fees tab of a student's profile, and the Print panel of Receipts counts as a side panel; (2) it holds also when the panel is already open as the page or tab is shown; (3) when the table is too narrow beside an open panel, spare columns are hidden (Receipts drops Collected by, Class, Paid by and Date; Unpaid fees drops Phone, Oldest due, Class and Days late), and they come back when the panel closes; amounts and totals never shrink; (4) if the keyboard was on a hidden column's cell, closing the panel puts it on the chosen row.
- **Also on 31 Dec (Product Owner, laptop, made-up Stage 2 school):** check 9 (a salary month) passed: Staff A 22,000; Staff B 20,166 (Basic 18,333 and Allowance 1,833, each rounded to a rupee by RULE-13; the calculator's 20,166.66 is the same sum before rounding). Check 7 (a new school year) passed: 16 moved up, 2 stay, 0 passed out, 216 fees made, Class 5 A has 3 students, Farah Test and Ravi Test still owe the old 9,000 each (18,000), and a backup was made at the start. Two small faults found, both in Issue 240: the page keeps the old dates after the start, and the top bar keeps the old backup time until the Backup page is opened. The backup before the year starts is listed as "Back up now" (kind Manual); no schema change is made for a label.
- **Stage 2 hand checks:** all seven are now done. TASK-070 still waits for TASK-051 and the Product Owner (DEC-134).

### DEC-153: Attendance rows in a narrow window (31 December 2026)

The Planner's ruling on QA's question in PR 238 (Issue 236) and the work in Issue 242 (PR 245). The coordinator chose option A for the Product Owner; it is easy to change later.

- **Problem:** the five mark buttons are 502 wide. In a half-width window (683 or 546 wide) they do not fit beside a student's name, and a teacher could mark the wrong child.
- **Rule:** at every window width down to 540, the roll number, the name and the five buttons of a student are in view together, with no sideways scrolling needed. From about 1080 wide the buttons stand beside the name. Below that they stand on the line under the name. At 546 wide the buttons are a little narrower (about 88 units each instead of 100) and still stand on one line; no text is cut (QA's BUG-741, measured from the code; the earlier wording "two lines, never shrink" was wrong). A long name wraps onto a second line and is never cut with dots. QA added (BUG-727): when the buttons stand under the name there is clear space or a thin line between students, so that a row of buttons is clearly nearer to its own name than to the next one.
- **Proof:** the existing Attendance check (class of 42) at 1080, 683 and 546, with no new test ID.

- **Added after QA's round on PR 245 (BUG-731, P2):** when a teacher moves up the class with the keyboard, the name, the roll number and all five buttons of the chosen student must all be in view, not only the button (Shift+Tab too). Proof: the same Attendance check, with the keyboard on student 20 and Up pressed 15 times at 683 and 546.

### DEC-154: Small faults collected in one ticket, and the Windows check (31 December 2026)

- **Issue 247 (PR 248, Coder C)** collects five P3 faults, which are fixed too and not waived: the clerk's Transfer Certificate button is greyed with a reason when dues are owed; the Practice school comes with a few subjects; the report card shows half days right (English and Hindi); Finalise warns when students have no remark; QA's weak-check notes BUG-685 and BUG-693 become real checks. No new test IDs.
- **Still ruled for later (needs a design decision):** the white Windows title bar in Dark mode, "Save as PDF" on certificates and report cards, and the ID card photo position chosen by the user.
- **Gallery checks that failed at random (Issue 180, PR 244, merged 31 December):** every wait now stops with an error after 10 seconds and reads the screen again, so a slow machine no longer fails a check by chance. QA passed it with slow parts put in on purpose, under Wine. A real busy Windows machine was not tested.
- **Before the repository becomes private (DEC-124, TASK-079):** QA asked that the Windows CI job be made faster (about 25 minutes). It is logged for then; it holds nothing now.
- **Stage 1 check list:** the 12 open lines in TEST_PLAN section 6 stay unticked until the Product Owner answers; TASK-051 is ticked only then. TEST-133 (Gallery pictures): QA saw the pictures of run 52824352005 and did **not pass** it (Issue 250): the screens look good, but the pictures are not complete (BUG-733, P2 picture tool; BUG-735, 737 P3). It is passed only after Issue 261 is fixed and QA has seen one new set from a build with PRs 237, 238 and 245 (QA's BUG-743).

### DEC-155: main pages fit a half-width window without sideways scrolling (31 December 2026)

The Product Owner snapped School Manager to half the screen (the snap works since PR 238) and found Students cut: the page kept a 992 width and scrolled sideways, so the start of each name was hidden and Status, the search box and Print ran off the right edge. He read this as "it cuts things and info".

- **Rule, replacing the DEC-151 sentence "pages narrower than 1080 keep a 992 width and scroll sideways" for the main pages:** at every window width down to 540 a main page shows what a clerk needs **without sideways scrolling**. The filter row wraps onto more lines, buttons wrap or move under the list, **spare columns are hidden** (kept: name, class or section, status, the key money or contact column; the hidden ones stay in the profile, in Excel and in print), names wrap and are never cut with dots, and the first column is never hidden by scrolling. Wider windows look as before.
- **Also (from the Product Owner's Fees check at full size):** the filter row, search box and buttons above a list stay clear of an open side panel at every width (a right margin as wide as the panel; when under 300 units would remain beside the panel, the panel takes the whole page).
- **Work:** Issue 253. PR 254 does Students (part 1); part 2 is the audit of Dashboard, Fees, Receipts, Unpaid fees, Staff, Exams, Transport, Reports, Cheques, Payroll, Backup and Settings at 683 and 546, fixing the daily ones and listing the rest for a ruling. Proof: the existing Gallery and shell checks, no new test ID.
- **Tabs (Issue 258, also from his Settings photo):** wherever tabs wrap onto a second row there are at least 8 units between tabs on a row and 6 between rows, done once in the shared tab style (QA's BUG-739 is the same fault).

### DEC-156: Light or Dark follows the PC (31 December 2026)

- **Found by the Product Owner:** after switching to another user the program went back to Light. By design the choice was saved per user (`app_user.theme`, default LIGHT) and applied at login, so a user who never pressed the button was Light.
- **Rule:** the mode on screen stays at login. The Light/Dark button still saves the choice on the current user's row, and the login screen uses the last user's value as before. No schema change. Same in Practice mode and in a real school. Easy to change back to per-person modes if the Product Owner asks. Work: Issue 255.

### DEC-157: the Admin has a Home page (31 December 2026)

- **Found by the Product Owner (Practice mode):** the Admin's Home said "This page is not built yet." UI-05, UI-06 and UI-08 and TASK-053 cover every other role.
- **Rule (UI_GUIDE, next to UI-08):** a plain page with no money anywhere (DEC-82): a greeting with name and date; buttons only to the pages this admin may open (the same permission checks as the menu); backup status with a link to the Backup page; the last 10 entries of the audit list with user, time and kind of change and no money values (left out if the admin cannot open the audit list); nothing that shows passwords, PINs, keys or codes. Narrow windows follow DEC-155. Work: Issue 256 (P2).
- **Confirmed on 31 December by the Product Owner:** the Admin has no Fees page, the student side panel shows no fee amounts or buttons, and the full profile has no fee button.

### DEC-158: the Gallery pictures, and the failed-save proof (31 December 2026)

- **Issue 261 (P2):** QA's BUG-733 (the 1366 pictures are empty from 1080 to 1366, the setup pictures lose the Next button, dialogs cut, scrolled pictures equal the top ones, a Dark picture equal to the Light one, no pictures of four Settings tabs), BUG-735 (a cancel panel marks the wrong receipt in the list) and BUG-737 ("September 2026" cut on the Fees tab) are fixed in one ticket. The Gallery itself must fail the run when a picture has an empty right or bottom edge or two differently named pictures are the same.
- **Issue 260 (test only):** the plug-pull hand line cannot be timed by hand (a fee saves in a fraction of a second). TEST-023 already stopped the virtual machine 3 times mid-receipt on 30 Dec with no half receipt. A test with an injected failure on the last row of Collect Fee (and Cancel receipt if cheap) proves that no receipt, line, day book row or change of what is owed is left, in the existing collect-fee test class and with no new TEST-nnn ID. The line is ticked when that test is merged.
- **Setup files:** run 52976993967 (main 25aca0a) and run 52992917673 (main 58814e3, with PR 244 and 245). On the first run the Product Owner confirmed the Fees Total beside an open receipt panel, the 50-50 snap and the new school year page. Also confirmed: the Section box on New admission no longer changes with the trackpad (the profile shows the chosen section), Hindi name search works, and the import page scrolls when the window is short.
- **CI:** a random Windows failure on a docs PR (`SetupCheck.Pc.DeleteRoot`, `school.db.setup` still open) is Issue 251, fixed in PR 252.

### DEC-159: narrow-window rulings from PR 268, and what is merged (31 December 2026)

The Planner's rulings on QA's BUG-758 (P2) and BUG-760 (P3) in PR 268 (Issue 253, part 2: Receipts and Unpaid fees at half width).

- **BUG-758 (one receipt row in view at 546 wide and 576 high):** a page narrower than 700 gets a least height of 460, so it scrolls **down** and never sideways. Excel and Print may sit below the edge at first, but they must be reachable by scrolling down, and the check proves that.
- **BUG-760 (which column hides first):** on Receipts and Unpaid fees the spare-column order of DEC-152 wins over the default of DEC-155. Class hides before the Receipt number (Receipts) and before Days late (Unpaid fees), because on a money list those two are what the clerk acts on. The class stays in the side panel, the profile, Excel and print. The DEC-155 default "keep class or section" stays for the other pages.
- **Merged on 31 December (each with a QA pass on its exact head and both CI jobs green):** PR 263 (tests: a failed Collect Fee or Cancel receipt save leaves nothing half saved, six cases, Issue 260), PR 257 (Light or Dark follows the PC, DEC-156), PR 254 (Students at half width, DEC-155), PR 248 (five small fixes, Issue 247), PR 259 (tab spacing in the shared tab strip, DEC-155).
- **Plug-pull line:** ticked in TEST_PLAN with the note that the hand test could not be timed.
- **Setup file:** run 53020633684 (main dffd540) has PR 263, 257, 254 and 248. Tab spacing (PR 259), the Gallery pictures (Issue 261), Admin Home (Issue 256) and the other pages at half width (PR 268) come in a later file.

### DEC-160: half-width rulings from PRs 284 to 310 (1 January 2027)

The Planner's rulings from QA's findings while Issue 253 part 2 (pages at half width) was built. Every merge had a QA pass on its exact head and both CI jobs green. Main was at PR 310 when this was written.

- **Settings:** every section fits now (`SettingsPage.NotYet` is empty). Settings owns the History tab and its wrapping. **Cheques:** Status hides last, and the cheque number is in the question. **Collect fee:** Status hides, Due does not, below 640 wide; the receipt goes under the form below 960 wide (these are page widths, about 90 to 100 less than the window; the five Paid by buttons stand in two rows at about 546, BUG-852). **Staff list:** Job hides before Phone, and the Phone column is wide enough for one line. The clerk's Class wraps; the accountant's home receipts list shows Student, Amount and Status only.
- **Open report (BUG-773, BUG-775):** the paper scrolls sideways only inside its own frame, in any window under 992 (960 included). The page has a greater least height under 760, at least 260 of the paper is in view, and the page scrolls down.
- **Fee types (BUG-777):** the Tab order is the reading order. **Never hide a column that carries meaning** (Shifts Status, Staff shifts Next): hide the spare columns first (BUG-785).
- **Payroll:** payslips hide Paid days, Advance, Earnings and Deductions before Name, Net pay and Paid.
- **Staff attendance (PR 296):** Month hides, in this order, Hours, Days off, Holidays, Unpaid leave, Paid leave and Half day; Staff, Present, Late, Absent and To review stay. Everyone hides Source, then Hours. The table of bad dates has "Machine" go first (BUG-844). The freeze of BUG-842 (P0: the table measured 440 and 428 in a loop) is fixed by fitting again only when the table gets narrower.
- **Exams:** the page asks which tab is shown (PR 286), and the checks open the real Exams page with that tab shown (BUG-789). The dead Left/Right handler is gone from the report view (BUG-783). Results follow the scroll, the percent column is wide enough for 100.00%, and after Save the keyboard returns to the student's Decision box (DEC-48). Marks: a word and its box stay together when the line wraps (BUG-820), and the wide window looks as before (BUG-824).
- **Report cards (PR 292):** the list is 260 wide beside the card above 660 and the card goes under the list below 660. Choosing a student always brings the card into view (BUG-826, BUG-828, BUG-840). The checks use a class of 40 with long names and must end (BUG-836, BUG-838).
- **Refund (PR 294, PR 309):** the reason for the grey button also shows in the footer beside the button (BUG-832). The Refund column is 120 and the Paid column 112, so a ten-lakh amount keeps its last digit (BUG-834).
- **Daily book:** the drawers take the page as Beside and the head as KeepClear (BUG-797). The checks open pages inside the real wrapper (BUG-795). The space between the parts of the day's row stands on the right of each part, and the last button has none, so "Print" does not wrap at 546 (BUG-848).
- **Admission (PR 300):** the fee table stands at the left under its heading (BUG-846). **Import (PR 299):** in the rows to fix only the admission number hides; in brothers and sisters only Number hides. `StudentsPage.FitsNarrow` is general: the list, or a shown view that fits (Profile, Admission, Import).
- **Header buttons (PR 303):** BesideOrBelow asks for the room it needs in a wide window and keeps the old right-edge ArrangeOverride for stretched rows (BUG-799, BUG-809).
- **Import punches (PR 301):** stays its own window, at most 760 x 720 and never larger than the free part of the screen, with Esc closing it (BUG-803, BUG-805, BUG-807). Esc closes an open list or calendar first and only then the window (BUG-811, BUG-813, PR 305 and 308, shared `EscapeGate`). The late punch and match ID windows use it too (BUG-850, PR 311).
- **ListTable (PR 307, PR 310):** the fitted width is written down only when it really fitted and is reset when the width is 0. That closes the Payroll race of Windows CI (the table was "fitted to 0" when out of sight). The check `FitsAfterBeingHidden` is now red with the old code (BUG-815).
- **The shared tick box** wraps long words (CheckBox.xaml DockPanel).
- **CI:** the Gallery watchdog is 12 minutes (PR 295), and the step "Keep the Gallery pictures" in `ci.yml` is now 12 minutes too (QA's BUG-801: it took 342 of 360 seconds, and an incomplete picture set would have gone unnoticed).
- **Merge order rule:** when one PR keeps missing its QA pass because main moves, other merges wait until it is in. A new CI run can start on the same commit when a draft is marked ready; the latest run of each job must be green.
- **Merged on 1 January 2027:** PR 284 to 293, 295 to 299 and 301 to 310 (294 Refund, 296 Staff attendance, 300 Admission, 302 and 304 and 306 Daily book, 305 and 308 Esc, 307 and 310 ListTable race). Gallery pictures on main: 327.
- **Setup files (this week):** runs 53043125382, 53053258171, 53069007009, 53100731179, 53136047480 and 53179843931 (main 2dc3ab4, with PR 310's check only after it).
- **Still open:** TEST-133 is all 7 points of UI_GUIDE section 12 on every Stage 1 screen; QA checks it with the new Gallery pictures (DEC-106), and the Product Owner only looks at the Hindi marks and at Light and Dark on the real PC. Collect fee at 540 to 546 wide: the footer breaks "Balanced: ₹4,000" into pieces (QA's BUG-856, P2, its own PR before version 1). Reset Admin (TASK-083) waits until the repository is private (DEC-124).

### DEC-161: paid-until date in licence keys, before the release (2 January 2027)

The Product Owner asked to lock features when a school stops paying. An offline app can only lock by a signed date, so the key format must carry one. The Product Owner chose (1 January 2027): **"Before release, date field only."** The plan is in the Claude Doc "Licence and customer manager plan".

- **Now (TASK-093):** a version 2 key = byte `2`, two bytes for the days since 1 January 2020, then the cleaned school name, signed as today. The app reads the date but **locks nothing and shows nothing**. Reason: once schools are installed, a format change forces every school to update.
- **Keys already made keep working** and never expire (version 1). The DEC-89 test key is version 1.
- **Past date is still valid** in TASK-093. Only the tests and the command line tool use the date.
- **LicenceMaker** `make` gets an optional `--paid-until yyyy-mm-dd`. LicenceMakerWindow is not changed.
- **Later, after the release (separate tickets, not planned yet):** warnings, read-only after grace days, renewal codes, the customer list app, a clock check, an online check. These need answers the Product Owner has not given: grace days (suggested 10), payment periods (monthly or 3, 6, 12 months), where the customer list is kept, a password on the private key (reverses part of DEC-35) and a third copy of it. **The date field does not depend on any of them.**
- The private key is never given to anyone (DEC-35); only the public key and the test key are in the repository.
- **Done (2 January 2027):** TASK-093 was merged as PR 317 after a QA pass on its exact head. The stored bytes are checked (1 January 2020 is `0, 0`, 6 June 2199 is `255, 255`).
