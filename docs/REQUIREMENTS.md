# Requirements Summary (Phase 1)

**Status:** APPROVED by the Product Owner on 24 December 2026, after Gemini Helium's review. The guardrails are in DECISIONS.md, RULE-16 to RULE-21
**Date:** 24 December 2026
**For coding:** take work only from TASK_BOARD.md.

**Source column:** Q = your answer. DEC and RULE = details in DECISIONS.md. Brief = your original brief. **Proposed** = the Senior Developer's suggestion, now approved with the rest.

## 1. Product and setup

| ID | Requirement | Source |
|---|---|---|
| REQ-01 | A native desktop app for 64-bit Windows 10 and 11. All daily work runs with no internet. | Brief |
| REQ-02 | Made for many schools. Each has its own separate copy and data, with its own name and logo. | Q-01 |
| REQ-03 | Stays fast with up to 5,000 students. | Q-02 |
| REQ-04 | Covers Nursery to Class 12, with streams and optional subjects. A school can hide classes it does not use. | Q-03 |
| REQ-05 | Uses rupees. Each school picks the month its school year starts. The April to March financial year is kept separate. | Q-04, DEC-05 |
| REQ-06 | Screens are in English. Names and printouts can also use Hindi, with the font included. | Q-05, DEC-03 |
| REQ-07 | Runs on one PC first. Several PCs can be supported later without a rebuild. | Q-06, DEC-01 |
| REQ-08 | Runs well on a PC with 4 GB memory, and every screen fits 1366x768. | Q-07, DEC-02 |
| REQ-09 | A one-time licence key unlocks each school's copy offline and never expires. | Q-49 |
| REQ-10 | The key is tied to the school's name, not to one PC, so replacing a broken PC does not lock the school out. | Proposed |
| REQ-11 | A first-run setup is finished in under 10 minutes, with sensible defaults already chosen. | Brief, RULE-12 |
| REQ-12 | Practice mode uses made-up students, is fully apart from real records, and is labelled PRACTICE. | Q-45 |

## 2. Logins, permissions and history

| ID | Requirement | Source |
|---|---|---|
| REQ-13 | Roles are Principal/Owner, Accountant/Fee Clerk, Admission Clerk, Receptionist and Class Teacher. | Brief |
| REQ-14 | Staff log in with a password and unlock with a PIN. Five wrong PIN tries require the full password. | Q-27, RULE-07 |
| REQ-15 | The screen locks after 10 minutes. The principal can change this. | Q-28 |
| REQ-16 | The principal turns teacher logins on or off. Teachers see only their own classes, never fees or salaries. | Q-29 |
| REQ-17 | A one-time recovery code or a second admin can reset the principal's password. | Q-30, RULE-08 |
| REQ-18 | Important changes are recorded with who, when, old value and new value. Nobody can edit this history. | Brief |

## 3. Students and admissions

| ID | Requirement | Source |
|---|---|---|
| REQ-19 | Student records hold personal and parent details, a photo, documents and sibling links. | Brief |
| REQ-20 | Staff admit students directly. Enquiries are not tracked in the first version. | Q-42 |
| REQ-21 | Existing students come in from a checked Excel sheet, or are typed in. | Q-43 |
| REQ-22 | If a new student looks like an existing one, staff are warned but can continue. | Proposed |
| REQ-23 | Students who leave are kept as past students, never deleted. | Brief |
| REQ-24 | Each student has an admission number that is never reused. | Brief |

## 4. Fees and receipts

| ID | Requirement | Source |
|---|---|---|
| REQ-25 | Each school sets its own fee types, how often each is charged, and a GST rate for each (0% to start). | Q-16, DEC-05 |
| REQ-26 | Part payments of any amount are allowed. The oldest dues are paid first. | Q-17, RULE-01 |
| REQ-27 | Chosen future months can be paid early. No loose advance money is held. | Q-18, RULE-01 |
| REQ-28 | Each school chooses no fine, a fixed fine or a daily fine, with days of grace and a maximum. | Q-19 |
| REQ-29 | Sibling discounts are automatic. Manual discounts can be a percentage or a rupee amount, with a reason. | Q-20, RULE-02 |
| REQ-30 | Each school chooses what happens to a sibling discount if the older child leaves mid-year. | Q-37, RULE-12 |
| REQ-31 | The accountant can give discounts and remove fines up to a limit. The principal sees totals for each staff member. | Q-21, RULE-03 |
| REQ-32 | The accountant can cancel a receipt on the same day. After that, only the principal can. It stays on record. | Q-22 |
| REQ-33 | Payments can be cash, UPI, cheque, card or bank transfer. Cheques are Pending, Cleared or Bounced. | Q-23, RULE-04 |
| REQ-34 | Receipt numbers restart every April, like 2026-27/0001, and are never reused. | Q-24, RULE-05 |
| REQ-35 | Refunds need the principal's approval, a reason and a numbered Refund Voucher. | Q-25, RULE-06 |
| REQ-36 | Each school chooses if mid-year joiners pay from the joining month or for the full year. | Q-26, RULE-12 |
| REQ-37 | Fees unpaid before the software started are one "previous dues" amount per student. | Q-44 |
| REQ-38 | Receipts print on A4 (school and parent copies on one page) or an 80mm thermal printer. | Q-08 |
| REQ-39 | All calculated amounts use one rounding rule: nearest whole rupee, with 50 paise rounding up. | RULE-13 |
| REQ-40 | Unpaid fee lists can become printed reminder slips or an Excel phone list. | RULE-15 |
| REQ-76 | The clerk types one total and the software shares it across the fee heads by the school's rule. Only the principal can change the split. | RULE-22 |

## 5. Daily cash and expenses

| ID | Requirement | Source |
|---|---|---|
| REQ-41 | A daily book shows money in and out and the expected cash. The accountant counts the cash and notes any gap. | Q-48 |
| REQ-42 | Pending cheques are shown separately from money received. | RULE-04 |
| REQ-43 | This is not full accounting. There are no ledgers or balance sheet. | Q-48 |

## 6. Attendance

| ID | Requirement | Source |
|---|---|---|
| REQ-44 | Student attendance is taken once a day: present, absent, late, half day or on leave. | Q-31 |
| REQ-45 | Teachers can correct 7 days back. After that, only the principal or an admin can, with a reason. | Q-32, RULE-09 |
| REQ-46 | Each school sets its weekly days off and holidays. | Brief |
| REQ-47 | The office can always mark staff attendance by hand. | Q-33 |
| REQ-48 | Staff punches can be imported from machine files, and the Realtime T-52 is read directly over the network (REQ-49, DEC-124). | DEC-06 |
| REQ-49 | The first version also links directly to the Realtime T-52 over the school network. A failure there cannot crash the app. | Q-38, DEC-06 |
| REQ-50 | No fingerprint or face data is ever stored. | DEC-06 |
| REQ-51 | Shift groups set working hours, late grace time and half-day limits. Missing OUT punches are flagged for review. | Q-39, DEC-06 |

## 7. Exams, results and certificates

| ID | Requirement | Source |
|---|---|---|
| REQ-52 | Each school sets its exams and the share each counts for. Shares must add up to 100%. | Q-35, RULE-10 |
| REQ-53 | Absent counts as 0. Approved medical leave is left out and rescaled, or re-tested. | RULE-10 |
| REQ-54 | Report cards show marks, grades or both, chosen for each class. | Q-34 |
| REQ-55 | Report cards can include remarks and grades for activities outside the main subjects. | Brief |
| REQ-56 | The software suggests who moves up. The principal decides, and unpaid fees move forward as arrears. | Q-36, RULE-11 |
| REQ-57 | Prints Transfer, bonafide and character certificates, and student ID cards. | Q-40 |
| REQ-58 | A Transfer Certificate with unpaid fees shows a warning. Only the principal can allow it. | RULE-14 |

## 8. Transport and salaries

| ID | Requirement | Source |
|---|---|---|
| REQ-59 | Bus routes, stops and assigned students are recorded, with bus fees linked to them. | Q-11 |
| REQ-60 | Staff records hold personal, job and salary details. | Brief |
| REQ-61 | Salaries use attendance, allowances, advances and deductions, with printed payslips. | Brief, Q-33 |
| REQ-62 | Deductions can be edited in Settings. The app does not promise to follow changes in PF, ESI or tax law. | DEC-05, Proposed |

## 9. Safety, backups and updates

| ID | Requirement | Source |
|---|---|---|
| REQ-63 | A power cut must not corrupt records or leave a payment half saved. | Brief |
| REQ-64 | A backup is made on the PC every day, and staff are reminded to copy it to USB. | Q-46 |
| REQ-65 | Backups are always locked with a password. A printed recovery code can also open them. | Q-47 |
| REQ-66 | Restoring a backup first saves a copy of the current data. | Brief |
| REQ-67 | Installation and updates use one setup file (.exe), by USB or download. | Proposed |
| REQ-68 | Updates never overwrite school data, and always make a backup first. | Brief |
| REQ-69 | Staff can save a problem report file for support. It has no passwords. | Brief |
| REQ-70 | Problem report files also leave out student and parent details. | Proposed |

## 10. Ease of use and reports

| ID | Requirement | Source |
|---|---|---|
| REQ-71 | A new user can learn the basics in under 15 minutes. | Brief |
| REQ-72 | Collecting a fee, marking attendance, finding a student, admitting a student and checking unpaid fees take 3 clicks or fewer. | Brief |
| REQ-73 | Ctrl+K opens a quick search, and staff can work by keyboard. | Brief |
| REQ-74 | Error messages are in plain English. | Brief |
| REQ-75 | Lists and reports can be saved as Excel or PDF files. | Proposed |

## Build stages (DEC-04)

| Stage | What is built | Ready when |
|---|---|---|
| 1 | Setup, logins, backups, student records, fees, receipts and the daily book | QA passes it and a school can collect fees with it |
| 2 | Student attendance, staff attendance with file import, exams, report cards and certificates | QA passes it |
| 3 | Transport, salaries and the direct T-52 link | QA passes it, and the link is tested on the real machine |

These stages were approved on 24 December 2026.

## Not in the first version

| Item | Decision | Source |
|---|---|---|
| Library | Later | Q-12 |
| Uniform and book stock | Later | Q-14 |
| Class timetable | Later | Q-41 |
| Several PCs sharing records | Later, and the design allows for it | Q-06 |
| Direct links to eSSL and ZKTeco machines | Later. File import can still be used | DEC-06 |
| Admission enquiries | Later (v2) | Q-42 |
| Hostel, visitor log | Dropped | Q-13, Q-15 |

## Still to check

1. **T-52 machine:** No sample file or SDK is needed any more: the app reads the machine directly (DEC-124). The direct link is not ready for staff until the large-log test passes (TASK-084).
2. **GST:** An accountant should confirm which fees are taxed, the rates and what the receipt must show.
3. **Lost backup password:** If the password and recovery code are both lost, nobody can open the backup.
