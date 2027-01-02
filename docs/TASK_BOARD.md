# Task Board

**Status:** Approved on 24 December 2026 (DEC-12). Stage 1 is unlocked since 25 December 2026 (DEC-27).
**Size:** 93 tickets (TASK-060 is closed, so 92 are to be built) and 256 tests, in 4 stages (TASK-090 is a small print diagnostic in the Stage 0 test app for Issue 168, DEC-140, and TASK-091 is the print size fix that follows from it, DEC-141; no gate waits for TASK-090, but TASK-079 waits for TASK-091; TASK-082 to TASK-086 are the direct T-52 link tickets added by the Product Owner, DEC-124; TASK-087 to TASK-089 are the ID card houses, styles and printer PDFs added by the Product Owner, DEC-125; TASK-080 is a small tool ticket added by the Product Owner, DEC-105; TASK-081 is the certificate look added by the Product Owner, DEC-121; TASK-093 puts the paid-until date into new licence keys before the release, DEC-161).
**Who uses it:** the Junior Developer takes one ticket at a time. The QA Tester checks it before the next one starts. Two tickets may run at the same time when neither needs the other, each with its own branch and pull request. The Product Owner chooses them. The first pairs are TASK-009 with TASK-014 (DEC-27), and TASK-010 with TASK-028 (DEC-29).

## 1. Stages

| Stage | Tickets | Count | Tests | Ends when |
|---|---|---|---|---|
| Stage 0: Prove the technology | TASK-001 to TASK-008 | 8 | 23 | TASK-008 is passed |
| Stage 1: Setup, students, fees and daily book | TASK-009 to TASK-051 | 43 | 176 | TASK-051 is passed |
| Stage 2: Attendance, exams and certificates | TASK-052 to TASK-070 | 19 | 38 | TASK-070 is passed |
| Stage 3: Transport, salaries and direct T-52 link | TASK-071 to TASK-079, and TASK-080 to TASK-089 | 19 | 19 | TASK-079 is passed (TASK-080, TASK-081, TASK-082, TASK-083, TASK-085, TASK-086, TASK-087, TASK-088 and TASK-089 do not hold up the gate; TASK-084 does) |

A stage does not start until the gate of the stage before it is passed. **Also (DEC-134, 28 December 2026):** by the Product Owner's order TASK-071 to TASK-076 may be built now that all Stage 2 code is merged; the gates TASK-070 and TASK-079 are not passed by this. A *gate* is a final check that must succeed. **One exception (DEC-110):** by the Product Owner's order of 26 December 2026, Stage 2 starts while the Stage 1 gate (TASK-051) and the installer ticket (TASK-050) stay open. The Stage 2 gate (TASK-070) still needs TASK-051 to be passed. **Also (DEC-124):** the T-52 tickets TASK-077 and TASK-086 may start now in parallel; TASK-078 starts after TASK-077 and TASK-059; TASK-082, TASK-084 and TASK-085 start after TASK-078 (TASK-085 also needs TASK-086).

## 2. Rules for every ticket

**Before starting**
1. Read the whole ticket, then only the sections and IDs it names. SCHEMA.md is long, so read only the tables listed.
2. Check that every ticket it depends on is Done.
3. If the files disagree, follow this order: DECISIONS, ARCHITECTURE, SCHEMA, BUSINESS_RULES, UI_GUIDE, TASK_BOARD.
4. If something is missing or unclear, **stop and ask the Senior Developer**. Do not guess, and do not add features. If only the Product Owner can decide, open an Issue with the label `needs-user` (DEC-19).

**While working**
1. Change only the files in the ticket. A small change elsewhere is allowed only if the ticket cannot work without it, and it must be named in the hand-over note.
2. Do not add or update packages. Do not change the database script.
3. Money is whole paise. Every database value is a parameter. Every action checks its permission.
4. Never log or show passwords, PINs, codes, keys or personal details.
5. Write tests with the code, not after it.

**A ticket is Done when**
1. Every acceptance box is ticked and every edge case is handled.
2. All tests in the ticket pass, and so do all older automatic tests.
3. There are no build warnings.
4. Screens pass the checklist in UI_GUIDE.md section 12.
5. Both GitHub checks, Windows and Linux, are green on the latest commit (DEC-15).
6. The QA Tester has written PASS.

**Hand-over note:** write it in the pull request description, and name the commit to review (DEC-19). Use the HANDOFF REPORT FOR QA TESTER format from the Junior Developer's role message. Add test results, and anything not tested and why.

**Status words:** To do, Doing, In review, Done, Blocked.

## 3. Where the code lives and runs

- The code needs one private GitHub repository. Each ticket is one branch and one pull request (a proposed change that is checked before it joins the main code).
- The coder's cloud computer runs Linux. It can compile everything and run the Auto, Data and Print tests.
- **Windows** tests run on the Product Owner's Windows 11 PC and the Windows 10 virtual machine. GitHub also builds and tests every pull request on its own Windows and Linux machines (DEC-15). Do not change `.github/workflows/ci.yml`.
- **Manual** tests need a person.

## 4. Things to know

- **Bus fees before Stage 3:** a school that starts with Stage 1 can add an ordinary fee type called "Bus fee". Stage 3 helps it change over without charging twice.
- **Blocked tickets:** TASK-083 (Reset Admin) waits until the repository is private (DEC-124). No sample file or SDK is needed for the T-52 any more.
- **Teacher logins** start in Stage 2, because teachers have nothing to do in Stage 1.

## 5. All tickets

| Ticket | Title | Stage | Priority | Depends on | Status |
|---|---|---|---|---|---|
| TASK-001 | Solution skeleton and build rules | 0 | P0 | Nothing | Done |
| TASK-002 | Open the locked database correctly | 0 | P0 | TASK-001 | Done |
| TASK-003 | Protect and recover the data key | 0 | P0 | TASK-002 | Done |
| TASK-004 | Calm Teal light and dark, with the Collect Fee sample | 0 | P0 | TASK-001 | Done |
| TASK-005 | Hindi A4 page and Windows printing | 0 | P0 | TASK-001 | Done |
| TASK-006 | Hindi 80mm receipt picture | 0 | P0 | TASK-005 | Done |
| TASK-007 | Power-cut and speed checks | 0 | P0 | TASK-002, TASK-003 | Done |
| TASK-008 | Stage 0 test app and report | 0 | P0 | TASK-004, TASK-006, TASK-007 | Done (DEC-27) |
| TASK-009 | Money, Indian numbers and years | 1 | P0 | TASK-008 | Done |
| TASK-010 | Create and upgrade the database | 1 | P0 | TASK-008 | Done |
| TASK-011 | Saving, history, results and permissions | 1 | P0 | TASK-009, TASK-010 | Done |
| TASK-012 | Make and restore backups | 1 | P0 | TASK-003, TASK-011 | Done |
| TASK-013 | Backup timing and start-up checks | 1 | P0 | TASK-012 | Done |
| TASK-014 | Buttons, boxes and messages | 1 | P0 | TASK-004 | Done |
| TASK-015 | Tables, drawer and pop-ups | 1 | P0 | TASK-014, TASK-011 | Done |
| TASK-016 | Main window, menu and problem screen | 1 | P0 | TASK-015, TASK-013 | Done |
| TASK-017 | Login, PIN lock and password reset | 1 | P0 | TASK-016 | Done |
| TASK-018 | Users | 1 | P1 | TASK-017 | Done |
| TASK-019 | Licence key | 1 | P1 | TASK-011 | Done |
| TASK-020 | Classes, sections and subjects | 1 | P1 | TASK-016 | Done |
| TASK-021 | Settings pages, calendar and printers | 1 | P1 | TASK-020, TASK-005, TASK-006 | Done |
| TASK-022 | Fee types and class amounts | 1 | P0 | TASK-021 | Done |
| TASK-023 | Setup wizard | 1 | P0 | TASK-022, TASK-017, TASK-019, TASK-012 | Done |
| TASK-024 | Student records and duplicate checks | 1 | P0 | TASK-020 | Done |
| TASK-025 | Create each student's fees | 1 | P0 | TASK-022, TASK-024 | Done |
| TASK-026 | Discounts | 1 | P0 | TASK-025 | Done |
| TASK-027 | Late fines | 1 | P0 | TASK-025 | Done |
| TASK-028 | Share a payment across fees | 1 | P0 | TASK-009 | Done |
| TASK-029 | Auto-fill settings page | 1 | P1 | TASK-028, TASK-021 | Done |
| TASK-030 | Save a payment | 1 | P0 | TASK-028, TASK-026, TASK-027 | Done |
| TASK-031 | Real receipts on A4 and 80mm | 1 | P0 | TASK-030, TASK-006 | Done |
| TASK-032 | Collect Fee screen | 1 | P0 | TASK-031, TASK-029, TASK-015 | Done |
| TASK-033 | Principal changes a split | 1 | P1 | TASK-032 | Done |
| TASK-034 | Receipt list, reprint and cancel | 1 | P0 | TASK-032 | Done |
| TASK-035 | Cheques | 1 | P0 | TASK-034 | Done |
| TASK-036 | Refunds | 1 | P1 | TASK-035 | Done |
| TASK-037 | Unpaid fees and reminders | 1 | P1 | TASK-032 | Done |
| TASK-038 | Daily book and expenses | 1 | P1 | TASK-036 | Done |
| TASK-039 | Count cash | 1 | P1 | TASK-038 | Done |
| TASK-040 | Student list and profile | 1 | P0 | TASK-025, TASK-015 | Done |
| TASK-041 | New admission | 1 | P0 | TASK-040, TASK-026 | Done |
| TASK-042 | Import students from Excel | 1 | P1 | TASK-041 | Done |
| TASK-043 | Quick search | 1 | P1 | TASK-034, TASK-040 | Done |
| TASK-044 | Home screens for the office | 1 | P1 | TASK-037, TASK-039, TASK-041 | Done |
| TASK-045 | Fee and money reports | 1 | P1 | TASK-039, TASK-037 | Done |
| TASK-046 | History page | 1 | P1 | TASK-034 | Done |
| TASK-047 | Backup page | 1 | P0 | TASK-013, TASK-017 | Done |
| TASK-048 | Practice mode | 1 | P1 | TASK-044, TASK-042 | Done |
| TASK-049 | About page and problem report | 1 | P2 | TASK-016 | Done |
| TASK-050 | Installer, update and uninstall | 1 | P0 | TASK-023, TASK-047 | Done (Windows 11 and Windows 10 22H2 passed, Issue 76) |
| TASK-051 | Stage 1 check and release | 1 | P0 | TASK-050, TASK-048, TASK-045, TASK-046, TASK-043, TASK-040, TASK-018, TASK-033, TASK-049 | To do |
| TASK-052 | Staff records | 2 | P0 | Stage 1 code merged (DEC-110) | Done (PR 103, PR 113) |
| TASK-053 | Teacher logins and home | 2 | P0 | TASK-052 | Done (PR 108) |
| TASK-054 | Mark student attendance | 2 | P0 | TASK-053 | Done (PR 110) |
| TASK-055 | Attendance register and reports | 2 | P2 | TASK-054 | Done (PR 137) |
| TASK-056 | Machines, shifts and leave | 2 | P1 | TASK-052 | Done (PR 104) |
| TASK-057 | Work out a staff day | 2 | P0 | TASK-056, TASK-054 | Done (PR 122) |
| TASK-058 | Staff attendance page | 2 | P1 | TASK-057 | Done (PR 129) |
| TASK-059 | Import punches from a file | 2 | P0 | TASK-058 | Done (PR 133) |
| TASK-060 | Realtime T-52 file preset | 2 | P1 | TASK-059 | Closed (DEC-124: not needed, the direct link replaces it) |
| TASK-061 | Exams, shares and grades | 2 | P0 | TASK-053 | Done (PR 114) |
| TASK-062 | Enter marks | 2 | P0 | TASK-061 | Done (PR 131) |
| TASK-063 | Work out results | 2 | P0 | TASK-062 | Done (PR 132) |
| TASK-064 | Results and moving up | 2 | P0 | TASK-063 | Done (PR 135) |
| TASK-065 | Report cards | 2 | P0 | TASK-064 | Done (PR 152) |
| TASK-066 | Start a new school year | 2 | P0 | TASK-064 | Done (PR 155) |
| TASK-067 | Certificates | 2 | P1 | TASK-054 | Done (PR 125, PR 126) |
| TASK-068 | Student ID cards | 2 | P2 | TASK-067 | Done (PR 136) |
| TASK-069 | Exam reports | 2 | P2 | TASK-065 | Done (PR 156) |
| TASK-070 | Stage 2 check and release | 2 | P0 | TASK-051, TASK-065, TASK-066, TASK-067, TASK-059, TASK-055, TASK-068, TASK-069 | To do |
| TASK-080 | Licence maker window | 3 | P2 | Stage 1 code merged (DEC-110) | Done (PR 117) |
| TASK-081 | Certificate look: ready designs or the school's own letterhead | 3 | P2 | TASK-067 | Done (PR 138, PR 139) |
| TASK-082 | Fix Clock for the T-52 | 3 | P2 | TASK-078 | Done (PR 162) |
| TASK-083 | Reset Admin for the T-52 | 3 | P2 | TASK-082 | Waits until the repository is private, after version 1 (DEC-124) |
| TASK-084 | Large-log test and trial of the T-52 link (with the real machine) | 3 | P0 | TASK-078 | To do |
| TASK-085 | Staff today view | 3 | P2 | TASK-078, TASK-086 | Done (PR 159) |
| TASK-086 | Late first punch needs the Principal's approval | 3 | P2 | TASK-058 | Done (PR 149) |
| TASK-087 | Houses and the student's ID card address | 3 | P2 | TASK-067 | Done (PR 154) |
| TASK-088 | ID card styles, colours and preview | 3 | P2 | TASK-068, TASK-087 | Done (PR 160) |
| TASK-089 | Print-ready ID card PDFs for an outside printer | 3 | P2 | TASK-088 | Done (PR 167) |
| TASK-090 | Stage 0 print ruler pages (Issue 168) | 0 | P2 | TASK-008 | Done (PR 194, PR 198) |
| TASK-091 | True-size pictures on printer drivers (Issue 168) | 0 | P0 | TASK-090 | Done (PR 194, PR 198) |
| TASK-092 | Try again when another program holds a key file (BUG-661) | 1 | P3 | TASK-003 | Done (PR 204) |
| TASK-093 | Paid-until date in new licence keys (no locking yet) | 1 | P2 | TASK-023 | Done (PR 317) |
| TASK-071 | Bus routes, stops and vehicles | 3 | P1 | TASK-070 | Done (PR 171) |
| TASK-072 | Bus students and fees | 3 | P0 | TASK-071 | Done (PR 177, PR 186) |
| TASK-073 | Salary parts and staff salaries | 3 | P0 | TASK-070 | Done (PR 174) |
| TASK-074 | Staff advances | 3 | P1 | TASK-073 | Done (PR 179) |
| TASK-075 | Work out a payslip | 3 | P0 | TASK-074 | Done (PR 172) |
| TASK-076 | Payroll run and payslips | 3 | P0 | TASK-075 | Done (PR 181) |
| TASK-077 | T-52 reader, pretend machine and machine interface | 3 | P0 | TASK-056 | Done (PR 142) |
| TASK-078 | Direct link to the Realtime T-52: storage, job and screens | 3 | P1 | TASK-077, TASK-059 | Done (PR 144, 153) |
| TASK-079 | Final check and version 1 release | 3 | P0 | TASK-072, TASK-076, TASK-078, TASK-084, TASK-091, TASK-093 | To do |


## Stage 0: Prove the technology

### TASK-001 — Solution skeleton and build rules

- **Phase / Milestone & Priority:** Stage 0, P0
- **Depends On:** Nothing
- **Objective:** Create the empty solution with every project, pinned versions and automatic rule checks, so later tickets have a safe place to work.
- **Spec References:** DEC-13, DEC-14, DEC-08, DEC-10, ARCHITECTURE.md sections 2, 3 and 14

**Files to Create / Modify**
- SchoolManager.sln
- Directory.Build.props
- Directory.Packages.props
- global.json
- .gitignore
- src/ (7 projects)
- tests/ (6 projects)
- tests/SchoolManager.Structure.Tests/ProjectRulesTests.cs, PackageRulesTests.cs, SourceRulesTests.cs
- docs/README.md

**Detailed Implementation Instructions**
1. Create the 7 source and 6 test projects with the exact names and references in ARCHITECTURE.md section 3. Desktop and Attendance.Helper target `net10.0-windows`. The rest target `net10.0`.
2. In `Directory.Build.props` set nullable on, warnings as errors, invariant culture off, and `EnableWindowsTargeting` true so the solution compiles on Linux.
3. Put every version from ARCHITECTURE.md section 2 in `Directory.Packages.props` with central package management and transitive pinning. No project file may contain a version.
4. Write the structure tests: project references match the table, no forbidden SQLite package appears in any `project.assets.json`, no hex colour outside the Desktop `Theme/` folder and the exact file `src/SchoolManager.Printing/Common/PrintTheme.cs`, and the money code rule in ARCHITECTURE.md section 14 for every folder named `Money/`, `Fees/`, `Payroll/`, `DailyBook/` and `Transport/`. Also check that in Desktop only `App.xaml.cs` uses Data or Printing.
5. Desktop shows one empty window titled "School Manager".

**DO NOT Touch / Out of Scope**
- No screens, database or business code.

**Acceptance Criteria**
- [ ] `dotnet build` and `dotnet test` pass on Linux and on Windows.
- [ ] Adding a wrong project reference, a forbidden package or a hex colour makes a test fail. Show this once in the hand-over note, then remove it.

**Edge Cases to Handle**
- The only SQLite packages allowed are `Microsoft.Data.Sqlite.Core`, `SQLite3MC.PCLRaw.bundle`, `SQLite3MC.PCLRaw.lib`, `SQLite3MC.PCLRaw.provider` and `SQLitePCLRaw.core`. Any other SQLite package fails, even an unknown one.
- Ordinary code passes: `items.Single()`, and text such as "Receipt #1001".

**Required Tests / Verification for Tester Agent:** TEST-001, TEST-002, TEST-003

### TASK-002 — Open the locked database correctly

- **Phase / Milestone & Priority:** Stage 0, P0
- **Depends On:** TASK-001
- **Objective:** Make the one class that opens every database connection, in the approved SQLCipher 4 format.
- **Spec References:** DEC-09, SCHEMA.md section 3, ARCHITECTURE.md section 6

**Files to Create / Modify**
- src/SchoolManager.Data/Connection/DbConnectionFactory.cs, DataKey.cs
- tests/SchoolManager.Data.Tests/DbConnectionFactoryTests.cs

**Detailed Implementation Instructions**
1. Call `SQLitePCL.Batteries_V2.Init()` once at start.
2. Run the commands in SCHEMA.md section 3 in that exact order: `cipher`, `legacy`, `key`, then the rest. Then read `sqlite_master` once, so a wrong key fails at once.
3. `DataKey` holds 32 random bytes from `RandomNumberGenerator`. It has no `ToString` output and clears its memory when disposed.
4. Check that the key text is exactly 64 hex digits before building the key command. Never log that command.
5. Read back `foreign_keys`, `journal_mode` and `synchronous`, and fail if they are not 1, wal and 2.
6. Throw a `DatabaseException` that carries only the plain message. TASK-011 turns it into a `Result`.
7. Turn connection pooling off, so a file is free as soon as its connection closes.

**DO NOT Touch / Out of Scope**
- No tables and no key storage.

**Acceptance Criteria**
- [ ] A new file does not begin with the text "SQLite format 3".
- [ ] The separate SQLCipher 4 program opens the file with the same key.
- [ ] Opening with a wrong key returns the plain error "This data could not be unlocked."

**Edge Cases to Handle**
- File missing: "The data file was not found." Folder missing: "The data folder was not found." Read-only folder: "The data folder is read-only. Allow changes to it and try again."
- A plain SQLite file and a wrong key both give "This data could not be unlocked." A file whose size cannot be a locked database gives "This file is not a School Manager database." A random file of the right size looks the same as a wrong key, so it gives the first message.
- Two connections at once: the second waits up to 5 seconds, then returns "The data is busy. Please try again."

**Required Tests / Verification for Tester Agent:** TEST-004, TEST-005, TEST-006, TEST-007

### TASK-003 — Protect and recover the data key

- **Phase / Milestone & Priority:** Stage 0, P0
- **Depends On:** TASK-002
- **Objective:** Store the data key so Windows opens it silently, and so the backup password or Recovery Key can bring it back.
- **Spec References:** DEC-09, DEC-16, DEC-17, RULE-21, RULE-41, ARCHITECTURE.md section 6

**Files to Create / Modify**
- src/SchoolManager.Data/Keys/KeyStore.cs, WrappedKey.cs, RecoveryKey.cs, IKeyProtector.cs, DpapiProtector.cs
- tests/SchoolManager.Data.Tests/KeyTests.cs, KeyQaTests.cs

**Detailed Implementation Instructions**
1. `IKeyProtector` has a real Windows version using DPAPI for the current Windows user, and a test version for Linux.
2. Password and Recovery Key copies use PBKDF2-SHA256 with 600,000 rounds and a random 16-byte salt, then AES-256-GCM with a random 12-byte nonce. Store the version, salt, rounds, nonce, tag and result as JSON.
3. The Recovery Key is 20 random bytes shown as 8 groups of 4 characters from these 32: `0123456789ABCDEFGHJKMNPQRSTVWXYZ`. When typed, O is read as 0, and I and L as 1. Spaces and every kind of dash are ignored, including the long dashes – and — that Word and email programs make.
4. Save key files by writing a temporary file and renaming it.
5. Keep the password copy on the PC in `password.json`, beside the Recovery Key copy (DEC-16).
6. Accept a stored copy only if writing it again gives exactly the same text. Do this for the Windows copy, the password copy and the Recovery Key copy.
7. If a copy cannot be saved, or its temporary file cannot be removed, give only the plain message in ARCHITECTURE.md section 6. The older copy stays as it was.
8. Accept only 600,000 rounds. Any other number means the file is damaged, so a changed file can never freeze the app.

**DO NOT Touch / Out of Scope**
- No screens. No backup files.

**Acceptance Criteria**
- [ ] The key opens silently for the same Windows user, and fails for another Windows user until the password or Recovery Key is entered.
- [ ] Changing one character in a stored key file makes it fail safely with a plain message.

**Edge Cases to Handle**
- Key file missing: "The saved key was not found. Enter the backup password or Recovery Key." Unreadable or wrong shape: "The saved key is damaged. Enter the backup password or Recovery Key."
- Wrong password: "That password is not right." Wrong Recovery Key: "That Recovery Key is not right." No hint about what was close.
- A changed salt, nonce, tag or result looks the same as a wrong password, so it gives the "not right" message. This is accepted. Do not add a checksum.

**Required Tests / Verification for Tester Agent:** TEST-008, TEST-009, TEST-010, TEST-011, TEST-198

### TASK-004 — Calm Teal light and dark, with the Collect Fee sample

- **Phase / Milestone & Priority:** Stage 0, P0
- **Depends On:** TASK-001
- **Objective:** Build the colour and type files, and one sample screen that proves the approved look works in WPF.
- **Spec References:** DEC-07, DEC-20, UI-14, UI_GUIDE.md sections 2 to 6

**Files to Create / Modify**
- src/SchoolManager.Desktop/Theme/Colors.Light.xaml, Colors.Dark.xaml, Type.xaml, ThemeService.cs, Controls/Button.xaml, TextBox.xaml, StatusPill.xaml
- src/SchoolManager.Desktop/Fonts/
- tools/Stage0/ (new WPF project)
- tests/SchoolManager.Structure.Tests/ColourTests.cs

**Detailed Implementation Instructions**
1. Create every colour in UI_GUIDE.md section 3 with the exact names. Both files must have the same names.
2. Bundle Inter and Noto Sans Devanagari, and refer to them by their pack address, not by the PC's fonts.
3. Switch themes by swapping the one colour dictionary. Use `DynamicResource` for colours.
4. Do not use WPF's `ThemeMode`, which is experimental. Do not add a UI library.
5. Build the Collect Fee sample from the UI-14 wireframe with fixed made-up data, including रोहन शर्मा. The receipt area stays white in both themes.

**DO NOT Touch / Out of Scope**
- No real fee logic, saving or navigation.

**Acceptance Criteria**
- [ ] At 1366 x 720 with the sidebar open, nothing is cut off, all five payment buttons are on one row, and the fee table has no scroll bar of its own.
- [ ] Switching theme changes every colour at once, with no restart and no animation.

**Edge Cases to Handle**
- Below 1200 units wide, the sidebar folds. The check sets only the size, and never folds the sidebar itself. Windows High Contrast uses the system colours.

**Required Tests / Verification for Tester Agent:** TEST-012, TEST-013, TEST-014

### TASK-005 — Hindi A4 page and Windows printing

- **Phase / Milestone & Priority:** Stage 0, P0
- **Depends On:** TASK-001
- **Objective:** Prove that a Hindi receipt can be saved as a PDF and printed on the HP LaserJet 1005.
- **Spec References:** DEC-03, DEC-13, DEC-22, UI_GUIDE.md section 10, ARCHITECTURE.md section 9

**Files to Create / Modify**
- src/SchoolManager.Printing/Common/PrintFonts.cs, PrintTheme.cs, PrinterService.cs, IPrinterService.cs
- src/SchoolManager.Printing/Fonts/
- src/SchoolManager.Printing/Receipts/SampleReceiptA4.cs
- tests/SchoolManager.Printing.Tests/

**Detailed Implementation Instructions**
1. Register Noto Sans and Noto Sans Devanagari from the app's own files, and turn system fonts off in QuestPDF.
2. Set the QuestPDF Community licence in one place.
3. Put every print colour in `PrintTheme.cs`. Other printing files use its names, never a hex value.
4. Make the two-copy A4 receipt from UI_GUIDE.md section 10 with sample data that includes क्ष, ट्यू, कृष्ण and द्य.
5. `PrinterService` lists printers, draws each page at 300 dpi, and prints it at true size through the Windows print system. The page picture is released after each page to save memory.

**DO NOT Touch / Out of Scope**
- No real receipts from the database.

**Acceptance Criteria**
- [ ] The PDF looks right when drawn by two different PDF engines. A person opens it in two viewers in TASK-008.
- [ ] The page picture sent to the printer has whole Hindi letters, true size and the cut line in the middle. The paper test is TEST-017 in TASK-008 (DEC-22).

**Edge Cases to Handle**
- No printer, printer off, or paper size not A4: a plain message, and the app keeps working.
- The HP LaserJet 1005 relies on the PC to prepare pages. If a 300 dpi page fails, try 200 dpi and record both results.

**Required Tests / Verification for Tester Agent:** TEST-015, TEST-016

### TASK-006 — Hindi 80mm receipt picture

- **Phase / Milestone & Priority:** Stage 0, P0
- **Depends On:** TASK-005
- **Objective:** Make the 80mm receipt as a pure black and white picture that any thermal printer driver can print.
- **Spec References:** DEC-03, DEC-22, DEC-23, UI_GUIDE.md section 10, ARCHITECTURE.md sections 9 and 14

**Files to Create / Modify**
- src/SchoolManager.Printing/Receipts/SampleReceiptThermal.cs, src/SchoolManager.Printing/Common/BlackWhite.cs
- tests/SchoolManager.Printing.Tests/ThermalTests.cs, tests/SchoolManager.Printing.Tests/Approved/receipt-80mm.png

**Detailed Implementation Instructions**
1. Draw a 72 mm wide page with the height of its content, at 203 dpi, exactly 576 dots wide.
2. Turn every dot into pure black or white with one fixed limit. Do not use grey patterns.
3. Add a "Print at true size on A4" choice, for use until a thermal printer is bought.

**DO NOT Touch / Out of Scope**
- No direct printer commands (ESC/POS). Everything goes through the Windows driver.
- Sending the picture to a real 80mm printer is in TASK-021 (DEC-23).

**Acceptance Criteria**
- [ ] The picture is 576 dots wide and has only two colours.
- [ ] The picture matches the approved picture, and one changed digit makes the test fail (DEC-23).
- [ ] On the A4 page sent to the printer, the picture is 72 mm across, give or take 1 mm. The ruler test on paper is TEST-020 in TASK-008 (DEC-22).

**Edge Cases to Handle**
- A very long student name wraps to a second line. 40 fee lines still make one picture.

**Required Tests / Verification for Tester Agent:** TEST-018, TEST-019

### TASK-007 — Power-cut and speed checks

- **Phase / Milestone & Priority:** Stage 0, P0
- **Depends On:** TASK-002, TASK-003
- **Objective:** Prove that a sudden stop never leaves half a payment, and measure speed on real PCs.
- **Spec References:** DEC-02, DEC-24, REQ-63, ARCHITECTURE.md sections 6, 12 and 13, SCHEMA.md section 13

**Files to Create / Modify**
- tools/Stage0/CrashWriter/ (small console program), tools/Stage0/CrashCheck.cs, SpeedCheck.cs, SampleData.cs

**Detailed Implementation Instructions**
1. `CrashWriter` uses the real script `0001_initial.sql` and saves receipts with their lines, one transaction each, without stopping.
2. `CrashCheck` starts it, kills it at a random moment, reopens the data, runs `integrity_check`, and checks that every receipt equals the sum of its lines. Repeat 50 times.
3. `SpeedCheck` fills 5,000 students, about 240,000 fees and 40,000 receipts, then times a search, one student's fees, the unpaid list and saving a receipt. It also records memory.
4. Add a "Keep saving" mode, and a "Check after restart" button. The Product Owner force-stops the virtual machine while it is saving, starts it again, and presses the button. This is closer to a real power cut than killing a program.

**DO NOT Touch / Out of Scope**
- No repair tools.

**Acceptance Criteria**
- [ ] 50 of 50 sudden stops leave good data, with no half receipt and no missing number.
- [ ] Results are saved to a text file with the PC's memory and processor.
- [ ] "Keep saving", "Check after restart" and the speed check are ready to use. The Product Owner's tests by hand, TEST-022 and TEST-023, are in TASK-008 (DEC-24).

**Edge Cases to Handle**
- Not enough disk space: stop with a plain message, and leave no huge files behind.

**Required Tests / Verification for Tester Agent:** TEST-021

### TASK-008 — Stage 0 test app and report

- **Phase / Milestone & Priority:** Stage 0, P0
- **Depends On:** TASK-004, TASK-006, TASK-007
- **Objective:** Join the checks into one simple app that the Product Owner can run on the UTM virtual machine and the Windows 11 PC, with one report to send back.
- **Spec References:** DEC-08, DEC-11, DEC-20, DEC-22, DEC-24, DEC-25, DEC-27, ARCHITECTURE.md section 13

**Files to Create / Modify**
- tools/Stage0/MainWindow.xaml, Checks/, ReportWriter.cs, README-STAGE0.md
- build/publish-stage0.sh
- src/SchoolManager.Desktop/SchoolManager.Desktop.csproj (the licence line only)

**Detailed Implementation Instructions**
1. One window with a row for each check in ARCHITECTURE.md section 13, a **Run** button, and Passed, Failed or Not tested.
2. Checks a person must judge (printing, looks) ask a yes or no question and allow a note.
3. Add "Save key test" and "Open key test", to try the Recovery Key on the second PC.
4. Add the paper checks moved from TASK-005 and TASK-006: print the Hindi A4 receipt on the HP LaserJet 1005, print the 80mm sample at true size on A4 and measure 72 mm, and save the A4 receipt as a PDF to open in two viewers.
5. The start-up check opens and closes the app 20 times.
6. Add yes or no questions for the Collect Fee sample: Light and Dark, 100% and 125% scaling, High Contrast, the Tab order, and minimise, maximise and close. If there are two screens, include maximising on the second one. Opening the menu in a narrow window is a known fault of the sample (BUG-022), so do not ask about it.
7. Publish as a self-contained win-x64 folder in a zip. Nothing needs to be installed.
8. First fix error NETSDK1152, which stops `dotnet publish tools/Stage0 -r win-x64 --self-contained`. The Desktop and Printing projects both send out the same `OFL-NotoSansDevanagari.txt`. In `SchoolManager.Desktop.csproj`, change `Fonts\OFL-*.txt` to `Fonts\OFL-Inter.txt`, because Printing already brings the other one. Do not switch the error off. All three licence files must still be in the published `Fonts` folder. The Senior Developer tried this change on main, and it works.
9. Add the checks moved from TASK-007: the speed check, "Keep saving" and "Check after restart". Tell the user to write down the last receipt number before each force-stop. After the restart, ask for that number, and fail the check if fewer receipts are found.
10. The report lists the Windows version, memory, processor, screen scaling, printer driver name and every result. It has no personal details.
11. `README-STAGE0.md` explains, in plain English, how to run it on both PCs. It says that speed in the virtual machine does not count.
12. `README-STAGE0.md` also says, for each of the 3 force-stops: after the restart, press **Check after restart** first, and only then **Keep saving**. If "Keep saving" had reached its limit of 200,000 receipts, it starts with new data, and the receipts to be checked are gone. Show the same short reminder beside the two buttons.
13. Speed check, memory: after filling the data, release the memory that filling used. Then note the memory in use many times while the timing runs. The highest of these must be 350 MB or less, or the row is Failed (BUG-034, DEC-25). Also write down the highest memory since the app opened, for information only.
14. Start-up check: write down the slowest start, and say that the 5-second target is tested later with the real login screen (DEC-25). It does not change Passed or Failed.

**DO NOT Touch / Out of Scope**
- Do not start Stage 1 work in this ticket.

**Acceptance Criteria**
- [ ] The publish command works with no error, and all three font licences are in the zip.
- [ ] The zip runs on Windows 10 22H2 x64 and on Windows 11 without installing anything.
- [ ] **To merge:** the QA Tester passes everything that can be checked without the two real PCs, and lists the tests that need a real PC as NOT TESTED (DEC-25).
- [ ] **Gate, after the merge:** accepted by the Product Owner in DEC-27, from a real Windows 10 PC. The raw report goes in `docs/stage0/` when it arrives. TEST-020, 023, 025 and 026 are still open, and are in TASK-051.

**Edge Cases to Handle**
- If the app does not start on Windows 10, stop. Report the exact message to the Senior Developer. Do not switch to .NET Framework without a decision.

**Required Tests / Verification for Tester Agent:** TEST-024, TEST-022, TEST-017

## Stage 1: Setup, students, fees and daily book

### TASK-009 — Money, Indian numbers and years

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-008
- **Objective:** Build the basic calculation parts that every other ticket uses.
- **Spec References:** REQ-39, RULE-13, RULE-18, RULE-23, RULE-44, DEC-05

**Files to Create / Modify**
- src/SchoolManager.Domain/Money/Money.cs, Rounding.cs, IndianFormat.cs, AmountInWords.cs
- Time/FinancialYear.cs, AcademicYear.cs
- Students/TextCleaner.cs
- tests/SchoolManager.Domain.Tests/

**Detailed Implementation Instructions**
1. `Money` wraps a `long` of paise, with add, subtract, compare and a checked multiply. No conversion to or from decimal types.
2. `Rounding.ToRupee` follows RULE-13 exactly. `Percent(money, basisPoints)` uses whole-number math only.
3. `IndianFormat` gives ₹2,16,400 and leaves out paise when they are zero. It also reads "4,000", "₹4000" and "4000".
4. `AmountInWords` uses Crore, Lakh, Thousand, Hundred, and paise when present.
5. `FinancialYear.For(date)` runs April to March. `AcademicYear.For(date, startMonth)` uses the school's month.
6. `TextCleaner` applies NFC, trims, and joins repeated spaces.

**DO NOT Touch / Out of Scope**
- No database code.

**Acceptance Criteria**
- [ ] Every example in RULE-13 and RULE-23 is a test.
- [ ] The word "Million" cannot be produced.

**Edge Cases to Handle**
- ₹0, ₹1, ₹99,99,99,999, 1 paisa, 31 March, 1 April and 29 February.
- Input such as "4000.50", "-5", "4k" and Hindi digits is refused in whole-rupee boxes with a plain message.

**Required Tests / Verification for Tester Agent:** TEST-027, TEST-028, TEST-029

### TASK-010 — Create and upgrade the database

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-008
- **Objective:** Create the full approved database and upgrade it safely in future.
- **Spec References:** SCHEMA.md sections 2, 11 and 12, TBL-01 to TBL-73, RULE-19

**Files to Create / Modify**
- src/SchoolManager.Data/Migrations/0001_initial.sql, Connection/MigrationRunner.cs, FirstRunRows.cs
- tests/SchoolManager.Data.Tests/MigrationTests.cs, TriggerTests.cs

**Detailed Implementation Instructions**
1. Copy `schema/0001_initial.sql` without any change and embed it in the project.
2. Follow SCHEMA.md section 12: compare versions, call a backup hook, run new files in one transaction, then check foreign keys and integrity.
3. Add the first-run rows from SCHEMA.md section 11 and every setting from BUSINESS_RULES.md section 12.

**DO NOT Touch / Out of Scope**
- Do not change any table. If one looks wrong, stop and ask.

**Acceptance Criteria**
- [ ] A new database has 73 tables, 2 views, 94 indexes and 35 triggers.
- [ ] Every trigger has a test that tries the forbidden action.

**Edge Cases to Handle**
- A failure halfway leaves the old version working.
- A database newer than the app gives "This data was saved by a newer version. Please update the app."

**Required Tests / Verification for Tester Agent:** TEST-030, TEST-031, TEST-032

### TASK-011 — Saving, history, results and permissions

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-009, TASK-010
- **Objective:** Build the shared parts of every action: one transaction, one history row, one permission check.
- **Spec References:** DEC-01, DEC-16, DEC-26, DEC-28, DEC-32, REQ-13, REQ-18, RULE-42, RULE-44, SCHEMA.md sections 2 and 4, TBL-03, TBL-06, TBL-08, ARCHITECTURE.md sections 4 and 8

**Files to Create / Modify**
- src/SchoolManager.Application/Common/ (Result, AppError, IClock, IUnitOfWork, CurrentUser, ISettings)
- Security/Permission.cs, RolePermissions.cs
- src/SchoolManager.Data/Connection/UnitOfWork.cs, NumberSeries.cs, DbConnectionFactory.cs
- tests/SchoolManager.Data.Tests/DbConnectionQaTests.cs
- Repositories/AuditRepository.cs, SettingsRepository.cs
- src/SchoolManager.Data/Connection/FirstRunRows.cs
- tests/SchoolManager.Data.Tests/MigrationTests.cs
- src/SchoolManager.Domain/Students/TextCleaner.cs
- tests/SchoolManager.Domain.Tests/

**Detailed Implementation Instructions**
1. Finish `TextCleaner` as in RULE-44, before any ticket saves typed text: remove U+200B and U+FEFF, keep U+200C and U+200D, and drop half of a broken character instead of stopping with an error (BUG-037).
2. `UnitOfWork` starts with `BEGIN IMMEDIATE`, and undoes everything unless `Commit` is called.
3. Turn every `DatabaseException` from TASK-002, and `NewerDatabaseException` from TASK-010, into a `Result` error with the same plain message, in one place.
4. Finish the data file messages in ARCHITECTURE.md section 6, word for word. Add SQLite errors 10, 13 and 14, and change error 11 to the damaged message.
5. For the school's own `school.db`, an empty file or an impossible size gives the damaged message. Keep "This file is not a School Manager database." for a file the user picked.
6. Treat an existing file of 1 to 15 bytes as an impossible size, in `CheckPlace` and before the key is sent, for both `Open` and `OpenOrCreate`. Never write to it. Today 2 to 15 bytes stops the app with an error it does not catch (BUG-036).
7. If the first creation fails, delete the new file and its `-wal` and `-shm` files only if this call created them. Then give the message for the original problem.
8. `NumberSeries.Next` works only inside a transaction and follows SCHEMA.md section 4.
9. `AuditRepository.Add` links each row to the one before it with SHA-256 over all its fields.
10. Put the whole table from ARCHITECTURE.md section 8 in `RolePermissions.cs`. Every action states its permission.
11. `Settings` gives typed values and checks the allowed range.
12. Add the new setting `fees.start_date` to `FirstRunRows.cs`, empty, and to its test. It is refused unless it is the first day of a month (DEC-32).

**DO NOT Touch / Out of Scope**
- No screens.

**Acceptance Criteria**
- [ ] The QA Tester's three tests from PR 2 (`DbConnectionQaTests.cs`) are added and pass.
- [ ] An action without a permission makes a test fail.
- [ ] The Principal has every permission the Admin has.
- [ ] The Admin has no permission that creates, edits, cancels or approves money.

**Edge Cases to Handle**
- A file that was there before a failed creation is never deleted, even if it is empty.
- When the disk fills during a save, the whole save is undone and older records are unchanged.
- Two saves at once never get the same number.
- Passwords, PINs, codes and keys are removed from history values by name, and a test proves it.

**Required Tests / Verification for Tester Agent:** TEST-033, TEST-034, TEST-035, TEST-036, TEST-206, TEST-193, TEST-204, TEST-194, TEST-195, TEST-196

### TASK-012 — Make and restore backups

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-003, TASK-011
- **Objective:** Make locked backups that are proved good, and restore them without risking current data.
- **Spec References:** DEC-17, DEC-18, DEC-31, DEC-33, DEC-34, DEC-37, REQ-65, REQ-66, RULE-21, TBL-09, ARCHITECTURE.md section 6, SCHEMA.md section 12

**Files to Create / Modify**
- src/SchoolManager.Data/Backup/BackupWriter.cs, BackupReader.cs, BackupFile.cs
- src/SchoolManager.Data/Connection/MigrationRunner.cs
- tests/SchoolManager.Data.Tests/MigrationTests.cs
- src/SchoolManager.Application/Backup/
- tests/SchoolManager.Data.Tests/Samples/Keys/v1/, KeyCompatibilityTests.cs
- tests/SchoolManager.Application.Tests/RolePermissionsTests.cs
- src/SchoolManager.Application/Security/RolePermissions.cs (comments only)
- src/SchoolManager.Application/Common/ISettings.cs
- src/SchoolManager.Data/Repositories/AuditRepository.cs
- tests/SchoolManager.Data.Tests/SavingQaTests.cs

**Detailed Implementation Instructions**
1. Write the `.smbackup` file exactly as described in ARCHITECTURE.md section 6, using `VACUUM INTO`.
2. Write to a temporary name, reopen it, run `integrity_check`, compare the SHA-256, then rename it.
3. Restore in this order: unlock, check, save the current data first, swap the files, upgrade if older. Undo the swap if any step fails.
4. If the undo fails too, try it a few more times. Then return the "could not be put back yet" message from ARCHITECTURE.md section 6, with a sign the caller can tell apart from an ordinary failure (DEC-37).
5. Record every attempt in TBL-09, including failures.
6. Make every temporary and restored file inside its final folder, so it keeps the folder's permissions (DEC-17).
7. In `keys.json`, keep each protected copy as the exact text of its file. Never read it and write it again, because even one changed character is refused.
8. Save fixed sample key copies in the tests (BUG-017): `password.json`, `recovery.json` and a Windows copy made with the test protector, all with a made-up key and codes. Later code must open these same files. Never remake them to get a green test. A new format needs a new version number, and version 1 must still open.
9. Make the real PRE_UPDATE backup for `MigrationRunner`, and switch links off only while upgrading, as in SCHEMA.md section 12, step 7 (DEC-31).
10. Add the QA Tester's two tests for BUG-049 from the comment on PR 14 to `MigrationTests.cs`.
11. In `RolePermissionsTests.cs`, remove `AddedForPrincipal` and the loop that uses it. In `RolePermissions.cs`, remove the two comments that say the table differs. The table now matches the code (DEC-33).
12. Do these before the first backup action (DEC-34). Use the QA Tester's wider rule in `ActionsWithoutPermission` (BUG-050). In `IsSecret`, remove every name with the word key, code or passcode, except the four safe names in RULE-42 (BUG-051).
13. Add the QA Tester's `SavingQaTests.cs` from the comment on PR 15 (BUG-051, BUG-052). Refuse paise in the four `fees.` amounts of `ISettings.cs`, and test `Settings` against the table in BUSINESS_RULES.md section 12.

**DO NOT Touch / Out of Scope**
- No screens and no timer. No real `0002` script.

**Acceptance Criteria**
- [ ] A backup restored on another PC with only the Recovery Key matches the original, table by table.
- [ ] The sample key copies open, so an app update can never lock a school out of its saved keys.
- [ ] A failed restore leaves the current data exactly as it was.

**Edge Cases to Handle**
- USB removed halfway, disk full, read-only USB, wrong password, damaged file, a file from a newer version, a file from another school (warn with its name).

**Required Tests / Verification for Tester Agent:** TEST-037, TEST-038, TEST-039, TEST-040, TEST-207, TEST-199, TEST-209, TEST-210, TEST-211

### TASK-013 — Backup timing and start-up checks

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-012
- **Objective:** Make sure a backup happens every day and a damaged database is noticed early.
- **Spec References:** DEC-36, DEC-38, REQ-64, RULE-21, RULE-23, ARCHITECTURE.md section 6, TBL-09

**Files to Create / Modify**
- src/SchoolManager.Application/Backup/BackupSchedule.cs, StartupCheck.cs, Retention.cs, IBackups.cs
- src/SchoolManager.Data/Backup/BackupReader.cs (only to report whether a restore was undone)
- tests/SchoolManager.Data.Tests/BackupQaTests.cs

**Detailed Implementation Instructions**
1. `StartupCheck` runs in the order of ARCHITECTURE.md section 6. It calls `BackupReader.UndoUnfinishedRestore()` before anything opens the data, and tells the shell if a restore was undone. If the undo fails, it does not open the data (DEC-36).
2. Add the QA Tester's two tests for BUG-066 from the last comment on PR 18 to `BackupQaTests.cs` (DEC-38).
3. The caller passes in the check for another running copy. If it says another copy is open, `StartupCheck` touches no file.
4. Back up at the set time if the app is open. Otherwise do it at the next start or before closing.
5. Keep 14 daily and 12 monthly backups. Never delete one unless a newer good one exists. Never delete USB copies.
6. Run a quick check on each start and a full check once a week in the background.
7. Give the shell the last backup time, a warning after 2 days, and the USB reminder.
8. Check the PC's clock against the last record, as in RULE-23.

**DO NOT Touch / Out of Scope**
- No Windows service or scheduled task.

**Acceptance Criteria**
- [ ] Leaving the app closed for 3 days makes one backup at the next start.

**Edge Cases to Handle**
- The clock is moved back a day, or the backup folder has gone.
- `backup.folder` is empty, because setup is not finished. No backup is tried, nothing is written beside the app, and the shell is told that backups are not set up (DEC-30).

**Required Tests / Verification for Tester Agent:** TEST-041, TEST-042, TEST-215

### TASK-014 — Buttons, boxes and messages

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-004
- **Objective:** Build the approved small controls once, so every screen looks and behaves the same.
- **Spec References:** UI_GUIDE.md sections 4, 5 and 6, DEC-07, DEC-27, DEC-28

**Files to Create / Modify**
- src/SchoolManager.Desktop/Theme/Controls/ (Button, TextBox, ComboBox, CheckBox, RadioButton, DatePicker, PasswordBox)
- Common/MoneyBox, StatusPill, MessageBar, FieldLabel
- Theme/Icons.xaml
- tools/Gallery/
- src/SchoolManager.Domain/Money/IndianFormat.cs (`TryReadRupees` only)
- tests/SchoolManager.Domain.Tests/IndianFormatTests.cs

**Detailed Implementation Instructions**
1. Style the controls with colour names only. No animations or transitions.
2. `MoneyBox` follows UI_GUIDE.md section 6 and uses `IndianFormat` from TASK-009. While both tickets are being built, make `MoneyBox` last, after TASK-009 is merged. Never write a second money format (DEC-27).
3. Add the comma rule from UI_GUIDE.md section 6 to `IndianFormat.TryReadRupees`, not to `MoneyBox` (DEC-28). Also add the missing test for the largest amount (BUG-038).
4. Payment choice is a `SegmentedChoice` control that never wraps.
5. Make a Gallery app that shows every control in every state, in both themes.

**DO NOT Touch / Out of Scope**
- No tables or drawers.

**Acceptance Criteria**
- [ ] The Gallery works by keyboard alone, with a visible outline.

**Edge Cases to Handle**
- Long Hindi text, 125% scaling, disabled, error and focused states.

**Required Tests / Verification for Tester Agent:** TEST-043, TEST-044, TEST-205

### TASK-015 — Tables, drawer and pop-ups

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-014, TASK-011
- **Objective:** Build the larger shared parts used by the four page patterns.
- **Spec References:** UI_GUIDE.md sections 6 and 7

**Files to Create / Modify**
- src/SchoolManager.Desktop/Theme/Controls/DataGrid.xaml
- Common/ListPage, Drawer, ConfirmBox, ApprovalBox, EmptyState, ReportPage, Pager

**Detailed Implementation Instructions**
1. Tables load only the rows in view and follow UI_GUIDE.md for paging, sorting and totals.
2. The drawer is 430 wide, closes with Esc, and asks before losing changes.
3. `ApprovalBox` checks a principal's username and password for one action without logging out the clerk. It returns who approved.
4. `ListPage` has the empty, no match, loading and error states.

**DO NOT Touch / Out of Scope**
- No real data screens.

**Acceptance Criteria**
- [ ] A table with 5,000 sample rows scrolls smoothly and stays under the memory target.

**Edge Cases to Handle**
- Closing the app with unsaved work asks first.
- ApprovalBox with an Admin's login is refused for money.

**Required Tests / Verification for Tester Agent:** TEST-045, TEST-046

### TASK-016 — Main window, menu and problem screen

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-015, TASK-013
- **Objective:** Build the frame around every screen.
- **Spec References:** DEC-07, DEC-14, DEC-20, DEC-21, DEC-36, DEC-38, DEC-39, DEC-40, DEC-41, DEC-42, UI-47, UI_GUIDE.md section 2, REQ-74

**Files to Create / Modify**
- src/SchoolManager.Desktop/Shell/ShellWindow.xaml, TopBar.xaml, Sidebar.xaml, Navigation.cs
- Screens/UI47_Problem/
- App.xaml.cs
- Common/ListTable, Drawer, ApprovalBox, Pager
- src/SchoolManager.Domain/ (`IndianFormat` only)
- tools/Gallery/PageCheck.cs
- src/SchoolManager.Application/Backup/StartupCheck.cs, IBackups.cs
- src/SchoolManager.Data/Backup/DailyData.cs
- tests/SchoolManager.Data.Tests/DailyDataQaTests.cs, StartupTests.cs

**Detailed Implementation Instructions**
1. **Use two pull requests (DEC-40).** Part 1 is steps 2 to 4. Part 2 is the rest, after part 1 is merged.
2. Part 1: fix BUG-059, BUG-061, BUG-063 and BUG-065 with their tests, as in the QA Tester's first comment on PR 17. Add sorting by keyboard, as in UI_GUIDE.md section 8 (DEC-38).
3. Part 1: add `DailyDataQaTests.cs` from the QA Tester's comment on PR 19 (BUG-069).
4. Part 1: give `StartState` separate results for missing data, damaged data and any other data problem, with the test from BUG-071.
5. Add `DataNotUnlocked` to `StartState`, for data that cannot be unlocked, with a test that changes one byte at position 3,000 of `school.db` (BUG-070, DEC-41). Until TASK-017 builds its box, show only the message.
6. The top bar is also the title bar. It shows "Offline • Last backup: ...", the theme switch and the user.
7. Never open larger than the free screen area. Do not use the fixed 1280 x 720 size from TASK-001. The smallest window was 1080 x 560 (DEC-20), now 540 wide (DEC-151).
8. Below 1200 units wide, the menu button opens the sidebar over the page, as in UI_GUIDE.md section 2 (DEC-21, BUG-022).
9. Take the free area from the screen the window opens on, not the main screen (BUG-023). Do not copy this part from the Stage 0 sample.
10. The sidebar folds, remembers its state for each user, and shows only the pages the role may open. The lower group stays pinned.
11. Allow one running copy on the whole PC, also across Windows users. A second start by the same Windows user brings the first to the front. For another Windows user, show the message from ARCHITECTURE.md section 6 and close (DEC-36).
12. On start, take that lock first, then run `StartupCheck` from TASK-013, and show its messages before any page.
13. Catch every unexpected error, log it with a short number, and show UI-47.
14. Set up Serilog as in ARCHITECTURE.md section 4.
15. Call `BackupSchedule.RunIfDue` in the background after the start, every few minutes while open, and before closing, one call at a time. When closing, follow DEC-39. Run the weekly check in the background after the start.
16. Before changing page, ask "Leave without saving?" if a drawer or form has unsaved work (DEC-38).
17. Fix BUG-073, 075, 077, 079, 081, 083, 085, 087 and 089 from the QA Tester's comment on PR 21, with the tests given there (DEC-42).

**DO NOT Touch / Out of Scope**
- No login yet. Use a test user. TEST-192, 216 and 221 are done in TASK-051 (DEC-42).

**Acceptance Criteria**
- [ ] At 1366 x 720 every menu item is visible without scrolling.
- [ ] On a 1366x768 screen at 125% scaling, the whole window fits above the taskbar, and the sidebar is folded.
- [ ] A forced error shows UI-47, and the log holds no personal details.

**Edge Cases to Handle**
- Dragging the window, snapping it, and moving it between screens with different scaling.

**Required Tests / Verification for Tester Agent:** TEST-047, TEST-223, TEST-220, TEST-200, TEST-048

### TASK-017 — Login, PIN lock and password reset

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-016
- **Objective:** Let staff log in safely and lock the screen.
- **Spec References:** DEC-37, DEC-41, DEC-42, DEC-43, DEC-46, DEC-47, UI-01, UI-02, UI-04, RULE-07, RULE-08, RULE-40, REQ-14, REQ-15, REQ-17, TBL-11, TBL-12

**Files to Create / Modify**
- src/SchoolManager.Application/Security/LoginService.cs, PasswordHasher.cs, SessionLock.cs, RecoveryCodeService.cs
- src/SchoolManager.Desktop/Screens/UI01_Login, UI02_Lock, UI04_Forgot
- src/SchoolManager.Desktop/App.xaml.cs
- src/SchoolManager.Application/Security/UnlockData.cs
- src/SchoolManager.Data/Keys/ (only what `UnlockData` needs)
- src/SchoolManager.Data/Repositories/UserRepository.cs
- src/SchoolManager.Application/Backup/StartupCheck.cs
- src/SchoolManager.Data/Backup/ (BUG-091 only)
- tools/TestSchool/

**Detailed Implementation Instructions**
1. **Use two pull requests (DEC-43).** Part 1 is BUG-091, `tools/TestSchool`, and the rules in step 4 and steps 7 to 12, without screens. Part 2 is the screens and steps 5 and 6, after part 1 is merged.
2. Part 1: fix BUG-091 with its tests, as in the QA Tester's last comment on PR 21.
3. Part 1: `TestSchool` makes a made-up school in the normal data folder, with one user for each role except Teacher, and prints their made-up passwords. It refuses if any data or key file is already there. No real names or numbers.
4. Hash passwords and PINs as in ARCHITECTURE.md section 7, and compare in constant time.
5. Remove the test user and the switches `--role` and `--fail-page` from `App.xaml.cs`. The role comes only from the person who logged in. Checks that need another role or a failing page belong in `tools/Gallery` (DEC-42).
6. On a PC with no school, show "School Manager is not set up on this PC yet." and **Close**. TASK-023 replaces it (DEC-43).
7. Before login, build the "Unlock this PC" box of UI-01. It opens when the Windows key copy is missing or damaged, or the start result is `DataNotUnlocked`. Follow the four cases of DEC-41. TASK-047 adds the restore button, so give it a clear result for cases 3 and 4.
8. Follow RULE-40 for wrong tries. The waiting time stays after a restart.
9. Build the real `IPasswordCheck` for the approval box from TASK-015. Wrong tries there count with that principal's login tries, and the same wait applies (DEC-37). A test proves that a switched-off principal is refused there (DEC-38).
10. Lock after the set number of minutes without mouse or keyboard use. Keep open work behind the lock, fully hidden.
11. The reset code works once. Then a new one is made and printed.
12. First login asks for a new password and a PIN.
13. Part 2: the approval box refuses a principal who must still choose their own password, with the message in DEC-46.
14. Part 2: add the permission advice to the message for a key file that cannot be read (DEC-47).

**DO NOT Touch / Out of Scope**
- No user list page.

**Acceptance Criteria**
- [ ] Restarting always asks for the full password.
- [ ] Nothing typed after the program's name when it starts can skip the login or choose a role.
- [ ] No password, PIN or code appears in the history, logs or problem report.

**Edge Cases to Handle**
- The last active principal, a switched-off user, Caps Lock on (show a hint), and a clock change during a wait.

**Required Tests / Verification for Tester Agent:** TEST-049, TEST-226, TEST-227, TEST-225, TEST-224, TEST-229, TEST-218, TEST-050, TEST-051

### TASK-018 — Users

- **Phase / Milestone & Priority:** Stage 1, P1
- **Depends On:** TASK-017
- **Objective:** Let the principal or an admin manage logins.
- **Spec References:** DEC-33, DEC-56, DEC-62, UI-43, RULE-40, REQ-13, REQ-17, TBL-11

**Files to Create / Modify**
- src/SchoolManager.Application/Security/UserActions.cs
- src/SchoolManager.Desktop/Screens/UI43_Users

**Detailed Implementation Instructions**
1. Add, edit, reset password, switch off and switch on, as in UI-43 and DEC-56. The new password is shown once.
2. An admin cannot add, change or switch off a Principal or Admin, except to reset the principal's password under RULE-08.
3. A principal can reset another principal's password, but the action refuses their own and points to the Password reset code. Each reset of a principal's password is in the history, and that principal is told at the next login (DEC-33).

**DO NOT Touch / Out of Scope**
- Teacher logins come in Stage 2.

**Acceptance Criteria**
- [ ] A school with only one Principal can manage users without an Admin.
- [ ] A test proves that a principal cannot reset their own password from this page.

**Edge Cases to Handle**
- Same username in different letter case, switching off yourself, and switching off the last principal.

**Required Tests / Verification for Tester Agent:** TEST-052, TEST-053, TEST-238

### TASK-019 — Licence key

- **Phase / Milestone & Priority:** Stage 1, P1
- **Depends On:** TASK-011
- **Objective:** Unlock a school's copy offline with a signed key.
- **Spec References:** REQ-09, REQ-10, RULE-16, TBL-02, ARCHITECTURE.md section 7

**Files to Create / Modify**
- src/SchoolManager.Domain/Licence/LicenceKey.cs
- tools/LicenceMaker/
- tests/SchoolManager.Domain.Tests/LicenceTests.cs

**Detailed Implementation Instructions**
1. The key holds the cleaned school name and a version, signed with ECDSA P-256. The app holds only the public key.
2. `LicenceMaker` reads the private key from a file outside the project. It never writes that key into the project.
3. Without a valid key, allow Practice mode, viewing, backup and export only.

**DO NOT Touch / Out of Scope**
- No internet check. No expiry date. No PC lock.

**Acceptance Criteria**
- [ ] The build has no private key in it, and a test searches for one.

**Edge Cases to Handle**
- Extra spaces and capital letters in the school name, a Hindi school name, and a key for another school.

**Required Tests / Verification for Tester Agent:** TEST-054, TEST-055

### TASK-020 — Classes, sections and subjects

- **Phase / Milestone & Priority:** Stage 1, P1
- **Depends On:** TASK-016
- **Objective:** Let a school choose its classes, sections, streams and subjects.
- **Spec References:** UI-42, REQ-04, TBL-04, TBL-13, TBL-14, TBL-15, TBL-16, TBL-17

**Files to Create / Modify**
- src/SchoolManager.Application/Settings/ClassActions.cs, SubjectActions.cs
- src/SchoolManager.Desktop/Screens/UI42_Settings/ClassesSection, SubjectsSection

**Detailed Implementation Instructions**
1. Tick classes to use, add sections, and choose subjects for each class and stream, with an optional mark.
2. Hide unused classes instead of deleting them.

**DO NOT Touch / Out of Scope**
- No teachers yet. No exams.

**Acceptance Criteria**
- [ ] Class 11 can have Science and Commerce sections with different subjects.

**Edge Cases to Handle**
- Hiding a class that has students is refused. A repeated section name is refused.

**Required Tests / Verification for Tester Agent:** TEST-056

### TASK-021 — Settings pages, calendar and printers

- **Phase / Milestone & Priority:** Stage 1, P1
- **Depends On:** TASK-020, TASK-005, TASK-006
- **Objective:** Build the settings frame and the general sections.
- **Spec References:** DEC-23, DEC-45, DEC-46, DEC-47, DEC-48, DEC-49, DEC-51, UI-42, UI-46, REQ-04, REQ-05, REQ-38, REQ-46, REQ-70, RULE-20, TBL-02, TBL-03, TBL-05, TBL-07, TBL-42, BUSINESS_RULES.md section 12

**Files to Create / Modify**
- src/SchoolManager.Desktop/Screens/UI42_Settings/
- src/SchoolManager.Application/Settings/SchoolActions.cs, HolidayActions.cs, PcSettings.cs, ClassActions.cs, SubjectActions.cs
- src/SchoolManager.Data/Repositories/ClassStore.cs
- src/SchoolManager.Application/Reports/ProblemReport.cs
- src/SchoolManager.Data/Reports/ReportDataReader.cs
- src/SchoolManager.Desktop/Screens/UI46_About/
- tests/SchoolManager.Data.Tests/
- src/SchoolManager.Printing/Common/IPrinterService.cs, PrinterService.cs, WindowsPrintSystem.cs
- tests/SchoolManager.Printing.Tests/

**Detailed Implementation Instructions**
1. **Use two pull requests (DEC-46).** Part 1 is step 2 only, and may start before TASK-020 is merged. Part 2 is the rest, after TASK-020 is merged.
2. Part 1: fix BUG-078, BUG-080, BUG-082 and BUG-084 in the problem report, as in DEC-46 and the QA verdict on PR 22, with its test. Also scan for UAN, ESI number and IFSC, and add the two missing tests named in DEC-46.
3. Build the School, Calendar and holidays, Security and Printing sections.
4. Add **Rename** and **Remove** for sections and subjects to the pages from TASK-020, by the rules in DEC-45. A hidden subject added again as the other kind is refused (DEC-51).
5. Part 2: fix BUG-115 and BUG-117 in the problem report, with the test and the fix in the QA verdict on PR 25 (DEC-48).
6. On the Classes and Subjects pages, fix BUG-111 and BUG-113 with the tests in the last QA verdict on PR 23, and add the `row_version` check to `ClassStore` (DEC-47).
7. Make logos small enough for TBL-07 when they are added.
8. Before saving a new school name, warn if `LicenceKey.NameChangeNeedsWarning` says so (RULE-16, DEC-35).
9. Keep the printer and layout in `pc.json`, not in the database.
10. Write every change to the history with the old and new value.
11. Teach the print service from TASK-005 to print the black and white 80mm picture, as in ARCHITECTURE.md section 9. A4 printing must stay as it is.

**DO NOT Touch / Out of Scope**
- Fee settings have their own ticket. The real receipts are in TASK-031.

**Acceptance Criteria**
- [ ] An admin can change only the settings marked A, and holidays (DEC-49).
- [ ] "Print a test page" works for A4 and 80mm. Until an 80mm printer is bought, the 80mm part is proved with a stand-in for the printer, and the Handoff Report says so.

**Edge Cases to Handle**
- A renamed or removed printer asks the user to choose again.
- The chosen printer has the wrong paper for the chosen layout. Nothing is printed, and a plain message says which paper to choose.
- A logo that is too large, or not a picture, is refused with a plain message.

**Required Tests / Verification for Tester Agent:** TEST-057, TEST-058, TEST-202, TEST-230, TEST-231, TEST-228

### TASK-022 — Fee types and class amounts

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-021
- **Objective:** Let the school set what each class pays and when.
- **Spec References:** DEC-52, DEC-53, UI-20, UI-42, REQ-25, REQ-36, RULE-02, RULE-03, RULE-24, TBL-25, TBL-26, TBL-27, TBL-29

**Files to Create / Modify**
- src/SchoolManager.Application/Fees/FeeSetupActions.cs
- src/SchoolManager.Domain/Fees/FeeSchedule.cs
- src/SchoolManager.Desktop/Screens/UI20_FeeSetup
- src/SchoolManager.Desktop/Screens/UI42_Settings/ (CalendarSection, and showing the Fees section only)
- src/SchoolManager.Desktop/Shell/Navigation.cs (the accountant opens Settings, through the Fee setup row)
- tools/Gallery/

**Detailed Implementation Instructions**
1. Build the five tabs of UI-20, with the priority order, the class grid, copying, sibling discounts, the late fine and the other rules. Follow DEC-53.
2. `FeeSchedule` makes due dates for monthly, term and once-only fees. A due day of 31 becomes the last day of a short month.
3. Before saving a change, count the unbilled fees it affects and show that number. Refuse the changes that DEC-53 does not allow. TASK-025 later updates those fees in the same transaction.
4. On the Calendar page, switch the holiday boxes off while **Add holiday** or **Save holiday** runs, with a Gallery check (DEC-52).

**DO NOT Touch / Out of Scope**
- Do not create or change students' fees here.

**Acceptance Criteria**
- [ ] Fee amounts are whole rupees and more than zero.

**Edge Cases to Handle**
- Reordering fee types changes only later receipts.
- A school year that starts in a month other than April.

**Required Tests / Verification for Tester Agent:** TEST-059, TEST-060, TEST-234, TEST-235

### TASK-023 — Setup wizard

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-022, TASK-017, TASK-019, TASK-012
- **Objective:** Get a new school ready to collect fees in under 10 minutes.
- **Spec References:** UI-03, REQ-11, RULE-12, RULE-26, RULE-41, DEC-09, DEC-11, DEC-32, DEC-33, DEC-35, DEC-63, DEC-73, DEC-76, RULE-16

**Files to Create / Modify**
- src/SchoolManager.Desktop/Screens/UI03_Setup/ (one view for each step)
- src/SchoolManager.Application/Settings/SetupActions.cs
- src/SchoolManager.Printing/Certificates/RecoverySheet.cs
- src/SchoolManager.Domain/Licence/LicenceKey.cs (the public key and `LicenceUse` only)
- src/SchoolManager.Application/Security/RolePermissions.cs
- src/SchoolManager.Desktop/Screens/UI42_Settings/LicenceSection
- tests/SchoolManager.Domain.Tests/LicenceTests.cs

**Detailed Implementation Instructions**
1. **Two pull requests (DEC-73).** Part 1 is everything except the two steps marked "Part 2". Pass the public key in, and use only a pair made inside a test. Leave `LicenceKey.AppPublicKey` empty.
2. **Part 2. Do not start until the Product Owner has sent the public key and the test licence key (DEC-35).** Put the public key in `LicenceKey.AppPublicKey`, and run TEST-212 and TEST-213. Never ask for the private key, and never make a pair for the app.
3. Add the QA Tester's test for BUG-054 from the comment on PR 16 to `LicenceTests.cs`. Add logging in, restoring a backup and entering a key to `LicenceUse`, all allowed without a key (DEC-37).
4. Build the 10 steps of UI-03 with their defaults. Reuse the settings views.
5. Step 1 goes on only with a valid key. Build the Licence section of UI-42 with the same view, so a key can be entered later.
6. **Part 2.** Without a valid key, the shared permission check refuses every action that saves school data, except those RULE-16 allows. Leave room for Practice mode, which is never limited (TASK-048). Do it in one place, not in each action.
7. Save after each step and continue there after a restart.
8. Step 3 saves `fees.start_date`, as in RULE-26 (DEC-32).
9. Only setup uses `OpenOrCreate`; every other start uses `Open`. If `password.json` is on the PC, never start a new school over a missing or empty `school.db`. Show the message from ARCHITECTURE.md section 6 (DEC-33).
10. Step 5 makes the two codes, prints the sheet, and checks 6 characters of the Recovery Key. It also shows the Windows password reminder from UI-03.
11. Show codes only once. Keep them out of the history and logs.
12. Fix BUG-147 in `UserRepository.ResetsToTell`, with the test in the last QA verdict on PR 31 (DEC-63).
13. **After part 1, in a small pull request of its own (DEC-76):** fix BUG-167, BUG-169 and BUG-171 from the QA verdict on PR 39, and add **Start setup again** for a password forgotten between steps 4 and 5.

**DO NOT Touch / Out of Scope**
- No new settings beyond UI-03. The Import and Add a student buttons are switched on by their own tickets.

**Acceptance Criteria**
- [ ] A person who has not seen the app finishes in under 10 minutes with the defaults.
- [ ] The principal cannot pass step 5 without printing or saving the sheet and typing back the characters.

**Edge Cases to Handle**
- Power cut at each step, no printer (offer Save as PDF with a warning to move it off this PC), and closing the window.

**Required Tests / Verification for Tester Agent:** TEST-061, TEST-062, TEST-063, TEST-250, TEST-212, TEST-213

### TASK-024 — Student records and duplicate checks

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-020
- **Objective:** Save students, parents, families and yearly enrolments safely.
- **Spec References:** DEC-50, REQ-19, REQ-23, REQ-24, RULE-17, RULE-36, RULE-44, TBL-07, TBL-19, TBL-20, TBL-21, TBL-22, TBL-23, TBL-24

**Files to Create / Modify**
- src/SchoolManager.Domain/Students/NameMatcher.cs, PhoneNumber.cs
- src/SchoolManager.Application/Students/AdmitStudentAction.cs, EditStudentAction.cs, FindDuplicates.cs
- src/SchoolManager.Data/Repositories/StudentRepository.cs

**Detailed Implementation Instructions**
1. Follow RULE-36 for required fields, matching and phone cleaning. The main contact must have a phone (DEC-50).
2. Fill `search_text` with the English name, Hindi name, admission number and phones, in small letters.
3. Make photos at most 400 x 500 and 100 KB. Refuse documents over 2 MB.
4. Suggest brothers and sisters by parent's phone. Staff must confirm the link.

**DO NOT Touch / Out of Scope**
- No screens and no fees.

**Acceptance Criteria**
- [ ] No code path deletes a student.
- [ ] The history shows old and new values for every edit.

**Edge Cases to Handle**
- Twins, one-word names, two parents with one phone, a birth date of 29 February, a birth date in the future.

**Required Tests / Verification for Tester Agent:** TEST-064, TEST-065, TEST-066

### TASK-025 — Create each student's fees

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-022, TASK-024
- **Objective:** Turn the fee plan into what each student owes.
- **Spec References:** DEC-32, DEC-53, DEC-54, DEC-60, DEC-61, DEC-64, RULE-24, RULE-26, REQ-36, REQ-37, TBL-28, TBL-30

**Files to Create / Modify**
- src/SchoolManager.Application/Fees/CreateChargesAction.cs, UpdateUnbilledCharges.cs, PreviousDuesAction.cs, OptOutAction.cs
- src/SchoolManager.Data/Repositories/ChargeRepository.cs, FeeSetupStore.cs
- src/SchoolManager.Application/Fees/FeeSetupActions.cs
- tests/SchoolManager.Data.Tests/FeeSetupStoreTests.cs

**Detailed Implementation Instructions**
1. Follow RULE-24 for new students, mid-year joiners, new-only fees, opt-outs and students who leave.
2. Update only unbilled fees when a plan changes, in the same transaction as the plan, and follow DEC-53 for new amounts and streams.
3. Save previous dues as in RULE-26, and never create any other fee due before `fees.start_date`. If that setting is empty, refuse with "Finish setup first." and create nothing.
4. For a late joiner, use the joining day when the plan's due date is earlier (RULE-24).
5. Running it twice must not create anything twice.
6. Count and change the unbilled fees of a plan with the same code (DEC-60).
7. Follow DEC-61 and DEC-64 for a change of class, a corrected admission date, new amounts, GST, and who may opt out or save previous dues.
8. Fix BUG-104 as in DEC-60, with the test in the last QA verdict on PR 30. Move the comment `// TEST-060` back above its own test.

**DO NOT Touch / Out of Scope**
- No discounts or fines. No transport fees until Stage 3.

**Acceptance Criteria**
- [ ] Admission and fee creation are one transaction.

**Edge Cases to Handle**
- Joining on the last day of a month, a plan with no amounts, and a class change during the year.

**Required Tests / Verification for Tester Agent:** TEST-067, TEST-068, TEST-208, TEST-069, TEST-236, TEST-237, TEST-239, TEST-240

### TASK-026 — Discounts

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-025
- **Objective:** Work out sibling and manual discounts, and hold accountants to their limit.
- **Spec References:** DEC-60, DEC-63, DEC-64, DEC-66, DEC-67, DEC-68, UI-19, RULE-02, RULE-03, REQ-29, REQ-30, REQ-31, TBL-29, TBL-31, TBL-32

**Files to Create / Modify**
- src/SchoolManager.Domain/Fees/Discounts.cs
- src/SchoolManager.Application/Fees/AddDiscountAction.cs, EndDiscountAction.cs
- src/SchoolManager.Desktop/Screens/UI19_Discounts
- src/SchoolManager.Data/Repositories/FeeSetupStore.cs (the sibling discount count only)

**Detailed Implementation Instructions**
1. Follow the four steps of RULE-02 in order, rounding each one.
2. Order brothers and sisters by birth date, then admission number.
3. Check the yearly limit inside the same transaction as the save. Over the limit, use `ApprovalBox`.
4. Follow the school's choice when an older child leaves.
5. When the sibling percentages change, count and change the unbilled fees with the same code, in one transaction (DEC-60). Include younger children who keep the discount after the oldest has left.
6. When an unbilled fee changes, work out its discounts again on the new amount. A rupee discount is never more than what is left (DEC-63).
7. Add the test for GST after a discount when an amount changes, number 5 of BUG-151 on PR 33 (DEC-64).
8. Add `EndDiscountAction` with the two ways of DEC-67, and the limit on Cancel discount in DEC-68. Its buttons come in TASK-040.

**DO NOT Touch / Out of Scope**
- Never change a billed fee through the sibling rule.

**Acceptance Criteria**
- [ ] The example in RULE-02 gives ₹720.
- [ ] Many small discounts cannot get past the limit.

**Edge Cases to Handle**
- 100% discount, a rupee discount larger than what is left, GST on a discounted fee, and two accountants saving at once.

**Required Tests / Verification for Tester Agent:** TEST-070, TEST-071, TEST-072, TEST-242

### TASK-027 — Late fines

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-025
- **Objective:** Work out late fines the same way everywhere.
- **Spec References:** DEC-66, RULE-25, RULE-03, REQ-28, TBL-30, TBL-32

**Files to Create / Modify**
- src/SchoolManager.Domain/Fees/LateFine.cs
- src/SchoolManager.Application/Fees/RemoveFineAction.cs

**Detailed Implementation Instructions**
1. Follow RULE-25. `LateFine` takes the dues, payments, settings and today's date, and returns the fine for each due date.
2. Save the fine as a charge only when a receipt or a removal touches it.
3. Removing a fine needs a reason and counts towards the accountant's limit.

**DO NOT Touch / Out of Scope**
- No fine on previous dues or bounce charges.

**Acceptance Criteria**
- [ ] The example in RULE-25 gives ₹90.

**Edge Cases to Handle**
- Due date today, the last day of grace, the maximum reached, and settings changed after a fine was part paid.

**Required Tests / Verification for Tester Agent:** TEST-073, TEST-074

### TASK-028 — Share a payment across fees

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-009
- **Objective:** Build the auto-fill calculation, exact to the rupee.
- **Spec References:** RULE-01, RULE-22, DEC-07

**Files to Create / Modify**
- src/SchoolManager.Domain/Fees/PaymentSplitter.cs, LargestRemainder.cs
- tests/SchoolManager.Domain.Tests/PaymentSplitterTests.cs

**Detailed Implementation Instructions**
1. Follow RULE-22 step by step. Use whole-number remainders, never decimals.
2. The input is a list of due dates with heads and fine. The output is one amount for each line.
3. Add `ApplyOverride`, which follows the principal's override limits in RULE-22.

**DO NOT Touch / Out of Scope**
- No database or screen code.

**Acceptance Criteria**
- [ ] Every row of the worked examples table is a test, for all three modes.
- [ ] 100,000 random cases for each mode: the total is exact, no head is above what it owes, order is kept, and no head gets more than ₹1 of rounding.

**Edge Cases to Handle**
- Amount zero, exactly the total, one head only, all percentages zero, many heads in Others, and a very large amount.

**Required Tests / Verification for Tester Agent:** TEST-075, TEST-076, TEST-077, TEST-078, TEST-079

### TASK-029 — Auto-fill settings page

- **Phase / Milestone & Priority:** Stage 1, P1
- **Depends On:** TASK-028, TASK-021
- **Objective:** Let the principal choose how payments are split.
- **Spec References:** DEC-63, UI-21, RULE-22, REQ-76, TBL-25

**Files to Create / Modify**
- src/SchoolManager.Desktop/Screens/UI21_AutoFill
- src/SchoolManager.Application/Settings/AutoFillActions.cs
- tests/SchoolManager.Domain.Tests/PaymentSplitterTests.cs

**Detailed Implementation Instructions**
1. Build UI-21 with the "Try it" line, using the real `PaymentSplitter`.
2. Keep Save off until the percentages total 100.
3. Add the QA Tester's test for ties (BUG-048) from the comment on PR 13 to `PaymentSplitterTests.cs`. The code itself is correct.
4. Fix BUG-110 on the Fee types and Class amounts tabs of `UI20_FeeSetup`, in the same way as BUG-108 (DEC-63).

**DO NOT Touch / Out of Scope**
- No change to old receipts.

**Acceptance Criteria**
- [ ] The accountant sees the page but cannot change it.

**Edge Cases to Handle**
- A fee type added later has no percentage, so it counts in Others.

**Required Tests / Verification for Tester Agent:** TEST-080, TEST-081

### TASK-030 — Save a payment

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-028, TASK-026, TASK-027
- **Objective:** Save one payment completely, or not at all.
- **Spec References:** DEC-39, DEC-66, DEC-69, DEC-70, DEC-72, RULE-01, RULE-05, RULE-22, RULE-23, RULE-27, REQ-26, REQ-27, REQ-34, REQ-63, TBL-33, TBL-34, TBL-35, SCHEMA.md sections 4 and 5

**Files to Create / Modify**
- src/SchoolManager.Application/Fees/CollectFeeAction.cs, PreviewPaymentAction.cs, ReceiptSnapshot.cs, ConfirmClockAction.cs
- src/SchoolManager.Data/Repositories/ReceiptRepository.cs
- src/SchoolManager.Data/Backup/DailyData.cs (the clock check only)

**Detailed Implementation Instructions**
1. Follow the 7 steps of RULE-27 in order, in one transaction. In step 3, save the late fine of every due date the receipt touches with `LateFineRepository.Save`, also when the receipt does not pay it (DEC-66).
2. `PreviewPaymentAction` gives the screen its split. `CollectFeeAction` works it out again before saving.
3. Refuse a repeated `request_id` and return the first receipt.
4. Save the exact lines and the print snapshot.
5. Keep the override's approver and reason, and add a history row.
6. Refuse to save while the clock is earlier than the last record, as in RULE-23. `ConfirmClockAction` is for the principal only and uses the permission to change settings marked P. The start check and this check share one rule (DEC-39).
7. Add the two tests of BUG-157 from the last QA verdict on PR 35 (DEC-69).
8. Follow DEC-70 for the receipt date, both kinds of year, the balance, future months, GST in the lines and a repeated request with other details.

**DO NOT Touch / Out of Scope**
- No printing and no screen.

**Acceptance Criteria**
- [ ] The lines always equal the total.
- [ ] A receipt dated 31 March and one dated 1 April get numbers in different years.

**Edge Cases to Handle**
- Two PCs or windows paying for the same student, fees changed after the screen opened, a power cut at any step, receipt number 10000.

**Required Tests / Verification for Tester Agent:** TEST-222, TEST-241, TEST-246, TEST-244, TEST-082, TEST-083, TEST-084, TEST-085

### TASK-031 — Real receipts on A4 and 80mm

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-030, TASK-006
- **Objective:** Print the approved receipts from saved data.
- **Spec References:** DEC-22, UI_GUIDE.md section 10, RULE-05, RULE-18, RULE-27, REQ-06, REQ-38

**Files to Create / Modify**
- src/SchoolManager.Printing/Receipts/ReceiptA4.cs, ReceiptThermal.cs, ReceiptModel.cs
- approved pictures in tests/SchoolManager.Printing.Tests/Approved/

**Detailed Implementation Instructions**
1. Make both layouts from the saved snapshot only, never from today's student record.
2. Decide between one page and two by the real height of each copy, not only by 12 lines, as in UI_GUIDE.md section 10 (BUG-026). Do not copy this part from the sample.
3. Compare approved pictures at 200 dpi or more, and prove that one changed digit fails (DEC-22).
4. Show the financial year only when it differs from the academic year.
5. Add DUPLICATE, CANCELLED, PRACTICE and "Subject to cheque clearance" where they apply.

**DO NOT Touch / Out of Scope**
- No new fields beyond UI_GUIDE.md. Print through the service from TASK-005 and TASK-021, without changing it.

**Acceptance Criteria**
- [ ] A reprint made after the student's name changes still shows the old name, with DUPLICATE.

**Edge Cases to Handle**
- More than 12 lines, a very long Hindi name, no logo, GST lines, and a Round-off line.

**Required Tests / Verification for Tester Agent:** TEST-086, TEST-201, TEST-087, TEST-088

### TASK-032 — Collect Fee screen

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-031, TASK-029, TASK-015
- **Objective:** Build the screen that clerks use most.
- **Spec References:** DEC-39, DEC-70, DEC-71, DEC-76, DEC-77, UI-10, UI-11, UI-12, UI-14, RULE-01, RULE-22, RULE-23, REQ-08, REQ-72, REQ-76

**Files to Create / Modify**
- src/SchoolManager.Desktop/Screens/UI14_CollectFee/
- src/SchoolManager.Application/Fees/ReceiptSnapshot.cs
- src/SchoolManager.Data/Repositories/ReceiptRepository.cs
- src/SchoolManager.Printing/Receipts/

**Detailed Implementation Instructions**
1. Follow the UI-14 wireframe, sizes, messages and tab order exactly.
2. Add **Change date** for the principal, with a reason (DEC-70).
3. Update the split and the white receipt preview as the amount is typed, without freezing.
4. After saving, print, show the receipt number, and offer **Print again** and **Next student**.
5. Add **Collect fee** to the student drawer, the Fees tab and the page after an admission, for the principal and the accountant (DEC-71).
6. Fix BUG-120 from the QA verdict on PR 38. Let future months be ticked only in order. Take a new request id as soon as anything on the page changes, the reference included (DEC-76).
7. Save in the receipt's snapshot whether Hindi names were on, and print every reprint the same way (DEC-76). Add a test.
8. Fix BUG-173 and BUG-175 from the QA verdict on PR 41, and repeat the month on the next page of a long receipt (DEC-77).

**DO NOT Touch / Out of Scope**
- The override comes in the next ticket. Show its locked button.

**Acceptance Criteria**
- [ ] From search, a fee is collected with the keyboard alone in 3 steps.
- [ ] At 1366 x 720 the payment buttons stay on one row, and the fee table shows all its rows.

**Edge Cases to Handle**
- Nothing owed, 3 months owed, a fee type with zero, a printer failure after saving, and a double click on Save.

**Required Tests / Verification for Tester Agent:** TEST-089, TEST-090, TEST-091, TEST-092

### TASK-033 — Principal changes a split

- **Phase / Milestone & Priority:** Stage 1, P1
- **Depends On:** TASK-032
- **Objective:** Let only the principal change the split of one receipt, with a reason.
- **Spec References:** UI-14, RULE-22, RULE-42, REQ-76

**Files to Create / Modify**
- src/SchoolManager.Desktop/Screens/UI14_CollectFee/OverridePanel.xaml
- src/SchoolManager.Application/Fees/CollectFeeAction.cs

**Detailed Implementation Instructions**
1. Make the heads of the part-paid month editable, and put the one-line Reason box above the footer.
2. Check the override in the action too, not only on the screen.

**DO NOT Touch / Out of Scope**
- No standing override. It applies to one receipt.

**Acceptance Criteria**
- [ ] A request sent as an accountant or admin is refused, even without the screen.
- [ ] The history shows the automatic split, the changed split, the reason and who did it.

**Edge Cases to Handle**
- Everything fully paid (nothing to change), changing the amount after an override (it resets), and letters in a box.

**Required Tests / Verification for Tester Agent:** TEST-093, TEST-094, TEST-095

### TASK-034 — Receipt list, reprint and cancel

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-032
- **Objective:** Find, reprint and cancel receipts.
- **Spec References:** DEC-79, UI-16, RULE-28, REQ-32, TBL-33, TBL-34

**Files to Create / Modify**
- src/SchoolManager.Application/Fees/CancelReceiptAction.cs, ReceiptQueries.cs
- src/SchoolManager.Desktop/Screens/UI16_Receipts

**Detailed Implementation Instructions**
1. Build UI-16 with its filters and drawer.
2. Follow RULE-28 for who can cancel and when. Use the PC's local date for "same day".
3. Cancelling changes only the status, and the dues open again by themselves.
4. Add the tabs of the Fees page, with Collect fee first and Receipts second (DEC-79).

**DO NOT Touch / Out of Scope**
- No editing of receipts.

**Acceptance Criteria**
- [ ] A cancelled receipt stays in the list and keeps its number.

**Edge Cases to Handle**
- Just before and after midnight, a refunded receipt, and a closed cash day.

**Required Tests / Verification for Tester Agent:** TEST-096, TEST-097, TEST-098

### TASK-035 — Cheques

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-034
- **Objective:** Track cheques until they clear or bounce.
- **Spec References:** DEC-76, DEC-79, DEC-81, UI-17, RULE-04, RULE-24, REQ-33, REQ-42, TBL-35

**Files to Create / Modify**
- src/SchoolManager.Application/Fees/ChequeActions.cs
- src/SchoolManager.Desktop/Screens/UI17_Cheques

**Detailed Implementation Instructions**
1. Allow only the changes listed in RULE-04.
2. On a bounce, use the saved lines, reopen the same dues, and add the bounce charge if one is set.
3. A reprint of a bounced receipt says BOUNCED where a cancelled one says CANCELLED (DEC-76).
4. Open it from the Cheques tab of the Fees page (DEC-79).
5. When a receipt of a student who left is cancelled or bounces, apply the leaving rule again in the same transaction, with the code of **Mark as left** (DEC-81).
6. Fix BUG-185 and BUG-187 from the QA verdict on PR 47.

**DO NOT Touch / Out of Scope**
- Never run the split again for a bounced receipt.

**Acceptance Criteria**
- [ ] Fines after a bounce are the same as if the payment was never made.

**Edge Cases to Handle**
- A bounce after newer months were paid, a cheque from last financial year, and a bounce charge of zero.

**Required Tests / Verification for Tester Agent:** TEST-255, TEST-099, TEST-100

### TASK-036 — Refunds

- **Phase / Milestone & Priority:** Stage 1, P1
- **Depends On:** TASK-035
- **Objective:** Give money back with approval and a numbered voucher.
- **Spec References:** DEC-76, DEC-83, DEC-87, UI-18, RULE-06, RULE-30, REQ-35, TBL-36, TBL-37

**Files to Create / Modify**
- src/SchoolManager.Application/Fees/RefundAction.cs
- src/SchoolManager.Desktop/Screens/UI18_Refund
- src/SchoolManager.Printing/Receipts/RefundVoucher.cs

**Detailed Implementation Instructions**
1. Follow RULE-06 and the refund steps in SCHEMA.md section 5.
2. For each line, save "Fee cancelled" or "Due again".
3. Follow DEC-83 for the date, the way in, printing, a wrong clock, a repeated press, the question before saving and a closed cash count.
4. Fix BUG-132 and BUG-134 from the QA verdict on PR 50.

**DO NOT Touch / Out of Scope**
- The original receipt never changes.

**Acceptance Criteria**
- [ ] Refunds can never add up to more than a line.

**Edge Cases to Handle**
- Two part refunds of one line, a pending cheque, and a cancelled receipt.

**Required Tests / Verification for Tester Agent:** TEST-251, TEST-101, TEST-102, TEST-103

### TASK-037 — Unpaid fees and reminders

- **Phase / Milestone & Priority:** Stage 1, P1
- **Depends On:** TASK-032
- **Objective:** Show who owes money, and help the school remind them.
- **Spec References:** DEC-73, DEC-79, UI-15, RULE-29, RULE-15, REQ-40, REQ-75

**Files to Create / Modify**
- src/SchoolManager.Application/Fees/UnpaidFeesQuery.cs
- src/SchoolManager.Desktop/Screens/UI15_Unpaid
- src/SchoolManager.Printing/Reports/ReminderSlips.cs
- src/SchoolManager.Printing/Reports/ExcelExport.cs

**Detailed Implementation Instructions**
1. Load the list in the background, using `v_student_dues`, with today's late fines added by `LateFineRepository.WorkOut`. The view shows a saved fine as it was saved (DEC-73).
2. Print 3 reminder slips on a page, and save the phone list as Excel.
3. Build `ExcelExport` once for all lists, with the safe text rule in RULE-20.
4. Open it from the Unpaid fees tab of the Fees page (DEC-79). TASK-034 builds the tabs. If it is not merged yet, build the same tabs here.

**DO NOT Touch / Out of Scope**
- No SMS or WhatsApp sending.

**Acceptance Criteria**
- [ ] The list total equals the sum of every student's Fees tab.
- [ ] With 5,000 students it loads within 3 seconds on the Windows 11 PC.

**Edge Cases to Handle**
- No unpaid fees, a missing phone, a Hindi name in Excel, and a name starting with "=".

**Required Tests / Verification for Tester Agent:** TEST-104, TEST-105

### TASK-038 — Daily book and expenses

- **Phase / Milestone & Priority:** Stage 1, P1
- **Depends On:** TASK-036
- **Objective:** Show each day's money in and out.
- **Spec References:** UI-22, UI-23, RULE-30, RULE-31, REQ-41, REQ-43, TBL-38, TBL-39, TBL-40

**Files to Create / Modify**
- src/SchoolManager.Domain/Money/CashBook.cs
- src/SchoolManager.Application/DailyBook/
- src/SchoolManager.Desktop/Screens/UI22_DailyBook

**Detailed Implementation Instructions**
1. Work out expected cash as in RULE-30. Leave a clear place for salaries, which come in Stage 3.
2. Add expenses and cash to bank in the drawer. Cancel, never edit or delete.

**DO NOT Touch / Out of Scope**
- No ledgers, balance sheet or bank matching.

**Acceptance Criteria**
- [ ] Pending cheques are never counted as received.

**Edge Cases to Handle**
- A cancelled receipt from an earlier closed day, and a day with nothing.

**Required Tests / Verification for Tester Agent:** TEST-106, TEST-107

### TASK-039 — Count cash

- **Phase / Milestone & Priority:** Stage 1, P1
- **Depends On:** TASK-038
- **Objective:** Compare the cash box with the book each day.
- **Spec References:** DEC-83, DEC-94, UI-24, RULE-30, REQ-41, TBL-41

**Files to Create / Modify**
- src/SchoolManager.Application/DailyBook/CloseDayAction.cs
- src/SchoolManager.Desktop/Screens/UI24_CountCash

**Detailed Implementation Instructions**
1. Build the note counter, show the gap, and require a note if there is one.
2. Block new entries for a closed date. The principal can reopen it with a reason.
3. **Opening cash carries forward (DEC-94).** Change the opening of a day to the last counted amount plus all cash in and out since that count. Also change the daily book page so that UPI, card and bank each show received, paid out and net.
4. Before this ticket is Done, make sure a cash entry cannot be cancelled after the day is counted (BUG-170).
5. On a day whose count is closed, refuse every new cash entry in its own action: receipts, refunds, expenses and cash to the bank (RULE-30, DEC-83).

**DO NOT Touch / Out of Scope**
- No automatic correction of gaps.

**Acceptance Criteria**
- [ ] Tomorrow's opening is today's counted amount.

**Edge Cases to Handle**
- A day that was never closed, and closing days out of order.

**Required Tests / Verification for Tester Agent:** TEST-108, TEST-109

### TASK-040 — Student list and profile

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-025, TASK-015
- **Objective:** Let staff find a student and see everything they are allowed to see.
- **Spec References:** DEC-61, DEC-64, DEC-67, DEC-68, UI-10, UI-11, REQ-19, REQ-23, RULE-24, RULE-36

**Files to Create / Modify**
- src/SchoolManager.Desktop/Screens/UI10_Students, UI11_Profile
- src/SchoolManager.Application/Students/StudentQueries.cs, ChangeSectionAction.cs, MarkLeftAction.cs

**Detailed Implementation Instructions**
1. Build the list, the drawer, and the Details, Fees, Documents and History tabs. Later tickets fill the other tabs.
2. Add Edit, Change section, Mark as left and Opt out of a fee. Only the principal can opt a student out or undo it, and undoing follows DEC-64. A change of class follows DEC-61 and DEC-64.
3. On the Fees tab, open the drawer of UI-19 with **Add discount**, and give each discount **End discount** and **Cancel discount** (DEC-67). This part needs TASK-026 to be merged first.
4. Mark as left shows unpaid fees first, and cancels later fees by RULE-24 and DEC-68. **Take back** undoes it, or lets a student who left come back (DEC-68).
5. **Part 2 (DEC-102).** Two finished actions have no screen yet. On the Fees tab add **Previous dues** (BUG-218): the principal enters or corrects the one amount with `PreviousDuesAction`, until money is paid towards it (RULE-26). And add **Remove fine** (BUG-220) on an unpaid late fine, with an amount and a reason, using `RemoveFineAction`: the accountant up to the limit in Settings, and above it the principal enters their password in the same drawer, as for Add discount (RULE-03, BUG-226). The limit counts discounts and removed fines together, for each student and school year. Add their lines to UI-11 as written there. Use existing tests TEST-110 and TEST-111 for them, with no new test IDs.

**DO NOT Touch / Out of Scope**
- Attendance, Results and Certificates tabs show "Coming in a later stage" and are hidden from schools.

**Acceptance Criteria**
- [ ] Roles without fee access get no fee data from the query, not just a hidden tab.

**Edge Cases to Handle**
- 5,000 students, no photo, a student who left and came back, and two people editing one student.

**Required Tests / Verification for Tester Agent:** TEST-110, TEST-111, TEST-243

### TASK-041 — New admission

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-040, TASK-026
- **Objective:** Admit a student and create their fees in one step.
- **Spec References:** DEC-51, DEC-71, RULE-44, UI-12, REQ-20, REQ-22, RULE-17, RULE-24, RULE-36

**Files to Create / Modify**
- src/SchoolManager.Desktop/Screens/UI12_Admission
- src/SchoolManager.Domain/Students/PhoneNumber.cs
- src/SchoolManager.Application/Students/AdmitStudentAction.cs, EditStudentAction.cs

**Detailed Implementation Instructions**
1. Build the four cards of UI-12, with the duplicate warning and sibling suggestions.
2. Show the year's fees before saving, using the same code that creates them. All three roles of the page see this card (DEC-71).
3. Refuse a phone number that starts with 0 after cleaning, and clean the file names of added documents as in RULE-44 (DEC-51).
4. Add the **New admission** button to the Students page.

**DO NOT Touch / Out of Scope**
- The **Collect fee** button comes in TASK-032. The bus stop box appears in Stage 3.

**Acceptance Criteria**
- [ ] A student is admitted with only the required fields.
- [ ] Closing with unsaved work asks first.

**Edge Cases to Handle**
- A class without a section, no fee plan for the class (warn), and a photo in the wrong format.

**Required Tests / Verification for Tester Agent:** TEST-233, TEST-112, TEST-113

### TASK-042 — Import students from Excel

- **Phase / Milestone & Priority:** Stage 1, P1
- **Depends On:** TASK-041
- **Objective:** Bring in an existing school's students with clear checks.
- **Spec References:** DEC-71, DEC-74, DEC-75, DEC-76, DEC-77, DEC-78, DEC-61, UI-03, UI-11, UI-13, RULE-02, TBL-19, REQ-21, RULE-26, RULE-36, TBL-10

**Files to Create / Modify**
- src/SchoolManager.Application/Students/ImportStudentsAction.cs, ImportCheck.cs
- src/SchoolManager.Desktop/Screens/UI13_Import
- src/SchoolManager.Printing/Reports/StudentTemplate.cs

**Detailed Implementation Instructions**
1. Make the template with headings, an example row and pick lists for class and gender.
2. Check every row first. Save all good rows in one transaction.
3. Include admission number, parents, phones and previous dues. Say in the template that previous dues means everything unpaid before the "Fees start from" month (RULE-26, DEC-32).
4. Add the **Import** button to the Students page (DEC-71).
5. First, in its own commit, fix BUG-159, BUG-161, BUG-163 and BUG-165 from the QA verdict on PR 37, each with its test. Ctrl+N works from one shared place (DEC-74).
6. After the import, new admission numbers go on after the highest imported number that has only digits. The check page shows the next number (DEC-74). Add a test.
7. **Part 2, a second pull request after PR 39 and PR 40 are merged (DEC-75).** Link brothers and sisters in the import and in the profile, and switch on **Import students** and **Add a student** in step 10 of the setup wizard. The next admission number also counts the rows with problems (DEC-76). Names with letters that cannot be printed are refused, in the form and in the import (DEC-77).
8. **After part 2, in a small pull request (DEC-78):** fix BUG-128 from the QA verdict on PR 44, and let **Tick all** leave out groups of more than 6 students.

**DO NOT Touch / Out of Scope**
- Do not guess wrong values. Report them.

**Acceptance Criteria**
- [ ] 5,000 rows are checked and saved within 2 minutes on the Windows 11 PC, without freezing.

**Edge Cases to Handle**
- Phone numbers Excel turned into 9.8E+09, dates as text, repeated admission numbers, Hindi names, an empty file, a file open in Excel, and a file with macros.

**Required Tests / Verification for Tester Agent:** TEST-248, TEST-249, TEST-254, TEST-252, TEST-114, TEST-115, TEST-116

### TASK-043 — Quick search

- **Phase / Milestone & Priority:** Stage 1, P1
- **Depends On:** TASK-034, TASK-040
- **Objective:** Find any student, receipt or screen from anywhere.
- **Spec References:** DEC-82, UI-09, UI-15, REQ-73, RULE-44, UI_GUIDE.md section 8

**Files to Create / Modify**
- src/SchoolManager.Desktop/Shell/QuickSearch.xaml
- src/SchoolManager.Application/Common/SearchQuery.cs
- src/SchoolManager.Desktop/Common/Shortcuts.cs

**Detailed Implementation Instructions**
1. Build UI-09 with groups, keyboard use and Ctrl+Enter for Collect Fee.
2. Set up every shortcut in UI_GUIDE.md section 8.
3. Wait 150 ms after typing, and drop old searches.
4. Fix BUG-130 from the QA verdict on PR 48, and add the leaving date of students who left to the Excel phone list (DEC-82). Add a test for each.

**DO NOT Touch / Out of Scope**
- No search inside documents.

**Acceptance Criteria**
- [ ] Results appear within 0.3 seconds with 5,000 students on the Windows 11 PC.

**Edge Cases to Handle**
- One letter, a Hindi name, part of a phone, a name with an apostrophe, and % or _ typed by the user.

**Required Tests / Verification for Tester Agent:** TEST-117, TEST-118

### TASK-044 — Home screens for the office

- **Phase / Milestone & Priority:** Stage 1, P1
- **Depends On:** TASK-037, TASK-039, TASK-041
- **Objective:** Give each role the right first screen.
- **Spec References:** UI-05, UI-06, UI-08, DEC-07

**Files to Create / Modify**
- src/SchoolManager.Desktop/Screens/UI05_HomeAccountant, UI06_HomePrincipal, UI08_HomeOffice
- src/SchoolManager.Application/Reports/HomeQueries.cs

**Detailed Implementation Instructions**
1. **Two pull requests (DEC-95).** Part 1, now: everything except the numbers and links that need the cash count of TASK-039 (counted cash, "day not counted"). Part 2, after TASK-039: those. TASK-044 is Done after part 2.
2. Build the three home screens. Load the numbers in the background.
3. Draw the 14-day bars with plain WPF shapes. Do not add a chart package.
4. "Needs you" lists only things that exist in this stage.

**DO NOT Touch / Out of Scope**
- The attendance numbers come in Stage 2. Hide them until then.

**Acceptance Criteria**
- [ ] Every number opens the list it came from, and both agree.

**Edge Cases to Handle**
- A new school with no data, and a cancelled receipt today.

**Required Tests / Verification for Tester Agent:** TEST-119, TEST-120

### TASK-045 — Fee and money reports

- **Phase / Milestone & Priority:** Stage 1, P1
- **Depends On:** TASK-039, TASK-037
- **Objective:** Build the report page and the first group of reports.
- **Spec References:** DEC-71, DEC-84, UI-10, UI-16, UI-40, REQ-31, REQ-42, REQ-75, RULE-03, DEC-05, RULE-20

**Files to Create / Modify**
- src/SchoolManager.Desktop/Screens/UI40_Reports
- src/SchoolManager.Application/Reports/FeeReports.cs
- src/SchoolManager.Printing/Reports/TableReport.cs

**Detailed Implementation Instructions**
1. **Two pull requests (DEC-84).** Part 1, now: the page, the layout, the Fees reports without refunds, the Students reports, and the Students and Receipts lists. Fix BUG-191 and BUG-193 from the QA verdict on PR 51 there too. Part 2, after TASK-036 and TASK-039: refunds, the Money reports and the Expenses list.
2. Build one table report layout and use it for all lists, with repeated headings, page numbers and totals.
3. Add every report in the Fees, Money and Students groups of UI-40.
4. Let money reports use the financial year or the school year, and print which one was used.
5. Add **Excel** and **Print** to the Students, Receipts and Expenses lists, for roles that may export (DEC-71).

**DO NOT Touch / Out of Scope**
- No custom report builder.

**Acceptance Criteria**
- [ ] Print, PDF and Excel show the same rows and totals.

**Edge Cases to Handle**
- No rows, 3,000 rows, Hindi names, and a period across 31 March.

**Required Tests / Verification for Tester Agent:** TEST-245, TEST-121, TEST-122

### TASK-046 — History page

- **Phase / Milestone & Priority:** Stage 1, P1
- **Depends On:** TASK-034
- **Objective:** Let the principal see who changed what.
- **Spec References:** DEC-82, UI-44, RULE-42, REQ-18, TBL-08

**Files to Create / Modify**
- src/SchoolManager.Desktop/Screens/UI44_History
- src/SchoolManager.Application/Security/HistoryQueries.cs

**Detailed Implementation Instructions**
1. Build UI-44 with plain names for actions, and old and new values side by side.
2. Add the full history check, which runs in the background. Read with an ordinary read transaction, not `UnitOfWork`, so that others can save while it runs (DEC-34).
3. Leave the values of money, salaries and settings marked P out of what an admin gets, in the query itself (DEC-82).
4. Fix BUG-189 from the QA verdict on PR 49.

**DO NOT Touch / Out of Scope**
- No editing or deleting.

**Acceptance Criteria**
- [ ] Every action built so far writes a history row. A test lists any that do not.

**Edge Cases to Handle**
- 500,000 rows, and a changed row in the middle.

**Required Tests / Verification for Tester Agent:** TEST-256, TEST-123, TEST-124

### TASK-047 — Backup page

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-013, TASK-017
- **Objective:** Let the principal or admin back up, copy to USB and restore.
- **Spec References:** UI-41, REQ-64, REQ-65, REQ-66, RULE-21, RULE-41, DEC-11, DEC-36, DEC-37, DEC-40, DEC-41

**Files to Create / Modify**
- src/SchoolManager.Desktop/Screens/UI41_Backup, UI03_Setup (step 1 only)
- src/SchoolManager.Application/Backup/BackupActions.cs

**Detailed Implementation Instructions**
1. Build UI-41 with progress, plain messages and the Windows password reminder.
2. List USB drives by name, and check the free space first.
3. Restore and New Recovery Key are for the Principal only.
4. Offer the same restore steps before login, on step 1 of setup and on the damaged-data message. Allow it only if there is no data, the data is damaged, or the "Unlock this PC" box says so (DEC-41), and check that again just before restoring (DEC-36). Use the `StartState` results from TASK-016, never the words of a message (DEC-40).
5. If a restore fails and cannot be undone, show its message with one button, **Close School Manager**, and save nothing more. After an ordinary failed restore, open the file again before another try. "Back up now" asks for a backup folder if none is set (DEC-37).

**DO NOT Touch / Out of Scope**
- No cloud backup.

**Acceptance Criteria**
- [ ] A Principal in a school with no Admin can do everything on this page.
- [ ] A failed backup shows on Home until one succeeds.

**Edge Cases to Handle**
- USB removed during the copy, no USB, and a backup from another school.

**Required Tests / Verification for Tester Agent:** TEST-125, TEST-219, TEST-217, TEST-126

### TASK-048 — Practice mode

- **Phase / Milestone & Priority:** Stage 1, P1
- **Depends On:** TASK-044, TASK-042
- **Objective:** Let staff learn with made-up data that can never mix with real records.
- **Spec References:** DEC-75, DEC-84, DEC-85, UI-03, REQ-12, RULE-43, TEST_PLAN.md section 4

**Files to Create / Modify**
- src/SchoolManager.Application/Settings/PracticeMode.cs
- src/SchoolManager.Data/SampleData/SampleSchool.cs

**Detailed Implementation Instructions**
1. **Two pull requests (DEC-84).** Part 1: the sample school and `practice.db` with its own key. Part 2, after TASK-044: the way in, the PRACTICE bar, the reset and the button in the setup wizard.
2. In part 1, also fix BUG-144 from the QA verdict on PR 52.
3. Build the sample school in TEST_PLAN.md section 4 from code, with a fixed seed so it is always the same.
4. Keep it in `practice.db`, with its own key. Show the PRACTICE bar on every screen, and PRACTICE on every print.
5. Add **Reset practice data**.
6. Switch on **Try Practice mode** in step 1 of the setup wizard (DEC-75).
7. **Part 3 (DEC-103, a small P3; PR 81 and PR 85 are merged):** in step 1 of the setup wizard, ask "Going to Practice mode clears what you typed. Go on?" before clearing a typed school name or licence key, and for "Restore a backup" ask "Restoring a backup clears what you typed. Go on?". Both boxes have **Go on** and **Stay**; Stay closes the box and changes nothing. It asks only when something is typed. The Home button for Practice mode stays. Use the existing tests; no new test IDs.

**DO NOT Touch / Out of Scope**
- Nothing is copied between practice and real data.

**Acceptance Criteria**
- [ ] A real backup never contains practice data, and a practice file cannot be restored as real.

**Edge Cases to Handle**
- Switching with unsaved work, and starting Practice mode with no licence.

**Required Tests / Verification for Tester Agent:** TEST-127, TEST-128

### TASK-049 — About page and problem report

- **Phase / Milestone & Priority:** Stage 1, P2
- **Depends On:** TASK-016
- **Objective:** Help support staff without sharing private details.
- **Spec References:** DEC-43, DEC-44, UI-46, UI-47, REQ-69, REQ-70, RULE-20, ARCHITECTURE.md section 11

**Files to Create / Modify**
- src/SchoolManager.Application/Reports/ProblemReport.cs
- src/SchoolManager.Desktop/Screens/UI46_About, UI47_Problem (the report button only)
- src/SchoolManager.Desktop/Shell/TopBar.xaml, Navigation.cs, ShellWindow.xaml.cs (only to open UI-46)
- src/SchoolManager.Desktop/Theme/ (one info icon)
- tools/Gallery/ShellCheck.cs

**Detailed Implementation Instructions**
1. Build the zip described in ARCHITECTURE.md section 11, and show its contents before saving.
2. Add the info button to the top bar for every role, as in UI_GUIDE.md section 2. It opens UI-46, asks about unsaved work first like any page change, and is not in the menu (DEC-44).
3. Switch on **Save problem report** on UI-47, which TASK-016 left off (DEC-43).
4. Scan the finished zip for student names, phones and key-like text. Stop if any are found.

**DO NOT Touch / Out of Scope**
- Nothing is sent anywhere.

**Acceptance Criteria**
- [ ] The report has no names, phones, passwords, hashes, codes or keys.
- [ ] Every role can open UI-46 from the top bar, also with the keyboard alone, and the menu has not changed. `ShellCheck` proves it.

**Edge Cases to Handle**
- An error message that contains a student's name must be cleaned before logging.

**Required Tests / Verification for Tester Agent:** TEST-129

### TASK-050 — Installer, update and uninstall

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-023, TASK-047
- **Objective:** Give schools one setup file that never harms their data.
- **Spec References:** DEC-76, DEC-77, DEC-80, DEC-57, DEC-17, DEC-51, REQ-01, REQ-67, REQ-68, RULE-19, ARCHITECTURE.md sections 5 and 11

**Files to Create / Modify**
- installer/SchoolManager.iss
- build/build-installer.ps1
- src/SchoolManager.Desktop/Screens/UI41_Backup
- tools/Gallery/BackupCheck.cs
- tests/SchoolManager.Data.Tests/

**Detailed Implementation Instructions**
1. **Two pull requests (DEC-76).** Part 1 is everything that does not need the real public key. Checks may compile the script into a temporary folder, and that file is never kept. Part 2, after TASK-023 part 2, is the real setup file and its tests on real PCs.
2. Follow ARCHITECTURE.md section 11. Make the folders in section 5, and give every Windows user modify permission on `SchoolManager` itself and on `data`, `keys`, `backups` and `logs`, inherited by new files. This covers `pc.json` too (DEC-51). On an update, set the permissions again.
3. On update, close the app, replace the program files, and let the first start back up and upgrade. Before step 5 of setup is finished, copy the locked file instead (DEC-77).
4. On uninstall, keep the data unless the box is ticked and DELETE is typed.
5. `build-installer.ps1` stops with an error if `LicenceKey.AppPublicKey` is empty. The installer never contains LicenceMaker (DEC-35).
6. Fix BUG-133 on the Backup page and add the missing test for BUG-135, both as in the first QA verdict on PR 29 (DEC-57). Add the test for BUG-137 from the last verdict there (DEC-58).
7. **Part 3 (DEC-109, a small change by Coder B):** every update makes and checks a backup first, not only an update that changes the data layout. See DEC-109 for what happens when the backup fails. Use TEST-130 and the existing backup tests; no new test IDs.
8. **Part 2 also:** add the test of BUG-183 from the QA verdict on PR 45, and make no second backup when a failed upgrade is tried again on unchanged data (DEC-80).

**DO NOT Touch / Out of Scope**
- No automatic internet updates.

**Acceptance Criteria**
- [ ] A second Windows user without administrator rights can use the app fully on the same PC.
- [ ] Installing, updating over an older version and uninstalling all work on Windows 10 22H2 and Windows 11.

**Edge Cases to Handle**
- Windows 32-bit, an old Windows version, no administrator rights, the app still open, and an older setup over newer data.

**Required Tests / Verification for Tester Agent:** TEST-130, TEST-131, TEST-253, TEST-197

### TASK-051 — Stage 1 check and release

- **Phase / Milestone & Priority:** Stage 1, P0
- **Depends On:** TASK-050, TASK-048, TASK-045, TASK-046, TASK-043, TASK-040, TASK-018, TASK-033, TASK-049
- **Objective:** Prove that a school can safely collect fees with the app.
- **Spec References:** DEC-04, DEC-25, DEC-27, DEC-42, DEC-50, DEC-58, DEC-74, REQ-03, REQ-08, REQ-71, REQ-72, REQ-74, TEST_PLAN.md

**Files to Create / Modify**
- docs/stage1-report.md

**Detailed Implementation Instructions**
1. Fix the bugs the QA Tester finds. Add no new features.
2. Run every Stage 1 test, the zero-tolerance list and the speed checks.
3. Give the Product Owner the Stage 1 part of the checklist in TEST_PLAN.md section 6.
4. Finish the Stage 0 tests that DEC-27 left open: TEST-020, 023, 025 and 026, with the Stage 0 test app. Save the reports in `docs/stage0/`.
5. **Small P3 bugs are fixed before the gate (TEST_PLAN).** The open ones are listed in DEC-108. Before the gate, the Planner checks that each one is fixed or has a ruling, and QA's last pass closes them.

**DO NOT Touch / Out of Scope**
- No Stage 2 work.

**Acceptance Criteria**
- [x] TEST-020, 023, 025 and 026 have passed. None of them may stay NOT TESTED (DEC-27). (TEST-023 passed on 30 Dec, DEC-144.)
- [x] TEST-192, 216 and 221, moved here from TASK-016, have passed on a real Windows PC. None of them may stay NOT TESTED (DEC-42). (TEST-192 and 216 passed on Windows 10 on 27 Dec, DEC-116; TEST-221 passed on Windows 10 on 28 Dec.)
- [x] TEST-232, the login on a real Windows PC, has passed (DEC-50). (Passed on Windows 11 on 27 Dec and complete on 29 Dec, see STAGE1_REAL_PC_CHECKS.md.)
- [x] TEST-125, 126, 217 and 219, on real PCs with a real USB stick, have passed. None of them may stay NOT TESTED (DEC-58). (TEST-125, 126 and 217 passed on real PCs. TEST-219 is counted by its automatic check in CI, by the Product Owner's decision of 30 Dec, DEC-148: it was not seen on a real PC. The automatic part was green on 30 Dec with main at 8b95d72 (QA, PR 226). QA checks it again on the final Stage 1 build.)
- [ ] **Gate:** no open P0 or P1 bugs, all Stage 1 tests pass, and the Product Owner's checklist is signed.
- [x] The app runs a full made-up month: 200 receipts, 5 cancellations, 3 bounces and 2 refunds, with every total equal. (TEST-132 passed in CI on 30 Dec, QA, DEC-145.)

**Edge Cases to Handle**
- Test with two scaling settings, both themes, and both Windows versions.
- Maximise the window on a second screen that is larger than the main one.

**Required Tests / Verification for Tester Agent:** TEST-214, TEST-132, TEST-133, TEST-192, TEST-216, TEST-221, TEST-232, TEST-247, TEST-020, TEST-023, TEST-025, TEST-026, TEST-203, TEST-134

## Stage 2: Attendance, exams and certificates

### TASK-052 — Staff records

- **Phase / Milestone & Priority:** Stage 2, P0
- **Depends On:** Stage 1 code merged (PRs 98, 99 and 100). The Stage 1 gate TASK-051 stays open (DEC-110).
- **Objective:** Keep staff details, ready for teacher logins, attendance and salaries.
- **Spec References:** UI-37, REQ-60, TBL-66, TBL-06

**Files to Create / Modify**
- src/SchoolManager.Application/Payroll/StaffActions.cs
- src/SchoolManager.Desktop/Screens/UI37_Staff

**Detailed Implementation Instructions**
1. Build the list and the Details tab of UI-37. Add a staff number from TBL-06.
2. Link a staff member to a user.

**DO NOT Touch / Out of Scope**
- No salary, advance or payslip tabs yet.

**Acceptance Criteria**
- [ ] Staff who leave are kept, and their login is switched off after asking.
- [ ] Bank, PAN, UAN and ESI details appear only for roles allowed in ARCHITECTURE.md section 8.

**Edge Cases to Handle**
- A staff member who rejoins, and one who is the last principal.

**Required Tests / Verification for Tester Agent:** TEST-135

### TASK-053 — Teacher logins and home

- **Phase / Milestone & Priority:** Stage 2, P0
- **Depends On:** TASK-052
- **Objective:** Let teachers log in and see only their own classes.
- **Spec References:** UI-07, REQ-16, TBL-15, TBL-18, ARCHITECTURE.md section 8

**Files to Create / Modify**
- src/SchoolManager.Application/Security/TeacherScope.cs
- src/SchoolManager.Desktop/Screens/UI07_HomeTeacher
- Screens/UI42_Settings/ClassesSection

**Detailed Implementation Instructions**
1. Let the principal switch teacher logins on or off for the school.
2. Assign class teachers and subject teachers to sections.
3. `TeacherScope` limits every student query and action. It is applied in the actions, not on the screen.

**DO NOT Touch / Out of Scope**
- No fee or salary data in any form.

**Acceptance Criteria**
- [ ] Switching teacher logins off stops them at the next action.

**Edge Cases to Handle**
- A teacher with no class, a teacher moved during the year, and a past year's class.

**Required Tests / Verification for Tester Agent:** TEST-136, TEST-137

### TASK-054 — Mark student attendance

- **Phase / Milestone & Priority:** Stage 2, P0
- **Depends On:** TASK-053
- **Objective:** Mark a class in under a minute.
- **Spec References:** UI-25, RULE-09, RULE-32, REQ-44, REQ-45, REQ-46, TBL-42, TBL-43, TBL-44

**Files to Create / Modify**
- src/SchoolManager.Domain/Attendance/AttendancePercent.cs, SchoolCalendar.cs
- src/SchoolManager.Application/Attendance/MarkAttendanceAction.cs
- src/SchoolManager.Desktop/Screens/UI25_MarkAttendance

**Detailed Implementation Instructions**
1. Follow RULE-32 and the keyboard rules in UI-25.
2. `SchoolCalendar` decides if a date is a school day. Reuse it for staff.
3. Every past edit saves the old value, new value, user and time. The reason is asked for only after the 7 days (DEC-119).
4. Add today's attendance to the home screens.

**DO NOT Touch / Out of Scope**
- No period-wise attendance.

**Acceptance Criteria**
- [ ] Day 7 can be edited by the teacher, and day 8 cannot.

**Edge Cases to Handle**
- A student who joined or left this month, a holiday added later, two people marking one class, a weekly day off that changes.

**Required Tests / Verification for Tester Agent:** TEST-138, TEST-139, TEST-140

### TASK-055 — Attendance register and reports

- **Phase / Milestone & Priority:** Stage 2, P2
- **Depends On:** TASK-054
- **Objective:** Print monthly registers and find low attendance.
- **Spec References:** UI-26, UI-40, UI-11, REQ-75

**Files to Create / Modify**
- src/SchoolManager.Printing/Reports/AttendanceRegister.cs
- src/SchoolManager.Application/Reports/AttendanceReports.cs
- Screens/UI11_Profile/AttendanceTab

**Detailed Implementation Instructions**
1. Build UI-26 and the student reports in the Attendance group of UI-40. Fill the Attendance tab of the profile.

**DO NOT Touch / Out of Scope**
- Staff reports come with staff attendance.

**Acceptance Criteria**
- [ ] The register fits A4 landscape for 31 days and 60 students, over as many pages as needed.

**Edge Cases to Handle**
- February, a class with no marks, and students who joined or left mid-month.

**Required Tests / Verification for Tester Agent:** TEST-141

### TASK-056 — Machines, shifts and leave

- **Phase / Milestone & Priority:** Stage 2, P1
- **Depends On:** TASK-052
- **Objective:** Set staff working hours, machines and approved leave.
- **Spec References:** UI-29, REQ-51, DEC-06, DEC-30, TBL-45, TBL-46, TBL-47, TBL-48, TBL-51

**Files to Create / Modify**
- src/SchoolManager.Application/Attendance/ShiftActions.cs, MachineActions.cs, LeaveActions.cs
- src/SchoolManager.Desktop/Screens/UI29_Machines
- Screens/UI37_Staff/LeaveTab

**Detailed Implementation Instructions**
1. Build the three tabs of UI-29 and the Leave tab of UI-37.
2. Match Machine User IDs to staff.
3. The three starter shifts say "Check these times" until the school saves them once. Staff cannot be put on a shift that is not confirmed (SCHEMA.md section 11, DEC-30).
4. Add the Settings choice `staff.leave_by` (DEC-112): who may add and cancel leave. The default is the Principal only. The action checks it, not only the screen. Add examples to TEST-142.

**DO NOT Touch / Out of Scope**
- **Test connection** appears in Stage 3. No night shifts.

**Acceptance Criteria**
- [ ] A shift change applies from its date, and earlier days do not change.

**Edge Cases to Handle**
- Two leaves on the same date, one Machine User ID on two machines, and a staff member with no shift.

**Required Tests / Verification for Tester Agent:** TEST-142

### TASK-057 — Work out a staff day

- **Phase / Milestone & Priority:** Stage 2, P0
- **Depends On:** TASK-056, TASK-054
- **Objective:** Turn punches, leave and holidays into one result for each day.
- **Spec References:** RULE-33, DEC-06, REQ-47, REQ-51, TBL-49, TBL-50

**Files to Create / Modify**
- src/SchoolManager.Domain/Attendance/PunchDay.cs
- src/SchoolManager.Application/Attendance/WorkOutDaysAction.cs, FinaliseDayAction.cs

**Detailed Implementation Instructions**
1. Follow the 5 steps of RULE-33 in order.
2. Run again when punches, leave, holidays, shifts or a Machine User ID match change (DEC-115). Punches never change a hand mark, and nothing changes a final day. As in RULE-33, a holiday, weekly day off or approved leave still comes before a hand mark. The hand mark is kept: if the holiday, day off or leave is removed, the hand mark comes back (DEC-115).
3. **Finalise day** (FinaliseDayAction) writes the worked-out status into the row, and a final day is never worked out again, also not by a holiday that is added or removed later (DEC-115, BUG-328). Editing a shift's hours changes only days that are not final yet (DEC-112). A final day never changes with a shift.
4. One punch only: save ABSENT with the review reason "Missing OUT", keep the IN time, no worked minutes. "Within the double-tap time" includes exactly that many minutes: with 2 minutes, a tap 2 minutes later is skipped and one 3 minutes later is kept (DEC-112).

**DO NOT Touch / Out of Scope**
- Never change `raw_punches`.

**Acceptance Criteria**
- [ ] Nobody is Absent on a holiday, weekly day off or approved leave.

**Edge Cases to Handle**
- Double taps, one punch, punches out of order, a punch on a holiday, and exactly at the grace limit.

**Required Tests / Verification for Tester Agent:** TEST-143, TEST-144, TEST-145, TEST-146

### TASK-058 — Staff attendance page

- **Phase / Milestone & Priority:** Stage 2, P1
- **Depends On:** TASK-057
- **Objective:** Let the office review, fix and finalise each day.
- **Spec References:** UI-27, RULE-33, REQ-47, UI-40

**Files to Create / Modify**
- src/SchoolManager.Desktop/Screens/UI27_StaffAttendance
- src/SchoolManager.Application/Reports/StaffAttendanceReport.cs

**Detailed Implementation Instructions**
1. Build UI-27 with "Needs review" at the top. Add the staff monthly report.
2. **Finalise day** is off while any row needs review.
3. A day marked by hand keeps its value and its source MANUAL, also when a holiday, weekly day off or leave comes later. Read every MANUAL day that is **not final** through `PunchDay.WorkOut` (RULE-33 order: holiday, weekly day off and approved leave first, then the hand mark), on this page and in the monthly report. A final day is read exactly as it is stored (DEC-115, BUG-328).
4. Show a Leave entry on UI-27 for anyone allowed to add leave by `staff.leave_by` (DEC-112). When this ticket lands, Settings also offers the choice "all office staff" (DEC-114). A Receptionist cannot open UI-37, so this is how they reach the Leave part.

**DO NOT Touch / Out of Scope**
- **Get from machine** appears in Stage 3.

**Acceptance Criteria**
- [ ] A school with no machine can mark everyone by hand quickly, starting from Present.

**Edge Cases to Handle**
- Changing a final day as principal, and a day in a month with final payroll.

**Required Tests / Verification for Tester Agent:** TEST-147, TEST-148

### TASK-059 — Import punches from a file

- **Phase / Milestone & Priority:** Stage 2, P0
- **Depends On:** TASK-058
- **Objective:** Import attendance machine files safely, as many times as needed.
- **Spec References:** UI-28, REQ-48, REQ-50, DEC-06, RULE-33, TBL-10, TBL-47, TBL-49

**Files to Create / Modify**
- src/SchoolManager.Application/Attendance/ImportPunchesAction.cs, PunchFileReader.cs, ColumnMap.cs
- src/SchoolManager.Desktop/Screens/UI28_ImportPunches

**Detailed Implementation Instructions**
1. Read .csv, .xlsx, .txt and .dat files, with a column-matching page saved for each machine.
2. Keep unknown IDs, and list them for matching.
3. Read only the matched columns. If a heading suggests fingerprint or face data, do not read it, and tell the user.

**DO NOT Touch / Out of Scope**
- The T-52 preset has its own ticket.

**Acceptance Criteria**
- [ ] Importing the same file twice adds nothing the second time.

**Edge Cases to Handle**
- Day and month swapped (show 3 sample dates to confirm), 12-hour times, extra blank lines, IDs with leading zeros, 100,000 rows.

**Required Tests / Verification for Tester Agent:** TEST-149, TEST-150, TEST-151

### TASK-060 — Realtime T-52 file preset

- **Closed (DEC-124).** There is no sample export file and the machine is read directly (TASK-077, TASK-078). Column matching in TASK-059 is the way to import a file. TEST-152 moves to TASK-084 as "a file written by our own reader imports with no matching".

### TASK-061 — Exams, shares and grades

- **Phase / Milestone & Priority:** Stage 2, P0
- **Depends On:** TASK-053
- **Objective:** Set up exams for each class.
- **Spec References:** UI-30, REQ-52, RULE-10, RULE-34, TBL-52, TBL-53, TBL-54, TBL-55, TBL-56

**Files to Create / Modify**
- src/SchoolManager.Application/Exams/ExamSetupActions.cs, GradeScaleActions.cs
- src/SchoolManager.Domain/Exams/GradeScale.cs
- src/SchoolManager.Desktop/Screens/UI30_ExamSetup

**Detailed Implementation Instructions**
1. Build UI-30 and the grade scale section in Settings, with the starter grades.
2. Show the share total for each class.

**DO NOT Touch / Out of Scope**
- No marks yet.

**Acceptance Criteria**
- [ ] Shares under 100 can be saved, but results cannot be finalised.

**Edge Cases to Handle**
- Changing maximum marks after marks are entered (refuse if any mark is higher), and overlapping grades.

**Required Tests / Verification for Tester Agent:** TEST-153, TEST-154

### TASK-062 — Enter marks

- **Phase / Milestone & Priority:** Stage 2, P0
- **Depends On:** TASK-061
- **Objective:** Let teachers type marks quickly and safely.
- **Spec References:** UI-31, REQ-53, REQ-55, RULE-10, RULE-34, TBL-24, TBL-57, TBL-58, TBL-59

**Files to Create / Modify**
- src/SchoolManager.Application/Exams/SaveMarkAction.cs, ActivityGradeAction.cs, RemarkAction.cs
- src/SchoolManager.Desktop/Screens/UI31_Marks

**Detailed Implementation Instructions**
1. Build UI-31. Save each row when it is left.
2. Medical, retest and grace marks need the principal.
3. Add activity grades and remarks.

**DO NOT Touch / Out of Scope**
- No results.

**Acceptance Criteria**
- [ ] A teacher can enter marks only for their own subjects and sections.
- [ ] Optional subjects list only the students who chose them.

**Edge Cases to Handle**
- Marks with 2 decimals, above the maximum, blank or Absent, and two teachers in one grid.

**Required Tests / Verification for Tester Agent:** TEST-155, TEST-156

### TASK-063 — Work out results

- **Phase / Milestone & Priority:** Stage 2, P0
- **Depends On:** TASK-062
- **Objective:** Calculate final results exactly by the approved rules.
- **Spec References:** RULE-10, RULE-34, REQ-52, REQ-53, TBL-60

**Files to Create / Modify**
- src/SchoolManager.Domain/Exams/ResultCalculator.cs
- src/SchoolManager.Application/Exams/WorkOutResultsAction.cs

**Detailed Implementation Instructions**
1. Follow the 5 steps in RULE-34 with whole-number math.
2. Save the full working in `detail_json`, so a report card can always be explained.

**DO NOT Touch / Out of Scope**
- No screens.

**Acceptance Criteria**
- [ ] Both examples in RULE-34 are tests: 66% and 70%.

**Edge Cases to Handle**
- All papers medical, one subject medical in every exam, absent in all, grace marks at the pass line, and an optional subject.

**Required Tests / Verification for Tester Agent:** TEST-157, TEST-158, TEST-159, TEST-160

### TASK-064 — Results and moving up

- **Phase / Milestone & Priority:** Stage 2, P0
- **Depends On:** TASK-063
- **Objective:** Let the principal check, decide and finalise results.
- **Spec References:** UI-32, REQ-56, RULE-11, RULE-35, TBL-60, UI-11

**Files to Create / Modify**
- src/SchoolManager.Application/Exams/FinaliseResultsAction.cs, UnlockResultsAction.cs
- src/SchoolManager.Desktop/Screens/UI32_Results
- Screens/UI11_Profile/ResultsTab

**Detailed Implementation Instructions**
1. Build the steps of UI-32, with the missing marks list and unpaid fees warning. Also add the **Enter marks** button to the class cards of the teacher's Home (UI-07, DEC-125); until then teachers reach TASK-062 through Exams.
2. A changed suggestion needs a reason. Unlocking needs a reason.

**DO NOT Touch / Out of Scope**
- Moving to the new class happens in the new year ticket.

**Acceptance Criteria**
- [ ] Finalised marks cannot be changed until the principal unlocks them.

**Edge Cases to Handle**
- A student who joined mid-year with no first exam (the principal decides), and a student who left.

**Required Tests / Verification for Tester Agent:** TEST-161, TEST-162

### TASK-065 — Report cards

- **Phase / Milestone & Priority:** Stage 2, P0
- **Depends On:** TASK-064
- **Objective:** Print clear report cards in English and Hindi names.
- **Spec References:** UI-33, REQ-54, REQ-55, TBL-13, UI_GUIDE.md section 10

**Files to Create / Modify**
- src/SchoolManager.Printing/ReportCards/ReportCard.cs
- src/SchoolManager.Desktop/Screens/UI33_ReportCards

**Detailed Implementation Instructions**
1. Build UI-33. Show marks, grades or both, as set for the class.
2. Include attendance, activities, remark and signature places.

**DO NOT Touch / Out of Scope**
- No custom layout designer.

**Acceptance Criteria**
- [ ] One student fits on one page with 8 subjects and 4 exams.
- [ ] An unfinalised card says DRAFT.

**Edge Cases to Handle**
- 12 subjects, a 300-letter remark, medical and absent marks, and no photo.

**Required Tests / Verification for Tester Agent:** TEST-163, TEST-164

### TASK-066 — Start a new school year

- **Phase / Milestone & Priority:** Stage 2, P0
- **Depends On:** TASK-064
- **Objective:** Move the school to a new year without losing anything.
- **Spec References:** UI-45, RULE-11, RULE-35, RULE-24, REQ-37, REQ-56, TBL-04, TBL-23

**Files to Create / Modify**
- src/SchoolManager.Application/Settings/NewYearActions.cs
- src/SchoolManager.Desktop/Screens/UI45_NewYear

**Detailed Implementation Instructions**
1. Build the steps of UI-45. Make a backup before the last step.
2. The last step is one transaction for the whole school.
3. Old unpaid fees keep their due dates and show as arrears.
4. **Streams (DEC-130):** a student going from a class without streams into one with streams is placed by the Principal in the Moving up step, for each student or for a whole section with changes for single students. Start is refused until everybody has a place.
5. **New fee amounts (DEC-130):** the step "copy fee amounts" lets the Principal type a new whole-rupee amount for each copied fee line before Start.

**DO NOT Touch / Out of Scope**
- Do not close the financial year here.

**Acceptance Criteria**
- [ ] Old report cards and receipts still print exactly as before.
- [ ] The total owed by the school is the same before and after, except for the new year's fees.
- [ ] Students going from Class 10 into both streams of Class 11 are placed and get the fees of their stream (an example in TEST-165). A new amount typed before Start is the amount charged in the new year (an example in TEST-166).

**Edge Cases to Handle**
- Students with no decision, Class 12, sections that grew, and stopping halfway.

**Required Tests / Verification for Tester Agent:** TEST-165, TEST-166, TEST-167

### TASK-067 — Certificates

- **Phase / Milestone & Priority:** Stage 2, P1
- **Depends On:** TASK-054
- **Objective:** Issue Transfer, bonafide and character certificates.
- **Spec References:** UI-34, REQ-57, REQ-58, RULE-14, RULE-37, TBL-61

**Files to Create / Modify**
- src/SchoolManager.Application/Certificates/CertificateActions.cs
- src/SchoolManager.Printing/Certificates/
- src/SchoolManager.Desktop/Screens/UI34_Certificates
- Screens/UI11_Profile/CertificatesTab

**Detailed Implementation Instructions**
1. Follow RULE-14 and RULE-37. Save the printed details in the snapshot.
2. Issuing a Transfer Certificate and marking the student as left are one transaction.

**DO NOT Touch / Out of Scope**
- No custom certificate wording editor beyond the fields in UI-34.

**Acceptance Criteria**
- [ ] A TC with unpaid fees needs the principal and a reason.

**Edge Cases to Handle**
- A second TC, a cancelled TC followed by a new one, and a long Hindi address.

**Required Tests / Verification for Tester Agent:** TEST-168, TEST-169

### TASK-068 — Student ID cards

- **Phase / Milestone & Priority:** Stage 2, P2
- **Depends On:** TASK-067
- **Objective:** Print ID cards, 10 on a page.
- **Spec References:** UI-35, REQ-57, UI_GUIDE.md section 10

**Files to Create / Modify**
- src/SchoolManager.Printing/IdCards/IdCard.cs
- src/SchoolManager.Desktop/Screens/UI35_IdCards

**Detailed Implementation Instructions**
1. Build UI-35 with cut marks at true size.

**DO NOT Touch / Out of Scope**
- No barcodes and no card printers. No preview of the first card on UI-35: it moves to TASK-088 (DEC-125; QA's BUG-448).

**Acceptance Criteria**
- [ ] A printed card measures 85.6 x 54 mm, give or take 1 mm.

**Edge Cases to Handle**
- No photo, a long name in two scripts, and 11 students (two pages).

**Required Tests / Verification for Tester Agent:** TEST-170

### TASK-069 — Exam reports

- **Phase / Milestone & Priority:** Stage 2, P2
- **Depends On:** TASK-065
- **Objective:** Print class result sheets and subject averages.
- **Spec References:** UI-40, REQ-75

**Files to Create / Modify**
- src/SchoolManager.Application/Reports/ExamReports.cs

**Detailed Implementation Instructions**
1. Add the Exams group of UI-40, using the shared table report.

**DO NOT Touch / Out of Scope**
- No ranks, unless the Product Owner asks for them.

**Acceptance Criteria**
- [ ] Every number matches the report cards.

**Edge Cases to Handle**
- Medical papers are left out of averages, and Absent counts as 0.

**Required Tests / Verification for Tester Agent:** TEST-171

### TASK-070 — Stage 2 check and release

- **Phase / Milestone & Priority:** Stage 2, P0
- **Depends On:** TASK-065, TASK-066, TASK-067, TASK-059, TASK-055, TASK-068, TASK-069
- **Objective:** Prove that attendance, exams and certificates are safe to use.
- **Spec References:** DEC-04, TEST_PLAN.md

**Files to Create / Modify**
- docs/stage2-report.md

**Detailed Implementation Instructions**
1. Fix the bugs the QA Tester finds. Add no new features.
2. Run all Stage 1 and Stage 2 tests, and update a filled Stage 1 school to Stage 2.

**DO NOT Touch / Out of Scope**
- No Stage 3 work.

**Acceptance Criteria**
- [ ] **Gate:** no open P0 or P1 bugs, all tests pass, and the Product Owner's Stage 2 checklist is signed.

**Edge Cases to Handle**
- A school that used Stage 1 for months before updating.

**Required Tests / Verification for Tester Agent:** TEST-172, TEST-173

### TASK-080 — Licence maker window

- **Phase / Milestone & Priority:** Stage 3, P2 (DEC-111). It is a separate tool and holds up no gate (DEC-105).
- **Depends On:** Stage 1 code merged (DEC-110)
- **Objective:** Let the Product Owner make licence keys by double-clicking a small window, without the command line.
- **Spec References:** DEC-35, DEC-105, RULE-16, TASK-019, ARCHITECTURE.md section 7

**Files to Create / Modify**
- tools/LicenceMakerWindow/ (new Windows program, one window; it uses `Maker` from tools/LicenceMaker)
- tools/LicenceMaker/ (only if `Maker` needs to be made public to share it; the commands stay the same)
- tests/ : add examples to the existing licence tests (TEST-054, TEST-055)

**Detailed Implementation Instructions**
1. The command line stays exactly as it is: `LicenceMaker new-keys <file>` and `LicenceMaker make <file> "<school name>"`. A test runs both as before.
2. The window opens on a double-click and has four parts:
   1. **Private key file:** a **Browse...** button and the chosen path. The window may remember the path of the last file, in a small file under the user's own folder. It never stores, copies, logs or uploads the key itself.
   2. **School name:** one text box. A Hindi name works.
   3. **Make licence key:** shows the key in a box whose text can be selected, with a **Copy** button that copies only the licence key.
   4. **Create a new key pair:** a section that is closed at first. Opening it shows a red warning in plain words: "A new key pair means every licence key made before stops working, and the program must be built again with the new public key. Only do this if you are sure." The button stays off until the person ticks "I understand". It refuses to overwrite a file that already exists, saves the private key in the file the person picks, and shows the public key with a **Copy** button.
3. Use the same cleaning of the school name as `Maker.MakeKey`, so a key made in the window and a key made on the command line are the same for the same name. Show the cleaned name under the box.
4. Messages are plain words, for example "Choose the private key file first", "Type the school name", "That file is not a private key". Never show a stack trace.
5. Add the project to the solution, so that CI builds it. It is never added to the installer, and `build-installer.ps1` must still refuse to include anything from tools/ (DEC-35).

**DO NOT Touch / Out of Scope**
- No private key in the repository, in logs, in the clipboard, or sent anywhere. No internet. No expiry date and no PC lock (TASK-019).
- Nothing in `src/` changes. The school program does not know this tool exists.

**Acceptance Criteria**
- [ ] The command line gives the same keys as before for the same inputs.
- [ ] A key made in the window opens a school of that name in the app, and a key for another name does not (the same checks as TEST-055).
- [ ] "Create a new key pair" cannot be used by accident and cannot overwrite a file.
- [ ] The installer does not contain the tool, and a test searches for it.

**Edge Cases to Handle**
- A private key file that is empty or not a key, a path with Hindi letters or spaces, a school name with extra spaces or capital letters, a file that cannot be written, and Copy used twice.

**Required Tests / Verification for Tester Agent:** TEST-054, TEST-055 (with the examples above; no new test IDs, so there are still 256 tests)

### TASK-081 — Certificate look: ready designs or the school's own letterhead

- **Phase / Milestone & Priority:** Stage 3, P2 (DEC-121). It holds up no gate, like TASK-080. Size: medium, about one coder for two small pull requests (the settings and the page, then the letterhead printing).
- **Depends On:** TASK-067 (merged)
- **Objective:** Let each school choose how its Transfer, bonafide and character certificates look: one of the ready designs, or its own letterhead picture with the details printed on top.
- **Spec References:** UI-34, RULE-14, RULE-37, DEC-121, TBL-07, TBL-61, TASK-067

**Files to Create / Modify**
- src/SchoolManager.Application/Certificates/ (the choice and its checks)
- src/SchoolManager.Printing/Certificates/ (the ready designs and the letterhead printing)
- src/SchoolManager.Desktop/Screens/UI34_Certificates (a **Look** tab, Principal only)
- A migration for the new settings rows, made the same way as `0002_staff_leave_by.sql` (DEC-112). No new table: the picture is kept as an `attachment` row of kind DOCUMENT.
- tests/ : add examples to TEST-168 and TEST-169 (no new test IDs)

**Detailed Implementation Instructions**
1. **Settings** (listed under the table in BUSINESS_RULES section 12; the Principal only). TEST-210 compares that table with the code, so the code and the four table rows must arrive in the same pull request: the coder asks the Planner to add the rows to the coder's branch:
   - `certificates.design`: STANDARD (default; the design of the three approved pictures), CLASSIC, MODERN, or LETTERHEAD. CLASSIC and MODERN are two more ready designs with the same details and wording, only a different border and font weight. Each ready design has a picture in the repository, approved by the Product Owner before it is merged.
   - `certificates.letterhead_id`: the attachment of the school's picture. Empty until one is uploaded.
   - `certificates.letterhead_top_mm` (default 40) and `certificates.letterhead_bottom_mm` (default 25): the empty space the school's header and footer need. Whole millimetres from 0 to 100.
2. **Look tab (UI-34):** shows the four choices with a small picture each, and a **Preview** that opens the chosen look with made-up details (never a real student). Choosing LETTERHEAD shows **Choose picture...**, the two space boxes, and the preview with the header and footer space shaded in grey. **Print test page** prints the same on A4. Choosing a design is saved with **Save**, and the audit log records who changed it and the old and new choice.
3. **The picture:** JPEG or PNG, A4 portrait, at most 2 MB (the limit of `attachment`). A picture that is not about A4 shape (width to height 1 to 1.414, within 3%) is refused with "This picture is not A4 portrait. Choose another picture or a ready design." The picture is printed over the whole page, never stretched. A new upload makes a new attachment row; the old one is kept, because earlier certificates refer to it.
4. **Where the details print:** the details, the number, the signature line and the seal box are printed only between the header space and the footer space, never in the grey part, in all four looks. If the details do not fit (a very long Hindi address), the text shrinks one step at a time down to 10 pt. If it still does not fit, issuing is refused with "These details do not fit in the space left on this letterhead. Reduce the space at the top or bottom, or choose a ready design." Nothing is saved in that case.
5. **Snapshot (RULE-14):** the saved `print_snapshot_json` gets the design name and, for LETTERHEAD, the attachment id and its SHA-256 and the two space values. A duplicate prints exactly that look, even after the school changes its choice or uploads a new picture.
6. The default is STANDARD, so a school that never opens the **Look** tab prints exactly as TASK-067 does.

**DO NOT Touch / Out of Scope**
- No logo or wording editor, no show or hide of lines, and no Word or PDF templates (DEC-121). Only the four looks.
- The picture is never sent anywhere and is never logged. No internet.
- The numbers, the saved details and the rules of TASK-067 do not change.

**Acceptance Criteria**
- [ ] A school with no choice prints as before. Choosing CLASSIC or MODERN changes only the look, never the details.
- [ ] With LETTERHEAD, no detail, line or box touches the header or footer space, on a short and a very long (Hindi) set of details.
- [ ] A picture that is too big, not A4 shape, or not JPEG or PNG is refused with a plain message.
- [ ] A duplicate prints in the look that the original used, after the school has changed its look.
- [ ] Only the Principal can change the look, and the action checks it, not only the screen.

**Edge Cases to Handle**
- Both spaces at 0 and both at 100 mm, a picture with a see-through background, a picture changed after certificates were issued, and the test page with a very long name.

**Required Tests / Verification for Tester Agent:** TEST-168, TEST-169 (with the examples above and the three ready designs and a sample letterhead compared with approved pictures; no new test IDs, so there are still 256 tests)

## Stage 3: Transport, salaries and direct T-52 link

### TASK-071 — Bus routes, stops and vehicles

- **Phase / Milestone & Priority:** Stage 3, P1
- **Depends On:** TASK-070 (may start now, DEC-134)
- **Objective:** Record the school's transport.
- **Spec References:** UI-36, REQ-59, RULE-38, TBL-62, TBL-63, TBL-64

**Files to Create / Modify**
- src/SchoolManager.Application/Transport/RouteActions.cs
- src/SchoolManager.Desktop/Screens/UI36_Transport

**Detailed Implementation Instructions**
1. Build the Routes and stops tab and the Vehicles tab.

**DO NOT Touch / Out of Scope**
- No live tracking and no maps.

**Acceptance Criteria**
- [ ] A stop with students cannot be switched off until they are moved.

**Edge Cases to Handle**
- A route with no vehicle, and a stop fee of zero.

**Required Tests / Verification for Tester Agent:** TEST-174

### TASK-072 — Bus students and fees

- **Phase / Milestone & Priority:** Stage 3, P0
- **Depends On:** TASK-071
- **Objective:** Give students a stop, and charge the right bus fee each month.
- **Spec References:** UI-36, UI-12, REQ-59, RULE-24, RULE-38, TBL-30, TBL-65

**Files to Create / Modify**
- src/SchoolManager.Application/Transport/AssignStopAction.cs
- Screens/UI36_Transport/StudentsTab
- Screens/UI12_Admission

**Detailed Implementation Instructions**
1. Build the Students tab, and add the bus stop box to New admission.
2. Follow RULE-24 and RULE-38 for the fees.
3. If the school used its own "Bus fee" type before, show those students, so staff can stop the old fee and avoid charging twice.

**DO NOT Touch / Out of Scope**
- Never change a billed month.

**Acceptance Criteria**
- [ ] Changing the stop on the 10th changes the fee from the next unbilled month.

**Edge Cases to Handle**
- Stopping the bus mid-month, a bus with more students than seats, and a student who leaves.

**Required Tests / Verification for Tester Agent:** TEST-175, TEST-176

### TASK-073 — Salary parts and staff salaries

- **Phase / Milestone & Priority:** Stage 3, P0
- **Depends On:** TASK-070 (may start now, DEC-134)
- **Objective:** Set how each person's salary is made up.
- **Spec References:** UI-38, UI-37, REQ-60, REQ-62, DEC-05, DEC-30, TBL-67, TBL-68, TBL-69

**Files to Create / Modify**
- src/SchoolManager.Application/Payroll/SalaryActions.cs
- src/SchoolManager.Desktop/Screens/UI38_SalarySetup
- Screens/UI37_Staff/SalaryTab

**Detailed Implementation Instructions**
1. Build UI-38 and the Salary tab.
2. Every rate starts at 0 and is typed in by the school.
3. A rejoined staff member's join day is the new day, so do not use it to find old salaries or days (DEC-112).
4. Before starting, the Senior Developer checks with the Product Owner how the school works out ESI. The starter part is a percentage of Basic, and some schools may need a different base (DEC-30).

**DO NOT Touch / Out of Scope**
- No built-in PF, ESI or tax rates.

**Acceptance Criteria**
- [ ] A salary change applies from its date, and old payslips do not change.

**Edge Cases to Handle**
- No Basic part, deductions greater than earnings (warn), and two changes in one month (the one on the 1st, or the latest before it, is used).

**Required Tests / Verification for Tester Agent:** TEST-177

### TASK-074 — Staff advances

- **Phase / Milestone & Priority:** Stage 3, P1
- **Depends On:** TASK-073
- **Objective:** Record money given early and what is left to recover.
- **Spec References:** UI-37, REQ-61, RULE-39, RULE-30, TBL-70

**Files to Create / Modify**
- src/SchoolManager.Application/Payroll/AdvanceActions.cs
- Screens/UI37_Staff/AdvancesTab

**Detailed Implementation Instructions**
1. Build the Advances tab. Cash advances go into the daily book.

**DO NOT Touch / Out of Scope**
- No interest.

**Acceptance Criteria**
- [ ] What is left always equals the amount minus the recoveries on final payslips.

**Edge Cases to Handle**
- Two open advances (recover the older first), and a staff member who leaves with money still owed.

**Required Tests / Verification for Tester Agent:** TEST-178

### TASK-075 — Work out a payslip

- **Phase / Milestone & Priority:** Stage 3, P0
- **Depends On:** TASK-074
- **Objective:** Calculate salaries exactly.
- **Spec References:** RULE-39, RULE-13, REQ-61, TBL-72, TBL-73

**Files to Create / Modify**
- src/SchoolManager.Domain/Payroll/PayslipCalculator.cs

**Detailed Implementation Instructions**
1. Follow RULE-39 with half days and whole-number math.
2. Read each staff day that is **not final** through `PunchDay.WorkOut`, so a MANUAL day on a holiday, weekly day off or approved leave is paid as that, not as the hand mark. A final day is read exactly as it is stored (DEC-115, BUG-328).

**DO NOT Touch / Out of Scope**
- No screens and no saving.

**Acceptance Criteria**
- [ ] Every line and total is a whole rupee, except advances that had paise.

**Edge Cases to Handle**
- Months of 28, 29, 30 and 31 days, joining on the 16th, all days absent, a percentage of Basic, and net pay that would go below zero.

**Required Tests / Verification for Tester Agent:** TEST-179, TEST-180, TEST-181

### TASK-076 — Payroll run and payslips

- **Phase / Milestone & Priority:** Stage 3, P0
- **Depends On:** TASK-075
- **Objective:** Prepare, finalise, pay and print one month's salaries.
- **Spec References:** UI-39, UI-40, REQ-61, RULE-39, RULE-30, TBL-71, TBL-72, TBL-73

**Files to Create / Modify**
- src/SchoolManager.Application/Payroll/PayrollRunActions.cs
- src/SchoolManager.Printing/Payslips/Payslip.cs
- src/SchoolManager.Desktop/Screens/UI39_Payroll
- Screens/UI37_Staff/PayslipsTab

**Detailed Implementation Instructions**
1. Build the steps of UI-39. The accountant prepares, and the principal finalises.
2. Give payslip numbers only when finalising. Save the snapshot.
3. Cash salaries go into the daily book on the day they are paid.
4. Add the Staff group of UI-40.
5. Before a run is prepared, list every paid staff member with a day that has no row or is not finalised, and start the run only when the list is empty (DEC-120). Days before a person first joined, after they left, and between leaving and coming back are never in the list. Add examples to TEST-183: a person without a shift, and a person who joined on the 16th.

**DO NOT Touch / Out of Scope**
- No bank file for salary transfers.

**Acceptance Criteria**
- [ ] A final run cannot change. A correction goes in the next month with a named line.

**Edge Cases to Handle**
- Days not finalised (blocked, with links), a staff member with no salary, and stopping while finalising.

**Required Tests / Verification for Tester Agent:** TEST-182, TEST-183, TEST-184

### TASK-077 — T-52 reader, pretend machine and machine interface

- **Phase / Milestone & Priority:** Stage 3, P0 (DEC-124). It may start now, in parallel with Stage 2 (DEC-110, DEC-124).
- **Depends On:** TASK-056 (done)
- **Objective:** Read the punch log of the Realtime T-52 over the school network in a safe, read-only way, behind one interface that other machines can use later.
- **Spec References:** DEC-06, DEC-124, REQ-49, REQ-50, ARCHITECTURE.md section 10

**Files to Create / Modify**
- src/SchoolManager.Attendance.Contracts/IAttendanceMachineAdapter.cs, MachineRecord.cs (the common socket: read the records, test the connection; no screens, no database)
- src/SchoolManager.Attendance.T52/ (new project: frame building, frame parsing, `T52Adapter`)
- tests/ : a pretend machine `FakeT52Machine` (a small TCP listener on 127.0.0.1) and the examples below, added to TEST-185 and TEST-186
- The architecture test (ARCHITECTURE.md section 3) is changed in the same pull request to know the new project: Attendance.T52 may refer only to Contracts; Desktop meets it only in `App.xaml.cs`.
- `SchoolManager.Attendance.Helper` stays as it is, unused. A later machine that needs a maker's file will use it.

**Detailed Implementation Instructions**
1. The reader runs inside the app, on its own task. It uses plain TCP and no DLL of the maker (DEC-124). The protocol notes (layout of the frames and the three read requests) are in `docs/T52_READ_PROTOCOL.md`. Do not copy anything from `reference/T52ReadTest.cs`.
2. The reader sends **only** the read requests of `docs/T52_READ_PROTOCOL.md` section B (open, open, ask for the log) and the one fallback request. A test lists every request the code can build and finds only these. It never sends a delete, clear, clock or settings request.
3. Accept a reply only if the count, the length and every checksum agree. Otherwise return a plain error and nothing else. Frames can arrive split or joined: keep one growing buffer and parse each frame once. Never assume one receive is one frame.
4. Time limits: 5 seconds to connect; 8 seconds with no new byte; and an overall limit of 8 seconds plus 5 ms for each record, at most 120 seconds. A reply that announces more than 200,000 records is refused.
5. The fallback request (`docs/T52_READ_PROTOCOL.md` section C) is sent only after the count reply is complete and no byte has arrived for 2 seconds, at most once per read, and never while bytes are still coming.
6. A record is: the machine time (seconds since 2000-01-01, local, no time zone), the enroll number as text, and the flag as 4 bytes in hex. Keep the flag; do not use it.
7. `TestConnection` reads only what is needed to prove the link. Every error is plain words ("The machine did not answer", "The machine sent a reply that could not be read"), never a stack trace and never the address.

**DO NOT Touch / Out of Scope**
- No database, no screens, no attendance rules here. No Fix Clock, no Reset Admin (TASK-082, TASK-083). No fingerprint, face or name data. No DLL of Realtime. No real machine address, network detail or real staff data in code, tests or logs: tests use 127.0.0.1 and made-up numbers 1 to 9.

**Acceptance Criteria**
- [ ] Two reads of the pretend machine give identical data.
- [ ] A reply that is cut off, altered, split into 1-byte pieces, joined with another, too large, silent, or closed in the middle gives a plain error and returns nothing.
- [ ] A block that arrives 600 ms after the count does not trigger the fallback; a block that never arrives triggers it once, then gives a plain error.
- [ ] A 5,000-record log sent slowly in small pieces is read in full; 50,000 records are parsed in a few seconds.
- [ ] A test proves that only the allowed requests can be sent.

**Edge Cases to Handle**
- Count 0 and no block, an enroll number above 2^31, the time 2000-01-01 and a time far in the future, a reply with extra bytes, and two reads one after the other on one pretend machine.

**Required Tests / Verification for Tester Agent:** TEST-185, TEST-186 (with the examples above; no new test IDs)

### TASK-078 — Direct link to the Realtime T-52: storage, job and screens

- **Phase / Milestone & Priority:** Stage 3, P1 (DEC-124). Two pull requests: part 1 (storage and store step), part 2 (job and screens).
- **Depends On:** TASK-077, TASK-059
- **Objective:** Read the punches of the T-52 by itself every few minutes and use them like an imported file.
- **Spec References:** DEC-06, DEC-124, REQ-49, REQ-50, RULE-33, UI-27, UI-29, TBL-47, TBL-48, TBL-49

**Files to Create / Modify**
- A migration `NNNN_t52_link.sql` (NNNN is the next free number on main at the time of the merge; the first of the open migrations to merge keeps its number and the later ones rename theirs, DEC-125) and SCHEMA.md notes: `raw_punches.machine_flags` (no status column: bad dates are decided when a day is worked out); `attendance_machine.machine_number`, `check_minutes`, `last_read_ok_at`, `last_error`, `last_record_count`; `adapter_code` accepts `REALTIME_T52_LAN`
- src/SchoolManager.Application/Attendance/ReadMachineAction.cs and the change to `WorkOutDaysAction` / `PunchDay` (bad dates are ignored)
- src/SchoolManager.Desktop/ : the timer job, Screens/UI29_Machines (Machines tab), Screens/UI27_StaffAttendance (**Get from machine**, Review list)

**Detailed Implementation Instructions**
1. **Part 1.** `ReadMachineAction` calls the adapter, then stores with the **same code as the file import** (TASK-059): one `import_batch` for each read that adds something, source LAN, a punch that is already there is refused by the unique key. `created_by` is the user who last saved the machine. A repeat of the same person and second inside one read keeps both flags (sorted, no repeat); a repeat that arrives in a later read is refused by the unique key and the first flags stay. Every punch is stored as it came, also bad dates and unmatched IDs, and nothing is dropped. A punch is a bad date when it is before the setting `attendance.first_valid_date` (default 2020-01-01) or later than the PC time plus 5 minutes; this is NOT stored, it is decided every time a day is worked out (`PunchDay`), so a punch that was 10 minutes ahead counts later when the PC time has passed it. Each read works out again the days that are not final for the last 2 days and for every person with a new punch. The Review list shows bad dates by the same test. RULE-33 has the text.
2. **Part 2.** Every `check_minutes` (1 to 60, default 5) a read starts, one at a time (a second read is skipped while one runs), only while the app is open. It is off by default for each machine until the Principal turns it on. Only the Principal can turn the schedule on or off; the Admin may edit the machine, but any change of the address by anyone turns the schedule off until the Principal turns it on again. It must not stop when the screen locks, if the database stays open while locked; check how the lock works and tell the Planner if it does stop. After 3 failed reads in a row show a banner on UI-27 and on the Principal's Home: "The machine has not answered since 10:42". Show a drop in the record count as a warning.
3. UI-29 Machines tab: adapter, address, port, machine number, check minutes, on or off, **Test connection** (shows the PC time, and says that the machine's own time comes with TASK-082 because the reading protocol has no clock request, DEC-129), last read, result and record count. UI-27: **Get from machine** and a **Review** list (bad dates; unmatched IDs open the picker of UI-28).
4. The Machines tab says "Not yet proven with a full log" until TASK-084 has passed (a fixed text, taken away by a code change after the Product Owner says so).
5. All checks are in the actions, not only on the screens (RBAC). Nothing prints the address, an enroll number of a real person or a punch time in a log.

**DO NOT Touch / Out of Scope**
- No delete, clear, clock or settings request to the machine. No fingerprint or face data. No change to the attendance rules except "bad dates are left out". Fix Clock and Reset Admin are separate tickets.

**Acceptance Criteria**
- [ ] Reading twice adds no duplicate punch. A file import and a read of the same punches give the same days.
- [ ] Bad dates and unmatched IDs are stored and listed; a bad date never changes a day. A punch 10 minutes ahead of the PC is left out now and counts after 10 minutes, and a file import of the same punches gives the same days.
- [ ] After the network cable is unplugged and plugged back, the missed punches appear by themselves.
- [ ] Two reads never run together. The job is off until the Principal turns it on. A banner appears after 3 failed reads.

**Edge Cases to Handle**
- Wrong address, machine off, cable pulled, the machine's clock wrong (show both times), a read that adds 100,000 punches, and the app closed in the middle of a read (nothing half saved).

**Required Tests / Verification for Tester Agent:** TEST-187, TEST-188, and TEST-149 to TEST-151 with the examples above (the real-machine parts are in TASK-084)

### TASK-082 — Fix Clock for the T-52

- **Phase / Milestone & Priority:** Stage 3, P2 (DEC-124). It holds up no gate.
- **Depends On:** TASK-078
- **Objective:** Let an authorised person set the clock of the machine right with one button.
- **Spec References:** DEC-124, UI-29

**Files to Create / Modify**
- src/SchoolManager.Application/Attendance/FixMachineClockAction.cs, a dialog on the Machines tab (UI-29)
- the clock requests in `SchoolManager.Attendance.T52`, in a class separate from the reader (the layout of the clock requests is in `docs/T52_READ_PROTOCOL.md` section F; Reset Admin is never written there)

**Detailed Implementation Instructions**
1. Permission: the Principal and the Admin. It is separate from reading, never on a timer, and never runs while a read runs (one shared lock). Only this named action; it never accepts bytes from outside.
2. The dialog shows the machine time, the PC time and the difference, and asks the user to confirm that **the PC time is right** (the app has no other time source). It refuses if the PC time is before `attendance.first_valid_date`.
3. Order: open, pause the machine, set the clock, resume, read the clock back. Success only if the difference is at most 5 seconds. **Always resume the machine**, also after an error (reconnect and try once more).
4. **Test connection** on UI-29 also shows the machine time and the difference from now on (DEC-129). UI-29 warns when the machine is more than 2 minutes wrong. It never fixes it by itself. Punches already saved with a wrong date stay in the review list.
5. Log who pressed it, when, which machine and the result.

**DO NOT Touch / Out of Scope**
- No other request to the machine. The reader (TASK-077) does not get any clock or setting request.

**Acceptance Criteria**
- [ ] On the pretend machine the requests go in the order above and resume is sent after a failure.
- [ ] Someone without the permission is refused and the attempt is logged.
- [ ] On the real machine (TASK-084): set the clock wrong by hand, press the button, and the next punch has the right time.

**Edge Cases to Handle**
- Cable pulled in the middle (a plain failure, and the machine accepts punches again after it is reconnected), a PC clock that is wrong, and a machine that does not resume at once.

**Required Tests / Verification for Tester Agent:** TEST-187, TEST-188 (with the examples above; no new test IDs)

### TASK-083 — Reset Admin for the T-52

- **Waits (DEC-124).** The Product Owner keeps the repository public until version 1 is finished and then makes it private. This feature lets a person open a machine's menu, so it is not started, and its commands are not written in this repository, until the repository is private. The full ticket text is kept in the project folder (`planner/t52/`), not here.
- **Phase / Milestone & Priority:** Stage 3, P2. **Depends On:** TASK-082 and the repository being private.

### TASK-084 — Large-log test and trial of the T-52 link

- **Phase / Milestone & Priority:** Stage 3, P0 (DEC-124). With the Product Owner and the real machine. TASK-079 depends on it.
- **Depends On:** TASK-078
- **Objective:** Prove the link with a full-size log before staff rely on it.
- **Spec References:** DEC-124, REQ-49

**Detailed Implementation Instructions**
1. No new code except fixes. The Planner gives the Product Owner beginner steps for each test, and the results go into DECISIONS.md.
2. Tests: (a) a log of hundreds, then thousands of records, read in full or not at all; (b) an empty log; (c) a full log: how many records fit and what happens; (d) punching during a read; (e) what the flag means (make known IN, OUT, finger and other punches and compare); (f) the cable pulled in the middle of a read; (g) a power cut and the clock afterwards; (h) Fix Clock; (i) a week of reads next to the current method, compared every day. TEST-152 is changed to: a file written by our own reader imports with no column matching.
3. Realsoft and School Manager are never used on the machine at the same time.
4. When (a) passes, the text "Not yet proven with a full log" is taken away (one small ticket for the coder).

**Also check (ruling on PR 142):** do all status replies of a read carry the same record count, as the strict reader requires? Write the result in the report.

**Acceptance Criteria**
- [ ] (a) to (i) are done and written down, or the failures are fixed and repeated. Nothing is marked ready for staff before (a) passes.

**Required Tests / Verification for Tester Agent:** TEST-187, TEST-188, TEST-152

### TASK-085 — Staff today view

- **Phase / Milestone & Priority:** Stage 3, P2 (DEC-124). It holds up no gate.
- **Depends On:** TASK-078, TASK-086
- **Objective:** Show on Home how many staff are present, late, on leave, not arrived yet and absent today, from the punches.
- **Spec References:** DEC-124, RULE-33, UI-06, UI-08, UI-27

**Files to Create / Modify**
- src/SchoolManager.Application/Attendance/StaffTodayQuery.cs (read only; it uses the same logic as `PunchDay.WorkOut`)
- src/SchoolManager.Desktop/ : the card on Home (Principal and Receptionist), the **Today** tab of UI-27
- the setting `home.staff_today_order` (the code and the table row in the same pull request), changed by the Principal in Settings, on the Leave tab next to the first punch cut-off (DEC-131)

**Detailed Implementation Instructions**
1. It is a live, read-only view of today. It never writes a stored day. The day is still worked out and finalised by RULE-33 afterwards.
2. For each staff member, in the order of RULE-33: holiday or weekly day off ("Off today", not counted); approved leave (On leave); a hand mark for today; punches (bad dates, repeats and double taps left out): the first is IN, Present or Late by shift start plus grace; with one punch the person is still in and OUT is blank; no punch: **Not arrived yet** until shift start plus `attendance.first_punch_cutoff_minutes`, or until the shift ends when that setting is empty, and then **Absent**; a first punch after the cut-off shows as Absent with the note "Punched 11:42, needs approval" (TASK-086); a person with no shift is not listed unless they punch, and is never Not arrived or Absent; a day before joining or between leaving and coming back is never listed (DEC-112, DEC-119).
3. The card follows the approved pictures (`docs/approved/task-085/`, and `UI_GUIDE.md` UI-06): title, date and time, a status line, five count boxes that filter the list, a table of name with shift, In, Out and a status chip with an icon and the word, "Showing 3 of 12" and **See all staff**. The first three rows follow `home.staff_today_order` (Problems first by default, By name, By IN time). The full list is the **Today** tab of UI-27 with the same filter. It refreshes every minute while shown and after each read.
4. If the machine has not been read for more than three check intervals, has not been read today, or the last read failed, the Absent and Not arrived yet counts show "-" and the line says "Machine last read 09:10. Absent numbers are not shown until it is read again." A school with no machine sees hand marks only and no machine line.
5. Receptionist Home shows the same card. The Principal's "Needs you" list gets "Late punches to approve (3)" (TASK-086).

**DO NOT Touch / Out of Scope**
- No change to stored days. No new attendance rule. No upload of staff to the machine.

**Acceptance Criteria**
- [ ] On the pretend machine, a punch at 08:55 shows the person as Present within one refresh; no punch at 08:00 is Not arrived yet, and Absent only at the cut-off or the shift end.
- [ ] Staff on leave or on a holiday are never Absent; a stale machine hides the two counts; the view never changes a stored day (a test compares the table before and after).
- [ ] The screen fits at 100% and 125%, in light and dark, and works by keyboard (Gallery check).

**Edge Cases to Handle**
- No shift, a person who joined today, a shift that ends before the cut-off, 200 staff, and the PC clock changed during the day.

**Required Tests / Verification for Tester Agent:** TEST-147, TEST-187 (with the examples above; no new test IDs)

### TASK-086 — Late first punch needs the Principal's approval

- **Phase / Milestone & Priority:** Stage 3, P2 (DEC-124). It changes merged work (TASK-057, TASK-058) in a small, additive way; it is off by default.
- **Depends On:** TASK-058
- **Objective:** Let the Principal decide about a first punch that comes very late, without anyone punching again.
- **Spec References:** DEC-124, RULE-33, RULE-09, RULE-39, UI-27, UI-06

**Files to Create / Modify**
- src/SchoolManager.Application/Attendance/ : `PunchDay` / `WorkOutDaysAction` (step 4 of RULE-33), the decision action (Principal only)
- the setting `attendance.first_punch_cutoff_minutes` in Settings (UI-29 section) and `Settings.cs`; the table row in the same pull request (TEST-210)
- UI-27 review row, UI-06 "Needs you"
- tests: examples in TEST-143 to TEST-148 and TEST-187 (no new test IDs)

**Detailed Implementation Instructions**
1. Setting (Principal only): minutes after the shift start (empty = off; 1 to 480). Empty changes nothing: every existing test gives the same result.
2. When it is set and the first good punch of the day is later than shift start plus the setting, and steps 1 and 2 of RULE-33 (holiday, leave) do not apply first, the day is ABSENT with the review reason "Late punch needs approval: first punch 11:42" and needs review. The punch is stored with its real time.
3. The Principal opens the row and chooses **Late**, **Half day** or **Keep absent**, with a short reason. It is stored as a hand mark (source MANUAL) with the old value, new value, user and time, and beats the punches from then on. Only the Principal may; Admin and the office are refused in the action. While a day waits for this, every other hand-mark action (the normal UI-27 marking) refuses a mark for that person and day by anyone but the Principal, with the message "Waiting for the Principal's approval of a late punch". A mark by someone else made before the late punch arrived does not end the wait: the day still needs the Principal's choice. Nobody punches again.
4. A day that needs review cannot be finalised, so a month with an undecided late punch cannot have its salary run (RULE-33, RULE-39).
5. "Needs you" on the Principal's Home gets "Late punches to approve (3)" with a button.
6. Changing the setting works out only days that are not final again.

**DO NOT Touch / Out of Scope**
- No change to finalised days, to the OUT time or to the raw punches.

**Acceptance Criteria**
- [ ] With the setting empty, all existing attendance tests give the same results.
- [ ] A late first punch gives ABSENT with the reason and the real time; the same by a file import and by the machine.
- [ ] The Principal's choice is kept after the day is worked out again; Admin and office are refused, also through the normal marking page, and an earlier office mark does not remove the wait; a hand mark by the Principal made earlier still wins; the day cannot be finalised until decided.

**Edge Cases to Handle**
- A first punch exactly at the cut-off, a person on leave or on a holiday who punches late, a person with no shift, two punches before and after the cut-off, and the setting changed after a decision.

**Required Tests / Verification for Tester Agent:** TEST-143 to TEST-148, TEST-187 (with the examples above; no new test IDs)

### TASK-087 — Houses and the student's ID card address

- **Phase / Milestone & Priority:** Stage 3, P2 (DEC-125). It holds up no gate and may start now.
- **Depends On:** TASK-067
- **Objective:** Let a school define its houses once (name and colour), give each student a house, and keep a short address for the ID card next to the full address.
- **Spec References:** DEC-125, REQ-57, UI-35, `docs/approved/task-088/design-spec.md` (the pictures are in the same folder)

**Files to Create / Modify**
- a migration (the next free number on main at the time of the merge) and SCHEMA.md notes: table `house` (id, name, colour code, active) and on the student `house_id` (can be empty) and `id_card_address`
- src/SchoolManager.Application/ : house actions (add, rename, change colour, deactivate) and the student save actions
- src/SchoolManager.Desktop/ : Settings > Houses (Principal and Admin), the House pick-list and the "Address for ID card" box with a counter on the student add and edit screens, the import (optional House and ID card address columns)

**Detailed Implementation Instructions**
1. Houses: name (unique, at most 30 letters) and one of six colours: Red, Green, Blue, Yellow, Orange, Purple. A house with students can be made inactive but not deleted. Principal and Admin only, checked in the action, with history.
2. House on the student is optional. The import matches the House column by name; an unknown house is a row error, not a new house.
3. ID card address: at most **28 characters** on one line, shown with a counter "23 of 28". It is required when a student is admitted, except that a student with no full address (old or imported) is saved with it empty and the "check" flag; at admission with an address typed it cannot be empty. When the full address is typed it is copied into this box, cut at the last word end that fits, until the user edits the box by hand; after a hand edit it is never filled again. Text over the limit cannot be saved. Editing it never changes the full address.
4. Students already saved: the migration fills the box from the full address cut at a word end within 28 characters and sets a flag "check". The flag is shown on the student and in the print list of TASK-088 until a user saves the box by hand. The import without the column does the same cut.
5. If the full address changes later: a box that was never edited by hand is refreshed; a hand-edited box stays, and the edit screen shows "Full address changed. Check the ID card address."
6. Examples go into existing tests (no new test IDs). Nothing logs an address or a name.

**DO NOT Touch / Out of Scope**
- No card drawing (TASK-088). No change to the full address.

**Acceptance Criteria**
- [ ] A school can add houses and give students a house, with history; a house with students cannot be deleted.
- [ ] The card address cannot be saved empty at admission or over 28 characters; the full address is never changed by it; old students get a cut copy with the check flag.

**Edge Cases to Handle**
- An address with no space in the first 28 characters, Hindi text (28 characters, not bytes), a house made inactive that still has students, and two PCs importing the same house name.

**Required Tests / Verification for Tester Agent:** examples added to the student and import tests

### TASK-088 — ID card styles, colours and preview

- **Phase / Milestone & Priority:** Stage 3, P2 (DEC-125). It changes the cards of TASK-068.
- **Depends On:** TASK-068, TASK-087
- **Objective:** Offer three upright ID card styles in the school's colour or the student's house colour, with a preview.
- **Spec References:** DEC-125, UI-35, REQ-57, `docs/approved/task-088/design-spec.md` and the pictures in the same folder

**Files to Create / Modify**
- src/SchoolManager.Printing/IdCards/ : the three styles (Band header, Round photo, Side stripe), colours, long-name rules; the Inter font in the Printing project
- the settings (changed by the Principal only) `idcards.style` (BAND, ROUND or STRIPE; default BAND), `idcards.colour` (one of 10 school colours; default 1) and `idcards.use_houses` (ON or OFF; default OFF); the code and the table rows in the same pull request (TEST-210)
- src/SchoolManager.Desktop/Screens/UI35_IdCards : style and colour choice, preview of the first selected card, the list of students whose card address needs checking

**Detailed Implementation Instructions**
1. Card size 54 x 85.6 mm upright, 9 per A4 page (3 x 3, with a 4 mm gap between cards, 170 x 264.8 mm), corner radius 3.2 mm, bleed 2 mm, safe margin 3 mm, lanyard keep-out in the top 13.3 mm. Fonts Inter (and Noto Sans Devanagari as now), nothing under 6 pt. Colours and sizes are in the design spec and its pictures.
2. All three styles show the same details: school logo and name, photo, name, class, admission number, parent, phone, the **ID card address** (one line, 28 characters, at the bottom of the details) and the session year. Adding the address costs photo height (Style 1: 25 mm, Style 3: 26.5 mm, Style 2: round 21.6 mm). These are the photo sizes when everything is normal. A long name, class or parent name may shrink the photo further, down to 20.5 mm tall (Style 2: 19 mm across), by the design spec rules; nothing else may shrink it. The address line shrinks down to 6 pt and the house name is never cut (the session year is dropped from the strip first); a line that still does not fit puts the student in the "Check these before printing" list. The design spec says the session year in the strip costs 2.5 mm of photo height, but the 25 mm of Style 1 is meant to include it; the coder checks this with one preview picture that shows the address and the taller strip with the session year together, on the longest sample, and tells the Planner if the photo must be smaller (BUG-445) (the Planner has no picture of this case).
3. With `idcards.use_houses` ON, a student with a house takes the house colour and the house name is printed in words in the bottom strip (Style 2: footer band); a student without a house takes the school colour. Colour is never the only cue: the house name is always in words, and the card must stay readable in black and white.
4. UI-35 shows a preview of the first selected card in the chosen style (moved from TASK-068, DEC-125), and a list "Check these before printing" with the students whose card address is flagged.
5. Only the Principal and Admin change the settings. Print and preview are in the actions with the same permission as TASK-068.
6. Examples go into TEST-170 and the Gallery check of UI-35 (no new test IDs).

**DO NOT Touch / Out of Scope**
- No back side, no barcodes, no card printer. The school address is only the one-line card address. No school's own colour: only the 10 school colours and the 6 house colours. TASK-088 replaces the landscape card of TASK-068; the old design goes away when it is merged.

**Acceptance Criteria**
- [ ] The three styles print at the right size with the long-name examples of the design spec, with and without a photo, in a school colour and in each of the six house colours.
- [ ] A card for a student with a house prints the house name in words; the preview matches the print.

**Edge Cases to Handle**
- A very long school name (three lines in Style 3), a student without a house when houses are on, a yellow or orange house (dark text), and 10 students (two pages).

**Required Tests / Verification for Tester Agent:** TEST-170 (examples added)

### TASK-089 — Print-ready ID card PDFs for an outside printer

- **Phase / Milestone & Priority:** Stage 3, P2 (DEC-125). It waits for the Product Owner's details on the page types if they change.
- **Depends On:** TASK-088
- **Objective:** Let a school that uses an outside printer export finished ID cards, class by class, so the printer only prints and fits the lanyards.
- **Spec References:** DEC-125, UI-35, REQ-57

**Files to Create / Modify**
- src/SchoolManager.Printing/IdCards/ : two page types
- src/SchoolManager.Desktop/Screens/UI35_IdCards : **Export for printer** with class (or house, or whole school), page type and a folder to save in

**Detailed Implementation Instructions**
1. Page type 1 (the default): A4 sheets, 9 upright cards per page with cut marks outside the cards. Page type 2: one card per page at the exact card size with the 2 mm bleed, for plastic card printers.
2. One PDF for each class (a house or the whole school is also saved as one PDF for each class). A name like `Class 8 B - ID cards.pdf`, no student names in the file names.
3. Permission: the same as exporting other student lists (Principal, Admin and Accountant per ARCHITECTURE.md section 8 is NOT assumed: Principal and Admin only until the Planner says otherwise). The export is written to the audit log (who, when, which class, how many cards). Nothing logs a name.
4. The cards are those of TASK-088 (style, colour, house, card address). Students whose card address is flagged are listed first with a warning; the export is still allowed.

**DO NOT Touch / Out of Scope**
- No Excel list and no photo folder (the Product Owner has not asked for them). No upload to any service.

**Acceptance Criteria**
- [ ] Both page types come out at the right size for a class of 11 students (two pages in type 1) and open in a normal PDF viewer.
- [ ] The audit log shows the export; a user without permission is refused in the action.

**Edge Cases to Handle**
- A class with no students, a student with no photo, a folder that cannot be written to, and a very large school (many classes in a row, with progress and a cancel button).

**Required Tests / Verification for Tester Agent:** TEST-170 (examples added)

### TASK-090 — Stage 0 print ruler pages (Issue 168)

- **Phase / Milestone & Priority:** Stage 0 test app only, P2 (DEC-140). No gate waits for it.
- **Depends On:** TASK-008 (the Stage 0 test app)
- **Objective:** Find out why the HP LaserJet M1005 class driver on Windows 11 prints the 72 mm sample about 1.23 times too big at a screen scale of 125%, although our drawing is exactly 210 x 297 mm.
- **Spec References:** DEC-140, Issue 168

**Files to Create / Modify**
- tools/Stage0 : a **Print ruler pages** button
- src/SchoolManager.Printing/Common/PrinterService.cs and WindowsPrintSystem.cs : new ruler methods may be added to these two files
- src/SchoolManager.Printing/Common/IPrinterService.cs : a `Notes` field on `PrintResult` (empty for a normal print)
- tests/SchoolManager.Printing.Tests : tests for the ruler pages (no new test ID)

**Detailed Implementation Instructions**
1. The button prints A4 sheets with strips of 100 mm. Each sheet is printed a different way (as the app runs, with the printing thread system DPI aware, not DPI aware). Each sheet has one plain drawn bar and several ways of sending a picture (picture at 600 dpi 1:1, picture stretched, millimetre units, source rectangle given, and the plain Windows calls StretchDIBits and SetDIBitsToDevice). The strips stay inside the printable area.
2. The way receipts and other pages are printed today (`Print` and `PrintStrip`) does not change. Only new ruler methods are added.

**DO NOT Touch / Out of Scope**
- The existing printing methods (`Print`, `PrintStrip`) and their behaviour, the school app and every gate.

**Acceptance Criteria**
- [ ] The button prints the sheets without an error, and the printing tests pass.
- [ ] The Product Owner measures the strips with a ruler on the HP M1005 and reports the sheet number and the strip number of each strip that is 100 mm.

**Required Tests / Verification for Tester Agent:** the existing printing tests (no new test ID)

### TASK-091 — True-size pictures on printer drivers (Issue 168)

- **Phase / Milestone & Priority:** Stage 0 print fix that every stage depends on, P0 (DEC-141). It must be Done before TASK-079.
- **Depends On:** TASK-090 (the ruler results)
- **Objective:** Pictures print at their true size on the HP LaserJet M1005 class driver at a screen scale of 125%. The ruler sheets showed that pictures sent through GDI+ DrawImage print about 1.25 times too big, while pictures sent with the plain Windows call StretchDIBits (and drawn bars) are exact.
- **Spec References:** DEC-141, DEC-140, Issue 168

**Files to Create / Modify**
- src/SchoolManager.Printing/Common/WindowsPrintSystem.cs : the picture path of `Draw` only
- tests/SchoolManager.Printing.Tests : tests that compare the size of the drawn picture in device dots (no new test ID)

**Detailed Implementation Instructions**
1. `Draw` sends each picture to the printer with StretchDIBits in device dots, so that the printed size follows the page size and the printer's dots per inch and not the Windows screen scale.
2. Every output that uses `Draw` keeps its page size, place, margins, colours and Hindi text exactly: receipts, certificates, ID cards, report cards, payslips and A4 pages. Printers that were already right stay right. PDF output does not change.
3. A test checks the drawn picture size in device dots for a 72 mm and an 80 mm picture at 203, 300 and 600 dpi.

**DO NOT Touch / Out of Scope**
- The layout and the content of any page, the PDF code, and every other part of printing.

**Acceptance Criteria**
- [ ] The existing printing tests pass without being changed, and the new size test passes.
- [ ] The Product Owner prints the 80 mm sample and the Hindi A4 page from the Stage 0 test app on the HP M1005 at 125% scale: the 80 mm sample is 72 mm wide and the A4 rule is as drawn (TEST-020).
- [ ] Before TASK-079 the Product Owner also prints one receipt, one report card and one ID card from the real app and checks the size.

**Required Tests / Verification for Tester Agent:** the existing printing tests (no new test ID); TEST-020 by hand

### TASK-092 — Try again when another program holds a key file (BUG-661)

- **Phase / Milestone & Priority:** Small fix in the Stage 1 key code, P3. No gate waits for it. QA found it on 29 Dec 2026 in PR 201.
- **Depends On:** TASK-003 (the key store)
- **Objective:** If another program (for example a virus scanner) holds a new key file for a moment, saving the key no longer fails. Today `KeyStore.Write` saves the key to a `.tmp` file and renames it; if the rename fails once, step 1 of the setup says "The school's protected key could not be saved" and the user must try again.
- **Spec References:** BUG-661 (QA verdict of PR 201), ARCHITECTURE.md section 5 (keys)

**Files to Create / Modify**
- src/SchoolManager.Data/Keys/KeyStore.cs : `Write` only
- tests/SchoolManager.Data.Tests : one test with the existing test IDs of the key store (no new test ID)

**Detailed Implementation Instructions**
1. In `Write`, try the rename a few times (up to 5 tries, short waits of 50 to 500 ms) before giving up. Only `IOException` and `UnauthorizedAccessException` are tried again; the last error is passed on as now.
2. A key is never written twice in two places, and no `.tmp` file is left after a success or after the final failure.
3. Nothing about the content, the place or the protection of the key files changes.

**DO NOT Touch / Out of Scope**
- Any other part of the key code, the setup steps and their messages.

**Acceptance Criteria**
- [x] A test blocks the rename for a moment and then allows it: the key is saved and no `.tmp` file is left.
- [x] A rename that stays blocked still gives the same message as today, and no `.tmp` file is left.
- [x] All existing tests pass without being changed.

**Required Tests / Verification for Tester Agent:** the existing key store tests (no new test ID)

### TASK-093 — Paid-until date in new licence keys (no locking yet)

- **Phase / Milestone & Priority:** Small licence change before the release, P2. Only TASK-079 (release) waits for it, because after release a key format change means every school must update. Decided by the Product Owner on 1 January 2027: "Before release, date field only" (DEC-161).
- **Depends On:** TASK-023 (licence key)
- **Objective:** A new licence key can carry a paid-until date, signed with the key. The app reads and checks it, **but nothing is locked and nothing new is shown to the user**. Keys already made (version 1) keep working exactly as today and never expire. Locking, warnings, grace days, renewal codes and the customer manager come after the release as separate tickets.
- **Spec References:** BUSINESS_RULES.md RULE-16, DECISIONS.md DEC-35, DEC-89, DEC-91, DEC-161, ARCHITECTURE.md (licence)

**Key format (DEC-161)**
- Version 1 (as today): the first part holds byte `1` then the cleaned school name in UTF-8.
- Version 2 (new): the first part holds byte `2`, then **two bytes** (big-endian) with the number of days since 1 January 2020 (1 January 2020 is day 0) up to the paid-until date, then the cleaned school name in UTF-8. The second part is the signature of those bytes, exactly as today. The date can be 1 January 2020 to 6 June 2199 (day 0 to day 65535).
- The two-byte date is part of the signed bytes, so changing it makes the key invalid. The name rule (cleaned name, spaces and capitals ignored) is the same for both versions.

**Files to Create / Modify**
- src/SchoolManager.Domain/Licence/LicenceKey.cs : accept versions 1 and 2; new `Create(schoolName, paidUntil, ECDsa)` (the old `Create(schoolName, ECDsa)` stays and still makes version 1); new `PaidUntil(key, schoolName[, publicKey])` returning `DateOnly?` (null for a version 1 key, or for a key that is not valid); `IsValid` is true for a good key of either version
- tools/LicenceMaker (Maker.cs and the command line in Program or its equivalent) : `make` takes an optional `--paid-until yyyy-mm-dd`. Without it the key is version 1 as today. With it the key is version 2. A date before 1 January 2020, after 6 June 2199, or not a date gives a plain message and no key
- tests/SchoolManager.Domain.Tests/LicenceTests.cs : new test methods only, in the existing class (no new test ID)
- tests/SchoolManager.Application.Tests/LicenceBlockTests.cs and tests/SchoolManager.Data.Tests : only if an existing check needs a version 2 key

**Detailed Implementation Instructions**
1. Keep `Version` checks strict: a payload whose first byte is neither 1 nor 2, a version 2 payload shorter than 4 bytes, or a name that does not match is refused, as today. Decoding stays strict Base64 URL, UTF-8 stays strict.
2. `IsValid` does not look at the date. A version 2 key whose date is in the past is **still valid** in this ticket. Nothing in the app reads `PaidUntil` yet except the tests and the tool. Do not add a date to any screen, message, log, Problem report or backup.
3. `NameChangeNeedsWarning` and `Allows` are unchanged.
4. The public key in the app, the private key and the test key of DEC-89 are not touched. The test key is version 1 and must still pass TEST-212.
5. LicenceMakerWindow is not changed: it keeps making version 1 keys. The command line is the only way to make a dated key until the customer manager exists.
6. The private key is never read, printed or written by the tests. Use a key the test makes for itself, as the existing tests do.

**DO NOT Touch / Out of Scope**
- Any screen, the locking of Settings, Home warnings, grace days, renewal codes, a clock check, the customer list, LicenceMakerWindow, the installer.
- The public key constant and any real key.

**Acceptance Criteria**
- [x] A version 1 key made by the old `Create` is accepted as before, and `PaidUntil` is null for it.
- [x] A version 2 key is accepted for its school (spaces and capitals ignored, a Hindi name too), refused for another name, and refused when any one character of it is changed, including in the date part.
- [x] `PaidUntil` returns the date that was put in, at the first day (1 Jan 2020), a normal date, and the last day (6 Jun 2199); a key with a date outside the range cannot be made.
- [x] A version 2 key with a past date is still valid, and the app still allows everything RULE-16 allows for a valid key.
- [x] The stored bytes are checked too: 1 January 2020 is `0, 0` and 6 June 2199 is `255, 255` (BUG-860).
- [x] A payload with version byte 3, and a version 2 payload with fewer than 4 bytes, are refused.
- [x] `LicenceMaker make` without `--paid-until` gives a key the app accepts as version 1; with `--paid-until 2027-03-31` gives a key the app accepts and `PaidUntil` says 31 Mar 2027; a bad date gives a plain message and no key.
- [x] TEST-212 still passes with the test key, and all existing tests pass without being changed.
- [x] No licence key, date or private key is written to a log or shown in an error.

**Required Tests / Verification for Tester Agent:** the existing licence tests (TEST-212, TEST-213 and the LicenceTests class) plus the new methods above (no new test ID)

### TASK-079 — Final check and version 1 release

- **Phase / Milestone & Priority:** Stage 3, P0
- **Depends On:** TASK-072, TASK-076, TASK-078, TASK-084, TASK-091, TASK-093
- **Objective:** Prove that the whole first version is ready for schools.
- **Spec References:** DEC-04, DEC-08, REQ-01, REQ-02, REQ-03, REQ-07, REQ-08, TEST_PLAN.md

**Files to Create / Modify**
- docs/stage3-report.md
- docs/user-help.md

**Detailed Implementation Instructions**
1. Fix the bugs the QA Tester finds. Add no new features.
2. Run every test, and update filled Stage 1 and Stage 2 schools to the final version.
3. Write short help pages for F1, one for each main page, and set the F1 key (DEC-84).
4. **After the release (Product Owner, DEC-124):** make the repository private, then TASK-083 (Reset Admin) may start. Before that, check that the repository holds no machine address, no key and no real school name. **CI cost:** a private repository has a monthly limit of free CI minutes, and the Windows job takes about 30 minutes a run (counted at twice the minutes). Before making it private the Planner changes `ci.yml` so that the Windows job runs only when a pull request is marked ready and on main, and the Product Owner is told the expected monthly minutes (DEC-124).

**DO NOT Touch / Out of Scope**
- No new modules.

**Acceptance Criteria**
- [ ] **Gate:** no open P0 or P1 bugs, all tests pass, and the Product Owner's full checklist is signed.
- [ ] The large-log test of the T-52 link (TASK-084) has passed, or the Product Owner decides to release without the direct link.
- [ ] The 80mm test on real paper has passed with the new code (TASK-091), or thermal printing is marked "not yet tested" in the release notes.
- [ ] After the print size fix (TASK-091, DEC-141) the Product Owner has printed one receipt, one report card and one ID card from the real app and checked the size.
  - Progress, 29 Dec: the A4 fee receipt (two copies on one sheet) was printed again from the real app after installing a build with the print fix (CI run 52523538350, main a0bfcec, HP LaserJet M1005 class driver), at 125% and at 100% screen scale. By eye, not measured: the school name is centred, the dotted cut line is about the middle, the rupee amounts are on the right, and the copy label and the signature line show in full (the photo has the two sheets overlapping, and it was not said which sheet is which scale). A thick dark line crossing each sheet at a different height is taken as a printer or toner mark, not the app. The first print, from an older build, was wrong in these places (the installed build was older than PR 194). Still to do from the real app: the size of this receipt is still to be measured with a ruler, and one report card and one ID card are still to be printed and checked. The 80 mm thermal print is not tested.

**Edge Cases to Handle**
- Two different schools on two PCs never share data, keys or numbers.

**Required Tests / Verification for Tester Agent:** TEST-189, TEST-190, TEST-191
