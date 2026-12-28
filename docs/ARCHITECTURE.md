# Architecture

**Status:** Approved on 24 December 2026 (DEC-11).
**Reads with:** DECISIONS.md, SCHEMA.md, BUSINESS_RULES.md, UI_GUIDE.md.

## 1. Summary

- A Windows desktop app in C# on .NET 10, with WPF screens and a locked SQLite database on the PC.
- It needs no internet for daily work.
- Screens, actions, rules, storage and printing are separate projects, so each can be tested alone and several PCs can be supported later.

## 2. Technology (DEC-08)

| What matters | WPF + .NET 10 | Avalonia 12 + .NET 10 | WinUI 3 + .NET 10 |
|---|---|---|---|
| Works fully offline, stable for years | 5 | 4 | 3 |
| Memory and speed on a 4 GB PC | 4 | 4 | 3 |
| Installer size | 4 | 4 | 2 |
| A4, PDF and 80mm printing | 5 | 3 | 3 |
| Windows 11 look, light and dark | 4 | 4 | 5 |
| Automated testing | 5 | 4 | 4 |
| How reliably an AI coder can write it | 5 | 4 | 2 |
| Ready for several PCs later | 5 | 5 | 5 |
| **Total out of 40** | **37** | **32** | **27** |

Scores are the Senior Developer's judgement. Tauri and Electron were ruled out because they carry or need a web browser engine.

**Support dates**
- .NET 10 is supported until [14 November 2028](https://raw.githubusercontent.com/dotnet/core/main/release-notes/releases-index.json). Plan the move to the next long-term version before then.
- Microsoft's [support list](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md) does not name ordinary Windows 10 22H2. Stage 0 must prove that the app runs there.

### Pinned parts

Versions live only in `Directory.Packages.props`. A ticket may not add or update a part unless it says so.

| Part | Version | Job |
|---|---|---|
| .NET runtime with WPF | 10.0.16 | Base and screens |
| CommunityToolkit.Mvvm | 8.4.2 | Connects screens to logic |
| Microsoft.Extensions.Hosting | 10.0.16 | Starts the app and joins its parts |
| Microsoft.Data.Sqlite.Core | 10.0.16 | Talks to SQLite |
| SQLite3MC.PCLRaw.bundle | 2.8.0 | Locked SQLite in SQLCipher 4 format |
| Dapper | 2.1.100 | Turns rows into objects |
| QuestPDF | 2026.9.2 | A4 PDFs and receipt pictures |
| ClosedXML | 0.105.1 | Excel files |
| Serilog, Serilog.Sinks.File | 4.4.2, 8.0.0 | Logs |
| System.Security.Cryptography.ProtectedData | 10.0.16 | Windows key protection |
| xunit.v3 | 4.0.4 | Tests |
| FlaUI.UIA3 | 5.0.0 | Clicks through the real app in tests |
| Inno Setup | 7.1.0 | Installer |
| Inter, Noto Sans, Noto Sans Devanagari | Files in the app | Fonts, Open Font License |

- Never use `Microsoft.Data.Sqlite`, or any package whose name starts with `SQLitePCLRaw.bundle_` or `SQLitePCLRaw.lib.`. They bring a second, conflicting copy of SQLite. The only SQLite packages allowed are `Microsoft.Data.Sqlite.Core`, `SQLite3MC.PCLRaw.bundle`, `SQLite3MC.PCLRaw.lib`, `SQLite3MC.PCLRaw.provider` and `SQLitePCLRaw.core` (DEC-14). A structure test reads the full package list, including indirect packages, and fails the build if any other appears.
- `SQLite3MC` uses its own format (sqleet) unless told otherwise. `DbConnectionFactory` is the only place that opens a connection. It always sends `PRAGMA cipher = 'sqlcipher'` and `PRAGMA legacy = 4` before the key (SCHEMA.md, section 3).
- The .NET parts can take security updates within 10.0.x. Everything else stays fixed until a ticket tests a new version.

## 3. Structure (DEC-10)

```
Desktop (WPF)  -->  Application  -->  Domain
                        ^
        Data -----------+
        Printing -------+
```

| Project | Holds | May refer to |
|---|---|---|
| Domain | Fee math, fines, results, payroll, rounding | Nothing |
| Application | Actions, permission checks, interfaces | Domain |
| Data | SQLite, upgrades, backup | Application, Domain |
| Printing | PDFs and receipt pictures | Application, Domain |
| Attendance.Contracts | `IAttendanceMachineAdapter` | Nothing |
| Attendance.T52 | T-52 reader over plain TCP (DEC-124) | Contracts |
| Attendance.Helper | Separate program for a later machine that needs a maker's file (unused now) | Contracts |
| Desktop | Screens, theme, start-up | Application. It meets Data, Printing and Attendance.T52 only in `App.xaml.cs`, where the parts are joined |

A test checks these rules on every build.

### Folders

```
SchoolManager/
  SchoolManager.sln
  Directory.Build.props           common settings: nullable on, warnings are errors
  Directory.Packages.props        every version
  global.json                     .NET SDK 10.0.x
  .github/workflows/ci.yml        automatic build and tests on Windows and Linux (DEC-15)
  schema/                         0001_initial.sql, the approved script. Do not edit
  docs/                           DECISIONS, REQUIREMENTS, ARCHITECTURE, SCHEMA, BUSINESS_RULES, UI_GUIDE, TASK_BOARD, TEST_PLAN
  src/
    SchoolManager.Domain/
      Money/        Money.cs  Rounding.cs  IndianFormat.cs  AmountInWords.cs
      Fees/         PaymentSplitter.cs  LargestRemainder.cs  LateFine.cs  Discounts.cs  FeeSchedule.cs
      Attendance/   PunchDay.cs  AttendancePercent.cs
      Exams/        ResultCalculator.cs  GradeScale.cs
      Payroll/      PayslipCalculator.cs
      Students/     NameMatcher.cs  TextCleaner.cs
      Time/         FinancialYear.cs  AcademicYear.cs
    SchoolManager.Application/
      Common/       Result.cs  AppError.cs  IClock.cs  IUnitOfWork.cs  CurrentUser.cs
      Security/     Permission.cs  RolePermissions.cs  LoginService.cs
      Fees/  Students/  DailyBook/  Attendance/  Exams/  Certificates/
      Transport/  Payroll/  Settings/  Backup/  Reports/
    SchoolManager.Data/
      Migrations/   0001_initial.sql ...
      Connection/   DbConnectionFactory.cs  MigrationRunner.cs  NumberSeries.cs
      Keys/         KeyStore.cs  RecoveryKey.cs
      Repositories/ one file for each area
      Backup/       BackupWriter.cs  BackupReader.cs
    SchoolManager.Printing/
      Common/       PrintTheme.cs  PrinterService.cs
      Receipts/     ReceiptA4.cs  ReceiptThermal.cs
      ReportCards/  Certificates/  Reports/  IdCards/  Payslips/
      Fonts/
    SchoolManager.Attendance.Contracts/
    SchoolManager.Attendance.T52/
    SchoolManager.Attendance.Helper/
    SchoolManager.Desktop/
      App.xaml  App.xaml.cs
      Theme/        Colors.Light.xaml  Colors.Dark.xaml  Type.xaml  Controls/
      Shell/        ShellWindow.xaml  Sidebar.xaml  TopBar.xaml  QuickSearch.xaml
      Common/       MoneyBox  StatusPill  Drawer  MessageBar  EmptyState  ApprovalBox
      Screens/      one folder for each UI-XX, with View.xaml and ViewModel.cs
      Fonts/
  tests/
    SchoolManager.Domain.Tests/
    SchoolManager.Application.Tests/
    SchoolManager.Data.Tests/
    SchoolManager.Printing.Tests/
    SchoolManager.Structure.Tests/
    SchoolManager.Desktop.Tests/
  tools/
    Stage0/                       the test app
    LicenceMaker/                 makes licence keys. Never shipped to schools
    TestSchool/                   makes a made-up school for testers. Never shipped to schools
  installer/
    SchoolManager.iss
```

"School Manager" is a working name.

## 4. How code is written

- **MVVM** (a pattern that keeps each screen's look apart from its logic): the View has no logic, and the ViewModel never touches the database.
- **One action, one class.** For example, `CollectFeeAction` has a request, a result and one `RunAsync` method. It checks permission first, then the rules, then saves. A file such as `UserActions.cs` may hold several of these classes, but there is no one class called `UserActions` (DEC-34).
- **Results, not exceptions,** for things that can be expected, such as a wrong amount. `Result<T>` holds a value or an `AppError` with a plain message.
- **Money is its own type.** `Money` wraps a `long` of paise. It has no conversion to or from `double`.
- **Time comes from `IClock`,** so tests can choose the date.
- **Slow work runs in the background** with a cancel option. Database and printing work never runs on the screen's thread.
- **The next version for several PCs:** screens call Application interfaces with plain request and result objects. Later, a small server on the main PC can run Application and Data, and other PCs can call it over the school network. No screen changes. The database file is never shared over a network folder (DEC-01).

### Errors and logs

| Kind | What the user sees | What is logged |
|---|---|---|
| Wrong input | A message beside the box | Nothing |
| Rule or permission refused | The reason in plain words | Information line |
| Something outside failed (printer, USB, machine) | What failed and what to do | Warning |
| Unexpected problem | UI-47 with an error number | Full error under the same number |

- Logs go to the `logs` folder, one file each day, kept 30 days, at most 10 MB each.
- Logs hold action names and row IDs only. They never hold names, phones, amounts, passwords, PINs, codes, keys or SQL values.
- A failed save is always undone completely.

## 5. Files on the PC

| Folder | What is in it |
|---|---|
| `C:\Program Files\SchoolManager` | The app. Never any data |
| `C:\ProgramData\SchoolManager\data` | `school.db`, and `practice.db` for Practice mode |
| `C:\ProgramData\SchoolManager\keys` | Protected copies of the data key |
| `C:\ProgramData\SchoolManager\backups` | Daily backups, unless another folder is chosen |
| `C:\ProgramData\SchoolManager\logs` | Logs |
| `C:\ProgramData\SchoolManager\pc.json` | This PC's printer and receipt layout |

- The installer makes `C:\ProgramData\SchoolManager` and its `data`, `keys`, `backups` and `logs` folders. It gives every Windows user on that PC permission to change files in all of them, `SchoolManager` itself included (Inno Setup `users-modify`), and new files inherit it (DEC-17). So every Windows user can also change `pc.json` (DEC-51).
- Make each temporary file in the same folder as the final file, then rename it. A file moved in from another folder keeps its old permissions, and another Windows user could be locked out.
- Only one copy of the app can run at a time. Starting it again shows the open window.
- The app refuses a data folder on a network drive or inside OneDrive, Google Drive or Dropbox.

## 6. Keeping data safe

### Power cuts
- **WAL mode** writes changes to a side file first. **Full syncing** makes Windows confirm that each save reached the disk.
- Every money action is one transaction, so a power cut leaves all of it or none of it.
- **On start, in this order (DEC-36):** check that no other copy of the app runs on this PC, undo any unfinished restore, open the data, then do a quick check of it. A full integrity check runs once a week in the background.
- **If the check fails:** the app does not open the data for editing. It offers to restore the latest good backup and keeps the damaged file.

### The data key (DEC-09)
1. Setup makes one random 256-bit **data key**. It locks the database.
2. Copies of that key are saved, each protected in a different way:

| Copy | Protected by | Used when |
|---|---|---|
| On the PC, one for each Windows user | Windows DPAPI, tied to that Windows login | Every normal start |
| In every backup, and on the PC (`password.json`) | The backup password | Restoring, or a new Windows user on this PC |
| In every backup and on the PC | The Recovery Key | The password is lost, or Windows was reinstalled |

- The password copies use PBKDF2-SHA256 with 600,000 rounds, then AES-256-GCM.
- The Recovery Key is 160 random bits, printed as 8 groups of 4 letters and numbers. It never uses O, I, L or U, and a typed O is read as 0. Spaces and every kind of dash are ignored.
- A new Windows user on the same PC enters the backup password or Recovery Key once. The same box opens if the saved key is damaged, or if the data cannot be unlocked. A restore is offered only as DEC-41 says.
- Changing the backup password affects new backups and the copy on the PC. Old backups still need the old password or the Recovery Key.
- **Limit to know about:** if Windows has no login password, a thief with the whole PC can start it and reach the key. The app's own login still blocks them, but a Windows password is needed for real protection. The Setup Wizard and the backup page show a reminder.

### Messages about the data file (DEC-16)
Use these exact words. The log holds the SQLite error number, never the key or a command.

| When | Message |
|---|---|
| The file is missing | "The data file was not found." |
| The folder is missing | "The data folder was not found." |
| The folder cannot be changed | "The data folder is read-only. Allow changes to it and try again." |
| Wrong key, or a plain SQLite file | "This data could not be unlocked." |
| Another program holds the data (errors 5 and 6) | "The data is busy. Please try again." |
| The file cannot be opened (error 14) | "The data file could not be opened. Close other programs that may be using it, then try again. If this keeps happening, ask your computer person to check that you are allowed to open it." |
| The disk cannot be read or written (error 10) | "The data could not be read or saved. Check that the disk is connected, then try again." |
| The disk is full (error 13) | "The disk is full, so this change was not saved. Free some space, then try again." |
| The data file is damaged (error 11, or error 26 after the file was already opened), or `school.db` is empty or has an impossible size | "The data file looks damaged. Please restore a backup. The damaged file will be kept." |
| A file the user picked is not ours, or is empty or has an impossible size | "This file is not a School Manager database." |
| The user's role does not allow an action | "You are not allowed to do this." |
| A setting is outside its range | "That value is not allowed." |
| `fees.start_date` is changed after a student has a fee | "The fees start date cannot be changed once a student has a fee." |

**Messages about backups and starting** (DEC-36, never show a file path):

| When | Message |
|---|---|
| A backup cannot be written | "The backup could not be saved. Check that the disk is connected, has free space and is not read-only, then try again." |
| A backup file cannot be read | "The backup file could not be read. Check that the disk is connected, then try again." |
| A backup is damaged | "This backup is damaged and cannot be used. Your current data has not changed." |
| A restore fails | "The backup could not be restored. Your current data has not changed." |
| At the start, a cut-off restore was undone | "The last restore did not finish, so your earlier data was put back. You can try the restore again." |
| A cut-off or failed restore cannot be undone, at the start or while the app is open. The app then closes, and saves nothing more (DEC-37) | "The last restore did not finish, and your earlier data could not be put back yet. Do not delete any files. Restart the PC and open School Manager again. If this keeps happening, ask for help." |
| Another Windows user has the app open | "School Manager is already open for another Windows user on this PC. Close it there first." |

**Messages about the protected key** (never show or log a file path):

| When | Message |
|---|---|
| The copy is missing | "The saved key was not found. Enter the backup password or Recovery Key." |
| The copy is damaged | "The saved key is damaged. Enter the backup password or Recovery Key." |
| Wrong password | "That password is not right." |
| Wrong Recovery Key | "That Recovery Key is not right." |
| Wrong answer in a box that takes either one | "That password or Recovery Key is not right." |
| A copy cannot be saved, for any reason | "The school's protected key could not be saved. Check that the disk is not full and that you are allowed to change the school's data folder, then try again." |

### Backups
A backup is one `.smbackup` file. It is a zip with:
- `school.db`, a clean copy made with `VACUUM INTO`, still locked with the data key
- `keys.json`, the two protected key copies, each kept as the exact text of its file (DEC-18)
- `about.json`, with the school name, date, app and database versions, and the SHA-256 fingerprint of `school.db`

**Making one:** write to a temporary name, open it, run a check, compare the fingerprint, then rename it. A half-written file is never listed as a backup.

| Kind | When |
|---|---|
| Daily | At 1:00 PM if the app is open. Otherwise at the next start or before closing |
| USB | When staff press the button. A reminder appears after 7 days |
| Before an update | Always |
| Before a restore | Always |

- Keep 14 daily and 12 monthly backups. USB copies are never deleted by the app.
- Before each backup, check for free space of twice the database size.
- If a backup fails, a red message stays on Home until one succeeds.

**Restoring:** choose the file, unlock it, check it, save the current data first, swap the files, upgrade the database if it is older, then restart the app. If any step fails, the current data stays in use. If it cannot be put back at once, the app closes and the next start puts it back (DEC-37).

## 7. Security

- Passwords and PINs: PBKDF2-SHA256, 600,000 rounds, a random 16-byte salt for each, compared in constant time.
- A PIN is short, so it only unlocks an already logged-in session, and only 5 tries are allowed.
- The Password reset code is stored only as a hash and works once.
- Licence keys are signed with an ECDSA P-256 private key that stays with the Product Owner. The app holds only the public key. DEC-35 says when and how the pair is made.
- Every database value is a parameter.
- Imported files are treated as unsafe: size limits, no macros run, and no formulas kept.
- The history (TBL-08) links each row to the one before it with a hash. A change or removal shows up in the check. This detects tampering, but a person with the data key and enough skill could rebuild the chain, so backups are the second proof.

## 8. Who can do what

V view, C create, E edit, X cancel, A approve, O export or print. A dash means no access. Admin runs the system but never approves or edits money (N-18). The Principal can do everything an Admin can, including users and backups, so a small school needs only one login.

| Area | Principal | Admin | Accountant | Admission Clerk | Receptionist | Teacher |
|---|---|---|---|---|---|---|
| Student details | V C E O | V C E O | V O | V C E O | V | V own classes |
| Student documents and photo | V C E | V C E | V | V C E | - | - |
| Mark a student as left | C E | C E | - | C | - | - |
| Fees owed and receipts | V O | - | V O | - | - | - |
| Collect a fee | C | - | C | - | - | - |
| Change one receipt's split | A | - | - | - | - | - |
| Cancel a receipt | X any day | - | X same day | - | - | - |
| Cheque cleared or bounced | E, and bounce after cleared | - | E | - | - | - |
| Refund | C A | - | - | - | - | - |
| Discounts and removed fines | C A | - | C up to the limit | - | - | - |
| Fee setup and auto-fill mode | V E | - | V | - | - | - |
| Daily book and expenses | V C X O | - | V C O, X same day | - | - | - |
| Count cash | C, reopen | - | C | - | - | - |
| Student attendance | V C E O | V C E O | - | - | V | V C, E 7 days, own classes |
| Staff attendance | V C E A | V C E | V C E | - | V C E | - |
| Machines and shifts | V E | V E | - | - | - | - |
| Exam setup | V E | V E | - | - | - | - |
| Marks and remarks | V C E O | V C E O | - | - | - | V C E own subjects |
| Medical, grace marks, final results, moving up | V A | V | - | - | - | - |
| Certificates and ID cards | V C X O | V C O | - | V C O | - | - |
| Transfer Certificate with unpaid fees | A | - | - | - | - | - |
| Transport | V C E | V C E | V | - | V | - |
| Staff details | V C E | V C E | V | - | - | - |
| Salaries, advances and payslips | V C E A O | - | V C E O | - | - | - |
| Users | V C E | V C E, except Principal and Admin | - | - | - | - |
| Settings | V E | V E items marked A | - | - | - | - |
| Backup | C O | C O | - | - | - | - |
| Restore, new Recovery Key | C | - | - | - | - | - |
| History | V O | V | - | - | - | - |
| Reset the principal's password | E | E | - | - | - | - |

- **Marks (DEC-122):** a teacher enters marks only for a section and subject with their own `section_teacher` row. Remarks and activity grades can be typed by any teacher listed for that section, with or without a subject, and by its class teacher.
- **Report cards (DEC-126):** viewing and printing need only V of the "Marks and remarks" row. A teacher sees only sections where they have a `section_teacher` row or are the class teacher.

- The table is code in `RolePermissions.cs`. Schools cannot edit it in the first version.
- Every action checks it. A test runs each action as each role and compares the result with this table.
- Teachers never get fee or salary data, not even hidden fields.
- An admin can reset a principal's password. A principal can reset another principal's, but never their own this way (DEC-33). The action checks whose password it is, because the table cannot.
- Each such reset is written to the history, and that principal is told at the next login.
- "Items marked A" limits both seeing and changing. An admin does not see the settings marked P.

## 9. Printing

- QuestPDF makes every page. The fonts are inside the app, and PC fonts are switched off, so output is the same on every PC.
- **A4:** save as PDF, or draw each page as a picture at 300 dpi and send it through the Windows print system.
- **80mm:** draw a 576-dot picture at 203 dpi, turn it into pure black and white, and send it through the printer's Windows driver.
- **Sending to an 80mm printer (TASK-021, DEC-23):** the caller says whether a job is A4 or 80mm. For 80mm, the driver's paper must be about 80 mm wide with at least 72 mm that can be printed. The picture starts at the left edge of that area and is drawn 72 mm wide. At 203 dpi, each dot of the picture is one dot of the printer, with no smoothing. The page is as long as the receipt if the driver allows it. If not, it continues on the next page, cut at a blank row.
- Printing starts only after the receipt is saved. A printing failure never affects the saved record.
- Checked on 24 December 2026 on Linux: joined Hindi letters came out correctly in the PDF and in the 80mm picture.

## 10. Attendance machines (DEC-06, DEC-124)

- File import is part of the main app and always works.
- All machines use one interface, `IAttendanceMachineAdapter` (in `SchoolManager.Attendance.Contracts`). A new machine is a new adapter. The attendance rules, the dashboard and payroll never change for it.
- The **Realtime T-52** adapter is built into the app (`SchoolManager.Attendance.T52`). It uses plain TCP and no file or DLL of the maker, so no separate helper program is needed for it (DEC-124). It only reads. Each wait has a time limit and every reply a size limit, and it runs on its own task, so a machine that does not answer cannot freeze the app.
- `SchoolManager.Attendance.Helper` is kept for a later machine whose maker gives only a DLL or a 32-bit file. The app would start it, send one request and read the reply as text. It would get only the machine's address, never the database or the data key.
- A reader returns only machine user IDs, times and flags. Fingerprint and face data are never read or stored.
- Reading and the two control actions (Fix Clock, Reset Admin) are separate code with separate permissions, and a control action never runs during a read.
- The machine has no login and no encryption: use it only on a trusted school network and never expose its port to the internet.

## 11. Installing and updating

- One `SchoolManagerSetup.exe`, made with Inno Setup. .NET is inside, so nothing is downloaded. A bare test was about 46 MB compressed, and the real one will be larger.
- It needs 64-bit Windows 10 version 22H2 or Windows 11, and Windows administrator approval.
- **Update:** run the newer setup file. The app closes, the program files are replaced, and at the first start the app makes a backup and upgrades the database.
- **Older version over newer data:** the app refuses to open it and says to update.
- **Uninstall:** the program is removed and the data is kept. Deleting data needs a tick box and then typing DELETE.
- Without a code-signing certificate, Windows may warn about an unknown publisher. This is a cost to decide before selling to schools.

**Problem report** (UI-46): a zip with app and Windows versions, memory, screen size, printer names, table row counts, backup history without folder names, and the last 7 days of logs. The user sees the list before saving.

## 12. Speed targets on a 4 GB PC

| Check | Target |
|---|---|
| Start to login | 5 seconds |
| Student search | 0.3 seconds |
| Save a fee and start printing | 2 seconds |
| Unpaid list for 5,000 students | 3 seconds, in the background |
| Memory in normal use | 350 MB |

## 13. Stage 0: prove it first

A small app in `tools/Stage0`, built before any feature.

| Check | Passes when |
|---|---|
| Runs on Windows 10 22H2 | It starts and closes cleanly 20 times |
| Locked database | It saves and reads, refuses a wrong key, and survives the app being killed during a save 50 times |
| Key protection | DPAPI works, and the Recovery Key opens a copy on another PC |
| Light and dark | The Collect Fee sample matches UI_GUIDE.md at 1366x768, and at 125% scaling |
| Hindi A4 | A receipt prints correctly on the HP LaserJet 1005 from the Windows 11 PC. This older printer relies on the PC to prepare each page, so its Windows driver is part of the test |
| Hindi 80mm | The black and white picture is correct, and prints at true size on A4 |
| Speed | On the Windows 11 PC, the targets in section 12 for student search, saving a fee (without printing), the unpaid list and memory are met. Memory is the highest in use while timing, not while filling the sample data. Start to login waits for the real login screen, in TASK-051 (DEC-25) |

**Test PCs**
- **Now:** the Product Owner's Windows 11 PC with 8 GB, and the HP LaserJet 1005. Check first that the printer works on that PC, because it is an old model.
- **Windows 10 22H2 (x64):** a UTM virtual machine (a pretend PC inside the Product Owner's Mac), set to 4 GB. It checks that things work. Its speed is not a valid result.
- **Real Windows 10 22H2 PC (DEC-27):** Intel i5-2500, 7.5 GB, 1366x768, with the HP LaserJet M1005 Class Driver. It gave the accepted Stage 0 results and the first real speed numbers.
- **Real speed on an old 4 GB PC** stays unproven until one is available.
- **80mm printer:** a real test waits until one is bought. The first school to use thermal receipts needs this test passed.

If .NET 10 fails on Windows 10, stop and bring the result to the Product Owner. The fallback is .NET Framework 4.8.

## 14. Tests on every build

- Domain: every worked example in BUSINESS_RULES.md, plus 100,000 random payment splits.
- Data: the database script, every trigger, upgrades from older versions, backup and restore, and killing the app during a save.
- Printing: pages are compared with approved pictures at 200 dpi or more, including Hindi. The 80mm picture is compared dot for dot at its own 203 dpi. Changing any one digit of an amount must make the comparison fail (DEC-22, DEC-23).
- Structure: project rules in section 3, no hex colours outside the Desktop `Theme/` folder and the one file `src/SchoolManager.Printing/Common/PrintTheme.cs` (DEC-13), and no `double`, `float` or `decimal`, no fraction numbers such as 1.18, and no `Convert.ToDouble`, `ToSingle` or `ToDecimal` in any folder named `Money/`, `Fees/`, `Payroll/`, `DailyBook/` and `Transport/` (DEC-14). This is a text search, so the QA Tester still reads money code by eye.
- Screens: log in, collect a fee, cancel a receipt, mark attendance, back up and restore.

The coder's cloud computer can compile everything and run the Domain, Application, Data and Printing tests. Screen tests need Windows.
