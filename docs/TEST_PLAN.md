# Test Plan

**Status:** Approved on 24 December 2026 (DEC-12).
**Size:** 256 tests, linked to the tickets in TASK_BOARD.md.
**Who uses it:** the QA Tester, for every ticket. The Product Owner uses section 6.

## 1. How testing works

| Kind | How many | What it is | Where it runs |
|---|---|---|---|
| Auto | 62 | Checks one calculation or rule by itself | Anywhere, on every build |
| Data | 123 | Uses a real locked database, with saves, stops and restores | Anywhere, on every build |
| Print | 17 | Compares pages with approved pictures | Anywhere, on every build |
| Windows | 47 | Uses the real app on Windows | Windows 11 PC, and Windows 10 22H2 in UTM |
| Manual | 7 | Needs a person, a printer or a machine | By hand |

**Automatic checks on every build**
- GitHub runs these on Windows and Linux for every pull request (DEC-15). Both must be green before a PASS.
- All Auto, Data and Print tests.
- Structure rules: project references, forbidden packages, colours outside `Theme`, and decimal types in money code.
- 100,000 random payment splits for each mode.
- No compiler warnings.

**What the QA Tester does for each ticket**
1. Pull the latest `main`, and read the plan from `docs/` there. Read the ticket and its spec references. Test against them, not against the hand-over note.
2. Run the ticket's tests, then all older automatic tests.
3. Try to break it: empty, very long, Hindi, zero, negative, repeated clicks, wrong role, and stopping halfway.
4. Check that nothing outside the ticket changed.
5. Post one result as a comment on the pull request, with the exact commit (DEC-19):

| Result | Meaning |
|---|---|
| **PASS** | All tests pass, with no open P0, P1 or P2 bugs from this ticket |
| **FAIL** | A list of bugs, each with steps, expected result, actual result and level |
| **NOT TESTED** | What could not be tested, and why. Never written as a pass |

The QA Tester does not fix code. A bug fix always comes with a test that failed before the fix.

## 2. Bug levels

| Level | Meaning | Rule |
|---|---|---|
| P0 | Data lost, wrong money, or a security hole | Stop all other work |
| P1 | A main job does not work | Fix before the ticket passes |
| P2 | Something is wrong, but there is another way | Fix before the ticket passes, or the Product Owner agrees to wait |
| P3 | Small look or wording problem | Fix before the stage gate |

## 3. Zero-tolerance list

Any one of these blocks the release.

1. Saved data is lost or changed without being asked.
2. A receipt's lines do not add up to its total.
3. A student's balance is wrong, even by ₹1.
4. A receipt number is repeated, skipped or reused.
5. A power cut leaves half a payment.
6. Someone sees or does something their role does not allow. This includes teachers seeing fees or salaries, and an admin approving money.
7. A receipt, refund or history row is deleted or changed.
8. A backup that was reported as good does not open.
9. An update or uninstall removes school data.
10. A password, PIN, code, key or personal detail appears in a log, history row or problem report.
11. Fingerprint or face data is saved.
12. The app closes, freezes or shows technical text after bad input.
13. A printed page cuts off or breaks Hindi letters.
14. Practice data mixes with real data.
15. The app needs the internet for daily work.

## 4. Sample school

Made by code with a fixed seed, so it is the same every time. Every person is made up. It is also used for Practice mode.

**School:** Sunrise Public School (सनराइज पब्लिक स्कूल). School year 2026-27, starting in April. "Today" is 24 December 2026.
**Size:** Nursery to Class 12, 2 sections each (Class 2 has a third, C), 400 students, 30 staff. The **large set** has 5,000 students, 240,000 fee rows and 40,000 receipts, for speed tests.

**Fees used:** monthly, due on the 10th. Tuition, Transport, Computer. Exam in three terms, due in April, August and December. Mode A. Late fine ₹10 a day after 5 days, at most ₹200.

| Student | Why they are there |
|---|---|
| Asha Verma, 1042, Class 8 A | Owes Tuition 2,500, Transport 1,200, Exam 600, Computer 400 for December. The main example in RULE-22 |
| रोहन शर्मा (Rohan Sharma), 1107, Class 5 B | Hindi name, and odd amounts 1,500, 900, 333, 250 for rounding |
| Meera Nair, 1215, Class 2 C | No Transport. Owes 2,200, 500, 300 |
| Kabir Singh, 1163, Class 7 B | November and December unpaid, for the order of months |
| Aarav, Diya and Vihaan Gupta | Three siblings, for the 2nd and 3rd child discounts. Aarav leaves in January |
| Riya and Siya Das | Twins with the same birth date and phone, for suggesting brothers and sisters |
| Sana Ali, 1019 | Joined on 17 August |
| Dev Patel, 1230 | Left on 15 December with money unpaid |
| Imran Khan, 0988 | Cheque receipt that bounced after he paid the next month |
| Neha Rao | Cheque still pending |
| Arjun Mehta | Receipt cancelled the same day, and one cancelled by the principal |
| Pooja Iyer | Refund of ₹500 |
| Farhan Sheikh | Previous dues of ₹7,300 |
| Venkatanarasimharajuvaripeta Lakshminarayanan | Very long name |
| श्रीकृष्ण क्षत्रिय | Joined Hindi letters |
| O'Brien Fernandes, and a student named "=Test" | Special characters, in search and Excel |
| Leela Joshi | Born on 29 February 2016 |
| Ishaan Roy | Absent in one paper, and medical leave in the half-yearly |
| Tara Bose | Exactly 33% in one subject |
| Yash Jain, Class 12 | Passes out at the end of the year |
| Zoya Mirza | Full scholarship (100% discount) |

**Staff:** one normal, one always late, one with a double tap, one with a missing OUT punch, one on paid leave, one on unpaid leave, one who joined on the 16th, and one with a ₹5,000 advance.

### Worked example: daily book

| Entry on one day | Amount (₹) |
|---|---|
| Opening cash | 10,000 |
| Cash receipts | 4,000 and 2,000 |
| UPI receipt | 1,500 |
| Cheque received, still pending | 3,000 |
| Earlier cheque cleared today | 2,500 |
| Cash refund | 500 |
| Cash expense | 800 |
| UPI expense | 300 |
| Cash taken to the bank | 5,000 |
| Cash added to the box | 1,000 |

- **Expected cash:** 10,000 + 6,000 - 500 - 800 - 5,000 + 1,000 = **₹10,700**.
- UPI received is 1,500, cleared cheques 2,500, and pending cheques 3,000, each shown on its own.
- If ₹10,650 is counted, the gap is ₹50 short, and a note is required.

## 5. All tests

### Stage 0: Prove the technology

| Test | Ticket | Kind | What to do | Expected result |
|---|---|---|---|---|
| TEST-001 | TASK-001 | Auto | Read the full package list, including indirect packages | Only allowed SQLite parts are present |
| TEST-002 | TASK-001 | Auto | Check every project reference against the approved table | No extra references |
| TEST-003 | TASK-001 | Auto | Scan source for hex colours and decimal money types | None outside the allowed places |
| TEST-004 | TASK-002 | Data | Create, close and reopen a locked file with the right key | Data is read back, including Hindi |
| TEST-005 | TASK-002 | Data | Open with a wrong key, and with a plain SQLite file | Both are refused with "This data could not be unlocked." |
| TEST-006 | TASK-002 | Data | Open a file made by this app with the SQLCipher 4 command-line program. It runs on Linux, and may be skipped on Windows only | It opens and shows the rows |
| TEST-007 | TASK-002 | Data | Read the PRAGMA values on every new connection | cipher sqlcipher, legacy 4, foreign keys 1, wal, synchronous 2 |
| TEST-008 | TASK-003 | Auto | Wrap and unwrap with the password and with the Recovery Key | The same 32 bytes come back |
| TEST-009 | TASK-003 | Auto | Type the Recovery Key in small letters, with O for 0 and without dashes | It is accepted |
| TEST-010 | TASK-003 | Auto | Change one byte of the stored copy | It is refused, and no key is returned |
| TEST-011 | TASK-003 | Windows | Open as a second Windows user | It asks for the password or Recovery Key |
| TEST-198 | TASK-003 | Data | Run the QA Tester's checks for BUG-014 to BUG-016 (`KeyQaTests.cs`) | A changed letter is refused, a failed save gives the plain message with no path, and long dashes are accepted |
| TEST-012 | TASK-004 | Auto | Work out the contrast of every pair in UI_GUIDE.md section 3 from the XAML files | At least 4.5 for text and 3 for borders |
| TEST-013 | TASK-004 | Auto | Compare the names in the two colour files | They are the same |
| TEST-014 | TASK-004 | Windows | Take pictures at 1366x768 in Light and Dark, at 100% and 125%. GitHub does this for TASK-004, and a person repeats it for TASK-008 (DEC-20) | Nothing is cut off and Hindi marks are whole |
| TEST-015 | TASK-005 | Print | Compare the made page with the approved picture at 200 dpi, then change one digit of an amount | They match, and the changed page does not |
| TEST-016 | TASK-005 | Print | Read the text back from the PDF with the test's own reader. Browsers may miss some joined Hindi words, which is accepted (DEC-22) | The Hindi words are found |
| TEST-018 | TASK-006 | Print | Count the colours and the width of the picture, and compare it with the approved picture at its own 203 dpi. Then change one digit of an amount | 2 colours and 576 dots. The picture matches, and the changed digit makes the comparison fail |
| TEST-019 | TASK-006 | Print | Draw the longest sample Hindi name and 40 lines | Nothing is cut off |
| TEST-021 | TASK-007 | Data | Kill the program during saves, 50 times | Every receipt is whole or absent, and numbers have no gaps |
| TEST-024 | TASK-008 | Windows | Run every check on Windows 10 22H2 x64 in UTM | All working checks pass. Speed is marked "does not count" |
| TEST-022 | TASK-008 | Windows | Run the speed check on the Windows 11 PC | Every target that Stage 0 can measure is met (ARCHITECTURE.md section 13), and the numbers are recorded |
| TEST-017 | TASK-008 | Windows | Print on the HP LaserJet 1005 from the Windows 11 PC | The page is complete, at true size, with correct Hindi |

### Stage 1: Setup, students, fees and daily book

| Test | Ticket | Kind | What to do | Expected result |
|---|---|---|---|---|
| TEST-027 | TASK-009 | Auto | Round 125.49, 125.50 and 125.51 rupees | 125, 126, 126 |
| TEST-028 | TASK-009 | Auto | Show 216400 and 12500000 rupees as digits and words | ₹2,16,400 and ₹1,25,00,000, with Lakh and Crore |
| TEST-029 | TASK-009 | Auto | Find the financial year for 31 Mar 2027 and 1 Apr 2027 | 2026-27 and 2027-28 |
| TEST-030 | TASK-010 | Data | Create a new database and count its parts | 73, 2, 94 and 35 |
| TEST-031 | TASK-010 | Data | Try each forbidden change from SCHEMA.md section 10 | All are refused |
| TEST-032 | TASK-010 | Data | Make a second test script fail halfway | The database stays on version 1 and still opens |
| TEST-033 | TASK-011 | Data | Save 200 documents from 8 threads, making some fail | Numbers are unique and have no gaps |
| TEST-034 | TASK-011 | Data | Change one history row directly in the file | The history check names the first bad row |
| TEST-035 | TASK-011 | Auto | Compare every role and permission with ARCHITECTURE.md section 8 | They match |
| TEST-036 | TASK-011 | Auto | Check the Admin against every money action | All refused |
| TEST-206 | TASK-011 | Auto | Clean a name with U+200B and U+FEFF inside, a Hindi name with U+200D and U+200C, "Asha\uD83D" and "\uDE00x" | The first matches the plain name, the Hindi name is unchanged, and the last two give "Asha" and "x" with no error |
| TEST-193 | TASK-011 | Data | Make the first creation fail, once with no file there and once with an empty file already there | The new file is removed, and the older file stays |
| TEST-204 | TASK-011 | Data | Open data files of 1, 2 and 15 bytes, as `school.db` and as a file the user picked, with `Open` and `OpenOrCreate` | Each gives its plain message from ARCHITECTURE.md section 6, and the file is unchanged |
| TEST-194 | TASK-011 | Data | Cause SQLite errors 14 and 10 | Each gives its exact message, and no raw error escapes |
| TEST-195 | TASK-011 | Data | Fill the disk limit during a save | The exact message appears, nothing from that save remains, and older rows are unchanged |
| TEST-196 | TASK-011 | Data | Damage a page inside the file, and cut the file short | The damaged message appears, and the file is not changed or deleted |
| TEST-037 | TASK-012 | Data | Back up, change data, restore, compare every table | Same as at backup time |
| TEST-038 | TASK-012 | Data | Damage one byte in the middle of a backup | Refused, and current data is unchanged |
| TEST-039 | TASK-012 | Data | Stop the restore at each step | Current data still opens |
| TEST-040 | TASK-012 | Data | Restore with the password, and with the Recovery Key | Both work |
| TEST-207 | TASK-012 | Data | With a made-up second script, rebuild `fee_head` and `charge` in a filled database. Then do it again with a broken link, and with an error halfway | The first keeps every row, index, view, trigger and link. The other two change nothing. Links are on again after all three |
| TEST-199 | TASK-012 | Data | Open the fixed sample key copies in `Samples/Keys/v1/` with their made-up password and Recovery Key, and read the Windows copy with the test protector | All three give the expected made-up key, on every build |
| TEST-209 | TASK-012 | Auto | Give the permission test a class `UserActions`, a static class `UserActions`, and a class `CollectFee` with a `RunAsync` method, all with no permission | All three are found |
| TEST-210 | TASK-012 | Auto | Compare every setting and who may change it with BUSINESS_RULES.md section 12. Then try 0 backups to keep, and 10050 paise in each of the four `fees.` amounts | All match, and each wrong value is refused |
| TEST-211 | TASK-012 | Data | Save history values named `WrappedKey`, `KeyHex`, `NewCode`, `OneTimeCode` and `passcode`, and the four safe names in RULE-42 | Only the four safe names are kept |
| TEST-041 | TASK-013 | Auto | Move a test clock through 40 days | The right 14 daily and monthly files remain |
| TEST-042 | TASK-013 | Auto | Start with a clock earlier than the last receipt | The warning appears and fee collection waits |
| TEST-215 | TASK-013 | Data | Stop a restore after each step from the start of the swap, then run `StartupCheck` twice. Do it again with a file that cannot be moved, and with another copy running | The old data is whole and opens, and the message shows once. If the move fails, the data is not opened. With another copy running, no file changes |
| TEST-043 | TASK-014 | Windows | Compare Gallery pictures in Light and Dark with the approved ones in `docs/approved/task-014/` | They match |
| TEST-044 | TASK-014 | Auto | Type and paste many amounts into MoneyBox | Only allowed amounts are accepted |
| TEST-205 | TASK-014 | Auto | Read 4,000, 2,16,400, 216,400 and 92233720368547758, then 4,50, 4000,50, 40,00, 4,,000 and 92233720368547759 | The first four are accepted, and the rest are refused with the plain message |
| TEST-045 | TASK-015 | Windows | Open each state of ListPage | The words match UI_GUIDE.md section 7 |
| TEST-046 | TASK-015 | Auto | Approve with a clerk, an admin and a principal | Only the principal is accepted for money |
| TEST-047 | TASK-016 | Windows | Open the window as each role | Only allowed menu items appear |
| TEST-223 | TASK-016 | Data | Start with the data file missing, then damaged, then held by another program, then on a read-only folder | The first two each have their own result. The last two give the other one, with the right message |
| TEST-220 | TASK-016 | Windows | Without a mouse, Tab to a table's headings, sort by a middle one, and sort it again. Then change page with unsaved work in a drawer | The list sorts both ways and the arrow shows. The app asks before leaving, and staying keeps the typed text |
| TEST-200 | TASK-016 | Windows | At 1093x566 and 1080x560 (and, since DEC-151, at the widths 960, 768, 683, 640, 546 and 540), press the menu button, then close the menu in each of the four ways | The menu lies over the page, the page keeps its width, no text is cut, and focus returns to the button |
| TEST-048 | TASK-016 | Windows | Force an error in a page | UI-47 appears and the app keeps running |
| TEST-049 | TASK-017 | Auto | Enter 5 wrong PINs, then 5 wrong passwords | The PIN stops working, then the wait starts and doubles |
| TEST-226 | TASK-017 | Data | Take away the right to read the `data` folder, then the whole `SchoolManager` folder, and start | Both give `DataProblem` with the right message, and no file changes |
| TEST-227 | TASK-017 | Data | Run `TestSchool` on an empty folder, then again, then beside a lone key file | The first makes a school whose users can log in. The other two refuse and change nothing |
| TEST-225 | TASK-017 | Windows | Start the app with `--role Principal`, then with `--fail-page Students` | Both times only the login shows, as on any start |
| TEST-224 | TASK-017 | Data | Open the box with a missing key copy, with the key copy of another school, with byte 3,000 of `school.db` changed, and with both shared key copies damaged. Try a wrong and a right answer in each | A wrong answer never leads to a restore while a shared copy can be read. The first two open the data and save a new copy. The last two report that a restore may be offered, and `school.db` is unchanged |
| TEST-229 | TASK-017 | Data | Reset a principal's password, and use the new one in the approval box. Then log in, choose an own password, and approve again | The first is refused with the message in DEC-46 and does not count as a wrong try. The second works |
| TEST-218 | TASK-017 | Data | Enter 5 wrong passwords for a principal, some in the approval box and some at login | The same wait starts in both places. An approval with the right password during the wait is refused |
| TEST-050 | TASK-017 | Data | Use a reset code twice | The second try is refused |
| TEST-051 | TASK-017 | Windows | Leave the app for the lock time while a form is open | It locks, and the form is still there after unlocking |
| TEST-052 | TASK-018 | Auto | Do each user action as every role | Matches ARCHITECTURE.md section 8 |
| TEST-053 | TASK-018 | Data | Switch off the last active principal | Refused with a plain message |
| TEST-238 | TASK-018 | Data | Switch a clerk off and on again as an admin, then try to switch on a principal as an admin, and do it as another principal | The clerk has a new password that must be changed, the old one fails, and the history shows both steps. The principal is refused. When one principal switches another one on, that principal is told at the next login |
| TEST-054 | TASK-019, TASK-080 | Auto | Check a good key, a changed key and another school's key. For TASK-080, make the same key on the command line and with the window's code, and try an empty key file, a file that already exists and a Hindi school name | Only the good one is accepted. Both ways give the same key, and nothing is overwritten |
| TEST-055 | TASK-019 | Auto | Change the school name after unlocking | The app warns before saving |
| TEST-056 | TASK-020 | Data | Set up Nursery to Class 12 with streams | Saved, and shown in the right order |
| TEST-057 | TASK-021 | Auto | Change every setting as every role, with good and bad values | Only allowed changes are saved |
| TEST-058 | TASK-021 | Data | Add a holiday that covers marked days | The app asks first and keeps the marks |
| TEST-202 | TASK-021 | Print | Send a short and a very long 80mm picture to a stand-in 80mm printer, then to one set to A4, then print an A4 page | The picture goes out 72 mm wide with no dot lost and no grey, the A4 printer is refused with a plain message, and the A4 page is unchanged |
| TEST-230 | TASK-021 | Data | Make a report from clean logs with a printer called `Brother_HL_L2321D_series_USB_Printer`, a student address of only `12`, and a user called `Staff`. Then put one private detail of each kind in a log, and phone numbers written with dots, slashes, spaced dashes and Hindi digits | The first gives a report, with "name left out" for that printer. Each of the others stops the report |
| TEST-231 | TASK-021 | Data | Read the classes and the subjects twice, save a change from the first copy, then save another change to the same row from the second | The second save is refused with "Someone else changed this. Reload and try again." and saves nothing |
| TEST-228 | TASK-021 | Data | Rename and remove sections and subjects that are unused, in use, used only in a closed year, linked to a teacher, or whose only student has left. Then add a hidden subject again, first as the other kind and then as the same kind | Only what DEC-45 allows happens, old results keep their subject, the other kind is refused with the message in DEC-51, the hidden subject comes back as the same kind, and each change has a history row |
| TEST-059 | TASK-022 | Auto | Make monthly due dates on day 31 for a full year | Every month has one correct date, including February |
| TEST-060 | TASK-022 | Data | Copy last year's amounts, then change one class | Only that class changes |
| TEST-234 | TASK-022 | Data | With a fee already made from a plan, try to change how often it is charged, who pays it, and to empty it. Then raise the amount, and move the due day to one that has passed this month | The first three are refused. Only due dates after today change, and none moves to today or earlier |
| TEST-235 | TASK-022 | Auto | Make 2, 3 and 4 terms and a once-only fee, for school years starting in April and in January | Terms are equal, start in the first month of the year, and are due in their first month. The once-only fee is due in the first month |
| TEST-061 | TASK-023 | Windows | Complete the wizard with only the defaults | The school, classes and fee amounts are saved, and Home opens |
| TEST-062 | TASK-023 | Data | Stop the app after each step and start again | It continues at the right step |
| TEST-063 | TASK-023 | Windows | Look at step 5 | The Recovery Key warning and the Windows password reminder are shown |
| TEST-250 | TASK-023 | Data | Stop setup after step 4 and press Start setup again. Do the same after step 5, and with only password.json left on the PC | Setup starts at step 1 with nothing left of the old data. In the other two cases it is not offered, the action refuses, and no file changes |
| TEST-212 | TASK-023 | Auto | Check the Product Owner's test licence key with the app's real public key, for "School Manager Test School" and for another name | Only the right name is accepted |
| TEST-213 | TASK-023 | Data | With no licence key, do every action built so far as the Principal | Only the ones RULE-16 allows work. The others give the exact message and save nothing |
| TEST-064 | TASK-024 | Data | Admit a child with the same parent's phone and first name as another. Then admit twins with the same phone and birth date, but different first names | The first gives a warning, and saving is still allowed. The twins give no duplicate warning, but are suggested as brother and sister |
| TEST-065 | TASK-024 | Data | Use the same SRN/APAAR ID twice | Refused with a plain message |
| TEST-066 | TASK-024 | Auto | Compare Hindi names typed in two Unicode forms | They match |
| TEST-067 | TASK-025 | Data | Join in August with "from joining month", then "full year" | 8 months and 12 months of fees for an April school |
| TEST-068 | TASK-025 | Data | Raise tuition in October | Billed months stay the same, and later months change |
| TEST-208 | TASK-025 | Data | Fees start in December in an April school. Create fees for an old student with previous dues, and for one who joins on 15 January and pays the full year. Then share a payment with `PaymentSplitter` | The old student has previous dues of 30 November and fees from December only. The new one has all 12 months, with none due before 15 January. Previous dues are paid first, with no error |
| TEST-069 | TASK-025 | Data | Leave on 15 December | Fees due after that date are cancelled, and earlier dues stay |
| TEST-236 | TASK-025 | Data | In October, add a new monthly fee to a class where one student has fees and another has none yet | The first gets it only for due dates after today. The second gets everything in RULE-24 |
| TEST-237 | TASK-025 | Data | With 3 terms from April and "from joining month", join on 15 May, then another student on 15 September | The first pays all 3 terms, the first one due 15 May. The second pays the August and December terms in full, the August one due 15 September, and no April term |
| TEST-239 | TASK-025 | Data | A student who joined in October has a billed fee. Correct the admission date to September, then to November. Then change the class of another student who has a billed fee | September is made, due on the day of the correction, and nothing billed is removed by the later date. The new class gets only fees due after today, and no month is charged twice |
| TEST-240 | TASK-025 | Data | Correct a joining day that is still to come to an earlier one, as in BUG-149. Correct an old student to a new admission. Opt a student out of a monthly fee in October, and undo it in October, then for another student in December | No fee is lost, and a second run changes nothing. The new admission fee is due today. The first student gets October back, due today. The second pays from December only |
| TEST-070 | TASK-026 | Auto | Fee 1,000 with 10% sibling and 20% manual | 720 |
| TEST-071 | TASK-026 | Data | Give discounts up to the limit, then ₹1 more | The last one needs the principal |
| TEST-072 | TASK-026 | Data | The older child leaves, with each setting | Kept to year end, or stopped from next month |
| TEST-242 | TASK-026 | Data | Give a discount over a fully paid month, a billed unpaid month and later months. End it as an accountant. Do the same for another student and cancel it, as an accountant and then as the principal | Ending changes only the unbilled months. The accountant cannot cancel. The principal's cancel also changes the unpaid month, but not the paid one. The limit is free again for what was taken off |
| TEST-073 | TASK-027 | Auto | Due 10 Dec, 5 days of grace, ₹10 a day, maximum ₹200, on 15, 16, 24 Dec and 28 Feb | 0, 10, 90, 200 |
| TEST-074 | TASK-027 | Data | Pay the regular fees but not the fine, then wait 10 days | The fine does not grow |
| TEST-075 | TASK-028 | Auto | Run the four worked examples in Modes A, B and C | The exact numbers in RULE-22 |
| TEST-076 | TASK-028 | Auto | Run 100,000 random cases for each mode | Always exact, and never above what is owed |
| TEST-077 | TASK-028 | Auto | Student without Transport in Mode C | Transport's share moves to the other heads |
| TEST-078 | TASK-028 | Auto | Two months due with part payment | The older month and its fine are cleared first |
| TEST-079 | TASK-028 | Auto | Override that skips a month, fills the fine early, or goes above a head | All refused |
| TEST-080 | TASK-029 | Windows | Enter percentages that total 95 | Save is off and the message shows 95% |
| TEST-081 | TASK-029 | Auto | Change the mode as every role | Only the principal succeeds |
| TEST-222 | TASK-030 | Data | Save a record dated one year ahead, set the clock back and collect a fee. Then confirm the date as an accountant, and as the principal. Collect again, then set the clock back one more day | Refused, refused, and confirmed with a history row. The next payment is saved. The last change of the clock is noticed again |
| TEST-241 | TASK-030 | Data | With a daily fine, pay only the fees of a late due date and not its fine. Then change the fine settings, and look again a month later | The fine of the payment day is still owed, and has not changed. A date paid on time gets no fine |
| TEST-246 | TASK-030 | Data | Fees are due on 10 December, with ₹10 a day after 5 days. Save a receipt for tuition on 24 December, then one for transport dated 20 December. Change the fine settings, then turn fines off | The fine is ₹90 each time |
| TEST-244 | TASK-030 | Data | Save with an earlier date as an accountant, as the principal without a reason, and with one. Try tomorrow's date. Pay a fee with GST in three parts. Send a used request id with another amount | Refused, refused, and saved with the reason in the history. Tomorrow is refused. The GST of the lines adds up to the fee's GST. The changed request is refused |
| TEST-082 | TASK-030 | Data | Send the same request twice | One receipt, and the same number comes back |
| TEST-083 | TASK-030 | Data | Stop at each step of the save | Nothing is half saved and no number is lost |
| TEST-084 | TASK-030 | Data | Change the fees after the preview, then save | Refused with "This student's fees have changed" |
| TEST-085 | TASK-030 | Data | Pay on 31 Mar and 1 Apr | 2026-27 and 2027-28, and the second starts at 0001 |
| TEST-086 | TASK-031 | Print | Compare 8 sample receipts with approved pictures | They match |
| TEST-201 | TASK-031 | Print | Print 12 lines with two names long enough to wrap, then a receipt too long for one page | Each copy starts on its own page, and the total, balance and signature stay together |
| TEST-087 | TASK-031 | Print | Print a receipt for school year 2026-27 dated 5 April 2027 | Both years are shown |
| TEST-088 | TASK-031 | Print | Print amounts of ₹2,16,400 | "Rupees Two Lakh Sixteen Thousand Four Hundred Only" |
| TEST-089 | TASK-032 | Windows | Collect ₹4,000 with the keyboard only | One receipt is saved and printed |
| TEST-090 | TASK-032 | Windows | Enter ₹9,000 when ₹4,800 is due | Save is off and the message matches UI-14 |
| TEST-091 | TASK-032 | Windows | Turn the printer off and save | The receipt is saved, and Print again is shown |
| TEST-092 | TASK-032 | Windows | Tick a future month with too little money | The message from UI-14 is shown |
| TEST-093 | TASK-033 | Data | Send an override as accountant and as admin | Both refused |
| TEST-094 | TASK-033 | Windows | Move ₹500 between heads with a reason | Saved, and the receipt shows the changed lines |
| TEST-095 | TASK-033 | Windows | Leave the reason empty | Save stays off |
| TEST-096 | TASK-034 | Data | Cancel as accountant today and tomorrow | Allowed, then refused |
| TEST-097 | TASK-034 | Data | Cancel a receipt that paid 3 fees | Exactly those 3 are unpaid again |
| TEST-098 | TASK-034 | Data | Cancel a refunded receipt | Refused |
| TEST-255 | TASK-035 | Data | A student pays April to June and leaves on 20 April. Cancel the receipt. Do the same with a cheque that bounces, with a bounce charge. Then take the student back | April is owed, and the bounce charge too. May and June are cancelled as "Left school". After the return, May and June are owed again |
| TEST-099 | TASK-035 | Data | Bounce a cheque that paid 2 months | The same lines are unpaid, with their old due dates |
| TEST-100 | TASK-035 | Data | Bounce a cleared cheque as accountant, then as principal | Refused, then allowed with a reason |
| TEST-251 | TASK-036 | Data | Pay part of a fee that has GST, refund part of that payment, then pay the rest | The GST of the lines that still count, less the refunded part, adds up to the fee's GST |
| TEST-101 | TASK-036 | Data | Refund ₹500 as "Fee cancelled", then as "Due again" | The balance is 0, then ₹500 |
| TEST-102 | TASK-036 | Data | Refund a pending cheque and more than was paid | Both refused |
| TEST-103 | TASK-036 | Auto | Refund as every role | Only the principal succeeds |
| TEST-104 | TASK-037 | Data | Compare the list total with each student's balance | Equal to the rupee |
| TEST-105 | TASK-037 | Auto | Export a name that starts with = | Excel shows it as text |
| TEST-106 | TASK-038 | Data | A day with every kind of entry, with a UPI receipt, a UPI expense and a bank refund. Then count ₹10,000 on 10 May and receive ₹500 cash on 12 May and ₹200 on 13 May with no count between (DEC-94) | Expected cash matches the hand-worked example in TEST_PLAN.md. UPI and bank each show received, paid out and net. Opening on 13 May is ₹10,500 and expected cash is ₹10,700 |
| TEST-107 | TASK-038 | Data | Cancel yesterday's cash receipt after closing | Today's book shows the reversal, and yesterday is unchanged |
| TEST-108 | TASK-039 | Data | Close with a ₹50 gap and no note, then with a note | Refused, then saved |
| TEST-109 | TASK-039 | Data | Add cash entries to a closed day. With today counted, cancel a cash receipt of today as the principal. Add a cash entry dated before the latest count (DEC-96) | All refused until the principal reopens the latest count |
| TEST-110 | TASK-040 | Auto | Ask for a profile as each role | Fee details are missing for roles without access |
| TEST-111 | TASK-040 | Data | Two people save the same student | The second sees "Someone else changed this" |
| TEST-243 | TASK-040 | Data | On 15 September correct an admission date to 1 June. Mark the student as left on 5 September, then take them back on 6 September. For another student, change the class after September was billed, and do the same. A third one really leaves on 5 September after the same correction | The first two owe exactly the same fees and amounts as before. The third still owes June to August, and nothing later |
| TEST-233 | TASK-041 | Data | Type a phone as `00` and 9 digits, and add a document whose file name has extra spaces and an invisible character | The phone is refused, and the file name is saved clean |
| TEST-112 | TASK-041 | Windows | Admit with only the required fields | Saved with the right fees |
| TEST-113 | TASK-041 | Windows | Admit a possible duplicate | The warning shows, and Continue anyway works |
| TEST-248 | TASK-042 | Data | Import three children with the same phone, with their group ticked. Import two others with the same phone and do not tick them | The oldest of the three pays the full fee, and the first fees of the other two have the discount for the 2nd and the 3rd child. The two others have none |
| TEST-249 | TASK-042 | Data | Link two saved students from the profile, one of whom already has a sister. Then remove one of them. Try both as an accountant and as a receptionist | All three are one group. Only unbilled fees change, both times. Each change is in the history. The accountant and the receptionist are refused |
| TEST-254 | TASK-042 | Auto | On the check page of an import with groups of 2, 6 and 7 students, press Tick all. Then tick the group of 7 by hand | The groups of 2 and 6 are ticked, and the message about large groups shows. The group of 7 can be ticked |
| TEST-252 | TASK-042 | Data | Save and import names in English with an accent, in Hindi, in Punjabi, in Urdu and with an emoji | The first two are saved. The others are refused with the message of DEC-77 |
| TEST-114 | TASK-042 | Data | Import 200 rows with 12 known mistakes | 188 ready, and the 12 have the right reasons |
| TEST-115 | TASK-042 | Data | Stop the app during the import | Nothing is imported |
| TEST-116 | TASK-042 | Data | Import the same file twice | Every row is reported as already present |
| TEST-117 | TASK-043 | Data | Search by English name, Hindi name, number and phone | The right student comes first |
| TEST-118 | TASK-043 | Auto | Search as teacher and receptionist | No receipts, and teachers see only their own students |
| TEST-119 | TASK-044 | Data | Compare each number with its list | They are the same |
| TEST-120 | TASK-044 | Windows | Log in as each role | The right home screen opens |
| TEST-245 | TASK-045 | Data | Export the Students list with a class filter as the principal and as an admission clerk. Then try as a receptionist and as a teacher | The first two get exactly the filtered rows, with no fee data for the clerk. The other two have no buttons, and the action refuses them |
| TEST-121 | TASK-045 | Data | Compare the daily collection report with the daily book | Equal to the rupee |
| TEST-122 | TASK-045 | Print | Make a 60-page list | Headings repeat, and no row is cut |
| TEST-256 | TASK-046 | Data | Save a receipt, a discount, a setting marked P, a setting marked A and a new student. Read the history as an admin and as the principal | The admin gets all five rows, but no values for the first three. The principal gets all values |
| TEST-123 | TASK-046 | Auto | Run every saving action once | Each adds one history row with the right user |
| TEST-124 | TASK-046 | Data | Remove a history row directly in the file | The check reports it |
| TEST-125 | TASK-047 | Windows | Copy to USB and pull it out halfway | A plain message, and no broken file is listed |
| TEST-219 | TASK-047 | Windows | Make a restore fail, and keep the old files from being put back. Then allow it and start the app again | The right message shows, and the app closes with nothing more saved. After the start, the earlier data is whole. By the Product Owner's choice of 30 Dec (DEC-148) the automatic part counts and no hand test is done; it was not seen on a real PC. |
| TEST-217 | TASK-047 | Windows | Before login, restore on a PC with no data, then on one with a damaged `school.db`. Then look for it on a PC with healthy data | Both work with the Recovery Key, and the damaged file is kept. With healthy data it is not offered |
| TEST-126 | TASK-047 | Windows | Restore a backup from the Windows 11 PC on the Windows 10 machine | It opens with the Recovery Key |
| TEST-127 | TASK-048 | Data | Work in practice, then compare the real file | The real file has not changed |
| TEST-128 | TASK-048 | Print | Print from Practice mode | PRACTICE is on every page |
| TEST-129 | TASK-049 | Data | Fill the sample school, force errors, make a report, and search it for every sample name and phone | None are found |
| TEST-130 | TASK-050 | Windows | Install version 1, add data, update to a test version 2 | All data is there, and a backup was made first (DEC-109). Also make a manual backup yourself before you start |
| TEST-131 | TASK-050 | Windows | Uninstall with the default answers, then install again | All data is still there |
| TEST-253 | TASK-050 | Data | Start a newer app on older data in a finished school, in a school that stopped after step 4 of setup, and in a finished school whose backup fails. Make the upgrade itself fail once in the first two | The first is backed up and upgraded, and the second is copied and upgraded. The third is not changed. After a failed upgrade, the old data is back and whole |
| TEST-197 | TASK-050 | Windows | Install as an administrator. Then sign in as a second, ordinary Windows user, enter the backup password, collect a fee, make a backup and change a printer setting that the first user saved. Sign back in as the first user | Both users can start, save, back up, change printer settings and write logs, and the second user is asked for the password only once |
| TEST-214 | TASK-051 | Manual | The Product Owner makes a licence key for their own school with their private key, and enters it in the installed app. Then they change one letter of the school name | The key unlocks the app. The app warns before the name is changed |
| TEST-132 | TASK-051 | Windows | Run the made-up month from start to finish | The daily books, reports and student balances all agree |
| TEST-133 | TASK-051 | Windows | Check every Stage 1 screen against UI_GUIDE.md section 12 | All 7 points pass on every screen |
| TEST-192 | TASK-051 | Windows | Open the window at 1366x768 with 125% scaling | It fits above the taskbar, with nothing cut off |
| TEST-216 | TASK-051 | Windows | With the app open, start it again as the same Windows user, then as another one. End the app in Task Manager and start it once more | The first comes to the front, the second shows the message and closes, and the last start works normally |
| TEST-221 | TASK-051 | Windows | Close the app when today's backup is due. Then do it again with the backup folder unplugged, or with a file named `backups` in its place (a renamed folder is simply made again) | The message shows, one backup is made and the app closes. The second time it still closes, and the next start shows the red message |
| TEST-232 | TASK-051 | Windows | With a made-up school, do the 8 steps for a real PC in the Handoff Report of PR 27: start and first login, start switches, a PC with no school, the idle lock, another user, the reset code with printing, another Windows user, and a search of the logs | Each step works as the report says, and no password, PIN or code is found |
| TEST-247 | TASK-051 | Windows | On a real PC with a made-up school, admit one student with a photo and a phone that another student has. Close the app, open it again and look at the profile | The duplicate or sister is shown, the fees shown before saving are the ones on the Fees tab, and the photo is there |
| TEST-020 | TASK-051 | Manual | Print the 80mm sample at true size on A4, and measure it with a ruler | 72 mm wide, and small Hindi text can be read |
| TEST-023 | TASK-051 | Manual | Force-stop the virtual machine 3 times during "Keep saving", writing down the last receipt number each time, then press "Check after restart" before "Keep saving" after each restart | Good data every time, with no half receipt and at least as many receipts as the number written down |
| TEST-025 | TASK-051 | Windows | Run every check on the Windows 11 PC | All checks pass, including the HP LaserJet 1005 |
| TEST-026 | TASK-051 | Windows | Open the key test made on one PC on the other, with the Recovery Key | It opens |
| TEST-203 | TASK-051 | Windows | On the Windows 11 PC, with the large set, time the real app from double-click to the login screen 5 times, then work in it for 15 minutes | The slowest start is 5 seconds or less, and memory stays at 350 MB or less |
| TEST-134 | TASK-051 | Manual | A person new to the app learns to collect a fee | Done within 15 minutes |

### Stage 2: Attendance, exams and certificates

| Test | Ticket | Kind | What to do | Expected result |
|---|---|---|---|---|
| TEST-135 | TASK-052 | Auto | Ask for a staff profile as each role. Also: the only principal who has not left cannot be marked left, switched off or unlinked, and a principal who has left but has a login does not count. An Admin can change the details of a staff member whose login is a principal's. The Principal can still correct the bank numbers of a staff member who has left | Bank details only for allowed roles, and the examples behave as written |
| TEST-136 | TASK-053 | Data | Ask for another class's students as a teacher, through every query | Nothing is returned |
| TEST-137 | TASK-053 | Data | Search all data sent to a teacher for fee and salary fields | None are found |
| TEST-138 | TASK-054 | Data | Edit day 0, 7 and 8 as teacher, then day 8 as principal | Yes, yes, no, yes with a reason |
| TEST-139 | TASK-054 | Auto | 18 Present, 2 Late, 2 Half day, 2 Absent, 1 Leave in 25 days | 84% |
| TEST-140 | TASK-054 | Windows | Mark 42 students with 3 absent, by keyboard | Done in under a minute |
| TEST-141 | TASK-055 | Print | Print a register for 60 students and 31 days | Headings repeat, and totals are right |
| TEST-142 | TASK-056 | Data | Change a shift from the 15th | Days before the 15th keep the old hours |
| TEST-143 | TASK-057 | Auto | Shift 8:00 to 14:00, 10 minutes of grace, punches at 8:10 and 14:00, then 8:11 and 14:00 | Present, then Late |
| TEST-144 | TASK-057 | Auto | Punches at 8:00, 8:01 and 14:00 with 2 double-tap minutes | IN 8:00 and OUT 14:00 |
| TEST-145 | TASK-057 | Auto | One punch at 8:00 | Missing OUT, sent for review |
| TEST-146 | TASK-057 | Data | Mark by hand, then import punches for that day. Also: mark Absent by hand and finalise the day, then add a holiday or paid leave for it; and finalise a day as HOLIDAY, then remove the holiday | The hand mark stays against punches. A final day does not change in either case (BUG-328) |
| TEST-147 | TASK-058 | Data | Finalise a day with a missing OUT | Refused, with the names listed |
| TEST-148 | TASK-058 | Auto | Change a final day as every role | Only the principal succeeds, with a reason |
| TEST-149 | TASK-059 | Data | Import a file twice | The second import adds 0 rows |
| TEST-150 | TASK-059 | Data | Import a file with a "Template" column | It is not read or saved |
| TEST-151 | TASK-059 | Data | Import unknown ID 27, then match it | Its days are worked out |
| TEST-152 | TASK-084 | Data | Import a file written by our own T-52 reader | Every row matches a hand count and no column matching is needed |
| TEST-153 | TASK-061 | Data | Try to finalise with shares of 90 | Refused with the message in UI-30 |
| TEST-154 | TASK-061 | Auto | Find the grade for 91, 90.99, 33 and 32.99 | A1, A2, D and E |
| TEST-155 | TASK-062 | Data | Enter 80.5 out of 80, 79.25 and a blank | Refused, saved, and shown as Not entered. A class teacher with no listed subject is refused marks and allowed remarks (DEC-122) |
| TEST-156 | TASK-062 | Data | Enter marks for another teacher's subject | Refused |
| TEST-157 | TASK-063 | Auto | 40% share at 60%, and 60% share at 70% | 66.00% |
| TEST-158 | TASK-063 | Auto | The same with the first exam medical | 70.00% |
| TEST-159 | TASK-063 | Auto | Every paper medical | No result, and the principal decides |
| TEST-160 | TASK-063 | Auto | 32.99% and 33% in one subject | Fail, then Pass |
| TEST-161 | TASK-064 | Data | Finalise with one missing mark | Refused, and the paper is named |
| TEST-162 | TASK-064 | Auto | Finalise as every role | Only the principal succeeds |
| TEST-163 | TASK-065 | Print | Compare cards for Marks, Grades and Both with approved pictures | They match |
| TEST-164 | TASK-065 | Print | Print a class of 60 | 60 pages in roll number order |
| TEST-165 | TASK-066 | Data | Move 5,000 students up | Every student has one new enrolment, or is marked as left or passed out |
| TEST-166 | TASK-066 | Data | Compare all old balances before and after | Equal to the rupee |
| TEST-167 | TASK-066 | Data | Stop during the last step | Nothing has changed |
| TEST-168 | TASK-067, TASK-081 | Data | Issue a TC with ₹2,300 unpaid as Admission Clerk, then as principal | Refused, then allowed with a reason. For TASK-081: a design change by anyone but the principal is refused, and a picture that is too big or not A4 is refused |
| TEST-169 | TASK-067, TASK-081 | Print | Compare the 3 certificates with approved pictures. For TASK-081: also the two other ready designs, and a sample letterhead with a short and a very long Hindi address | They match, nothing prints in the header or footer space, and a duplicate keeps its look |
| TEST-170 | TASK-068 | Print | Print 11 cards | 2 pages, with true size and nothing cut off |
| TEST-171 | TASK-069 | Data | Compare a class result sheet with its report cards | Equal |
| TEST-172 | TASK-070 | Windows | Update a filled Stage 1 school | All fees and receipts are the same, and new pages work |
| TEST-173 | TASK-070 | Windows | Run a made-up year: attendance, 3 exams, results, new year | Totals and results match the expected sheet |

### Stage 3: Transport, salaries and direct T-52 link

| Test | Ticket | Kind | What to do | Expected result |
|---|---|---|---|---|
| TEST-174 | TASK-071 | Data | Switch off a stop that has students | Refused, with the number of students |
| TEST-175 | TASK-072 | Data | Change a stop mid-month | This month keeps the old fee, and next month has the new one |
| TEST-176 | TASK-072 | Data | Assign 41 students to 40 seats | A warning shows, and saving is allowed |
| TEST-177 | TASK-073 | Auto | Open salary data as every role | Only the Principal and Accountant see it |
| TEST-178 | TASK-074 | Data | Advance ₹5,000 with ₹2,000 a month | Recoveries of 2,000, 2,000 and 1,000 |
| TEST-179 | TASK-075 | Auto | Basic ₹30,000 in a 30-day month with 1 Absent and 1 Half day | Basic paid is ₹28,500 |
| TEST-180 | TASK-075 | Auto | The same person, Late 5 times | No change in pay |
| TEST-181 | TASK-075 | Auto | Advance recovery larger than net pay | Net pay is 0, and the rest is carried forward |
| TEST-182 | TASK-076 | Data | Prepare as accountant, and finalise as accountant, admin and principal | Only the principal can finalise |
| TEST-183 | TASK-076 | Data | Finalise with 3 days not final. Also a person with no shift (days without a row are listed), and a person who joined on the 16th (days 1 to 15 are not listed) | Blocked, and the days are listed |
| TEST-184 | TASK-076 | Print | Compare a payslip with the approved picture | It matches |
| TEST-185 | TASK-077 | Auto | Run the pretend T-52: a good log, pieces of 1 byte, joined frames, a wrong checksum, a cut-off block, a wrong count, an empty log, a silent machine, a reply closed in the middle, a block that is late (no fallback) and one that never comes (fallback once) | The good log gives the punches. Every other case gives a plain message and saves nothing |
| TEST-186 | TASK-077 | Auto | List every request the reader can send | Only the read requests. No delete, clear, clock or settings request, and no address, database path or key in any message |
| TEST-187 | TASK-078, TASK-084 | Manual | Get punches from the real T-52, then import the file for the same week; read a large log; Fix Clock | 0 extra rows, the large log is read in full or not at all, and the next punch has the right time |
| TEST-188 | TASK-078 | Manual | Pull the network cable during the read | A plain message, and the app keeps working |
| TEST-189 | TASK-079 | Windows | Run a made-up year for the sample school, with fees, attendance, exams, transport and salaries | Every total matches the expected sheet |
| TEST-190 | TASK-079 | Windows | Repeat the speed checks on the Windows 11 PC, and on a real 4 GB PC if one is available | The targets are met, or the numbers are given to the Product Owner |
| TEST-191 | TASK-079 | Manual | Print a Hindi receipt on a real 80mm printer | Clear, complete and 72 mm wide |

## 6. Product Owner's checklist

Use Practice mode, unless a line says otherwise. Tick a line only if it worked without help.

### Stage 0 (TASK-008)
Accepted on 25 December 2026 from a real Windows 10 PC (DEC-27):
- [x] The test app opens on Windows 10 without installing anything.
- [x] Light and Dark both look right.
- [x] The Hindi A4 receipt from the HP LaserJet is clear and complete.

Still open. Finish these before the Stage 1 check (TASK-051):
- [x] The 80mm sample printed on A4 is 72 mm wide by ruler, and small Hindi is easy to read (TEST-020). (29 Dec, Windows 11, Product Owner's word: width measured, small Hindi readable.)
- [x] I force-stopped the virtual machine 3 times while it was saving, and the check passed each time (TEST-023). (30 Dec, Windows 11 virtual machine on the Mac: one mistyped number on the first run, then 3 of 3 good stops on a clean second run, DEC-144.)
- [x] The test app passes every check on the Windows 11 PC (TEST-025). (29 Dec, Windows 11: every check passed.)
- [x] The Recovery Key opens the test data on the other PC (TEST-026). (29 Dec: a copy made on the Windows 11 PC opened on the Windows 10 PC.)
- [ ] I sent back the report from each PC. Not ticked: the Product Owner has not said whether every PC's report was sent back. docs/stage0/README.md takes the place of those reports, so the Product Owner may close this line when they say so.

The virtual machine may be very slow. That is normal, and its speed does not count.

### Stage 1 (TASK-051)
- [x] I made a licence key for my school, and it unlocked the app. (30 Dec, Product Owner's word.)
- [ ] My private key file is on two USB sticks in two different places, and nowhere online. Not ticked: on 30 Dec the Product Owner made backups on two sticks, which is not the same as the private key.
- [x] I set up a new school in under 10 minutes. (31 Dec, the Product Owner's word: "I set it up under 10 mins".)
- [x] On a 1366x768 screen at 125% scaling, the whole window fits above the taskbar (TEST-192). (27 Dec, Windows 10, DEC-116.)
- [x] Starting the app twice shows the same window, and a second Windows user is told that it is already open (TEST-216). (27 Dec, Windows 10, DEC-116.)
- [x] Closing the app when a backup is due says "please wait", makes the backup, and closes (TEST-221). (Passed, DEC-143.)
- [ ] I printed the two codes and put them somewhere safe.
- [x] I admitted a student and saw the right fees. (30 Dec, Practice mode on the Windows 11 laptop, TEST-247: the sister was offered by the same phone, the 1,800 due now plus 4,650 later equalled the 6,450 on the admission form, the picture was still there after closing and opening the app. The same check showed a section saved wrongly through the mouse wheel; that was fixed in PR 218 and the admission is to be repeated, see the next line.)
- [x] On a build with PR 218, I admitted one student, chose a section, turned the mouse wheel and the trackpad over the list, and the profile showed the section I chose (QA's BUG-706). (31 Dec: done in Practice mode as principal on the setup file of run 52976993967. The trackpad no longer changes the section, and the profile shows the section chosen.)
- [x] I collected ₹4,000 from Asha Verma. The split was 2,500, 1,200, 300 and 0, and the receipt matched. (31 Dec, Practice mode as the accountant, photos: 4,000 cash against 4,790 due, Tuition 2,500, Transport 1,200, Exam 300, Computer 0, Late fine 0, "Balanced: 4,000 / 4,000", 790 still due; the saved receipt 2026-27/2635 showed the same split on one A4 page, school and parent copy, nothing cut off.)
- [x] I found a student by typing part of a Hindi name. (31 Dec: done in Practice mode, the Hindi name search works.)
- [x] As the accountant, I could not change the split. As the principal I could, with a reason. (31 Dec, Practice mode, photos: as the accountant the "Change split (principal only)" button showed a lock; as the principal, for a 5,000 cash payment of 8,190 due, November Tuition 1,100 and Transport 1,200 were editable, reason "test", "Balanced: 5,000 / 5,000"; receipt 2026-27/2636 matched on both copies, 3,190 still due.)
- [x] I cancelled a receipt, and the student owed the money again. (30 Dec, Practice mode, as the accountant: a 5,000 cash receipt was cancelled and 5,000 was unpaid again.)
- [x] I marked a cheque as bounced, and the right months became unpaid. (30 Dec, Practice mode: a cheque for 2,500 showed Bounced and 2,500 was unpaid again.)
- [x] I made a refund, and the voucher had its own number. (30 Dec, Practice mode, as the principal: 500 by cash, voucher R-0002.)
- [x] I counted the cash, and the app asked about a gap. (30 Dec, Product Owner's word.)
- [x] I pulled the plug (or ended the app in Task Manager) while saving. Nothing was half saved. (31 Dec: the Product Owner could not do this by hand, because the fee saves too fast to time. Instead, automatic tests (PR 263, Issue 260) make a Collect Fee save and a Cancel receipt save fail half way, six cases, and show nothing is left half saved. TEST-023 also stops the VM in the middle of a receipt.)
- [x] I made a backup, copied it to USB, and restored it on the other PC. (TEST-126 passed on 29 Dec: a backup made on the Windows 11 PC was restored on the Windows 10 PC with the Recovery Key.)
- [x] As the only principal, I added a user and made a backup without needing an Admin. (31 Dec, test school, as the principal, photos: a new user test2 (Receptionist) was saved and the list showed 6 of 6; Back up now made a backup at 9:48 PM which is in the list, and the top bar changed to 9:48 PM at once. No Admin was needed.)
- [x] As an Admin, I could not collect, cancel or approve any money. (31 Dec, Practice mode: the Admin's menu has no Fees page, the student side panel shows no fee amounts or buttons, and the full profile has no fee button. Approval of money was not tried by the Admin, because the screens that need it are not shown to an Admin.)
- [x] I installed a newer version, and all my data was still there. (30 Dec, Product Owner's word.)
- [x] A clerk who had never seen the app collected a fee within 15 minutes of starting. (TEST-134 passed on 29 Dec: a person who had never used the app collected a fee in 4 minutes 4 seconds, with no help.)
- [ ] On Windows, Hindi names show with every mark above and below the letters, on the lists, the profile and the receipt (TEST-133, point 5).
- [x] I signed in as each role (principal, accountant, admission clerk, receptionist) on a real PC, and each Home screen showed its own numbers, and each number opened the list it came from (TASK-044). (30 Dec, Practice mode, older build: the Product Owner tried mostly every option as different users and said it works. They did not list every role one by one.)
- [ ] The setup wizard screens and the photo screens (admission and profile) look right in Light and Dark (TEST-133). Not ticked: on 30 Dec the setup screens were seen in Light and Dark; the photo screens were not named.

### Stage 2 (TASK-070)
- [x] A teacher saw only their own classes, and no fees. (29 Dec, Practice mode on the Windows 11 laptop: a menu of Home, Students, Attendance and Exams only; one class card; the Students list and its search showed only that class.)
- [x] I marked a class in under a minute. (29 Dec, Practice mode, as the teacher: the green "Saved." bar and a footer "8 present, 4 absent, 1 half day" for 13 students; the exact time was not given and Late was not tried.)
- [x] I imported a punch file twice, and the second time added nothing. (30 Dec, Practice mode: "3 punches were added", then "0 new punches. 3 were imported before.")
- [x] A missing OUT punch was shown for review. (30 Dec, Practice mode: the staff member with one punch was listed under Needs review with "Missing OUT".)
- [x] I entered marks, finalised results, and printed a report card. (30 Dec, Practice mode, Nursery A, 13 students: marks, grades and results right; one-page report card saved as a PDF marked PRACTICE. Printing on real paper stays in TASK-079.)
- [x] A Transfer Certificate with unpaid fees needed the principal. (30 Dec, Practice mode: the clerk was blocked, the principal gave a reason and TC/0001 was issued; the PDF had DUPLICATE and PRACTICE.)
- [x] I started a new school year, and old unpaid fees were still there. (31 Dec, made-up Stage 2 school: 16 moved up, 2 stay, 0 passed out, 216 fees made, Class 5 A has 3 students, the two students who owed 9,000 each still owed 18,000 together, a backup was made first.)

### Stage 3 (TASK-079)
- [x] I gave a student a bus stop, and next month's fee was right. (30 Dec, Practice mode: the total went from 5,250 to 6,150 with the 10% sibling discount on Transport and to 6,250 after the tick was removed. The separate January line was not seen, because Collect Fee does not list it before it is due.)
- [x] I ran a month's salaries, and checked two payslips by hand. (31 Dec, made-up Stage 2 school: Staff A 22,000; Staff B 20,166 = Basic 18,333 + Allowance 1,833, each rounded to a rupee by RULE-13; the calculator showed 20,166.66, the same sum before rounding.)
- [ ] I read punches from the real T-52, or agreed in writing to release without it.
- [ ] I printed a receipt on a real 80mm printer, or agreed that it is marked "not yet tested".
- [ ] I used the app for a full day with the internet switched off.
