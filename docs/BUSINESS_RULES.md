# Business Rules

**Status:** Approved on 24 December 2026 (DEC-11).
**How to use it:** This file has every rule in one place. RULE-01 to RULE-22 were approved earlier, and DECISIONS.md holds their history. RULE-23 onward fill in the detail a coder needs.
**[NEW]** marks a default the Senior Developer chose and the Product Owner confirmed. They are listed together in section 13.

**Words used:** *Head* means a fee type, such as Tuition. *Due date* means the day a fee must be paid by. *Regular head* means any head except the late fine.

## 1. Money and rounding

### RULE-13: One rounding rule
- Money is whole paise, as an integer. No float, double or REAL anywhere.
- Every calculated amount (percentage discount, GST, late fine, salary part) is rounded to the nearest whole rupee. Exactly 50 paise rounds up.
- Round once, on each calculated amount, before adding or subtracting it.
- `rounded = ((paise + 50) / 100) * 100` with whole-number division, for amounts of zero or more.
- Example: 10% of ₹1,255 is ₹125.50, which becomes ₹126.
- **Exception:** sharing a payment across heads uses RULE-22, not this rule.
- Fees, receipts and refunds are always whole rupees. Expenses and advances may include paise.

### RULE-18: Rounding on receipts
- Part payments never leave paise behind.
- A Round-off line is printed only when rounding changed a total.

### RULE-23: Showing money and dates
- Indian grouping everywhere: ₹2,16,400 and ₹1,25,00,000. No decimals when the paise are zero.
- Amount in words uses Crore, Lakh, Thousand and Hundred, never Million: "Rupees Two Lakh Sixteen Thousand Four Hundred Only". With paise: "Rupees Ten and Fifty Paise Only". One paisa is written "One Paisa", not "One Paise" (DEC-28).
- A school year is shown as 2026-27. If the school's year starts in January, it is shown as one year, such as 2027 (DEC-28). A financial year is always shown as 2026-27.
- Dates are shown as 24 Dec 2026 and times as 1:05 PM.
- "Today" is the PC's local date. If the PC's clock is earlier than the last saved record, warn: "This PC's date looks wrong. Please check it before continuing." Fee collection waits until the date is fixed or the principal confirms it. After that, only records saved later than the confirmation are compared (DEC-39). **[NEW]**
- 29 February is valid only in leap years. A student born on that day keeps that birth date.

## 2. Fees owed

### RULE-24: Creating fees
- When a student is enrolled, the app creates one `charge` for each due date in the class's fee plan for the year.
- Skip heads the student has opted out of (TBL-28). Skip NEW_ONLY heads unless this is a new admission.
- **Joining mid-year (Q-26, RULE-12):** the default is fees from the joining month onward, including that whole month. A ONCE fee is charged in full. The term the student joins in is also charged in full, but not the terms that ended before (DEC-54). A school can choose the full year instead.
- **Due date for a late joiner (DEC-32):** if a fee's due date in the plan is before the day the student joined, the fee is due on the joining day. So nobody is late, or fined, on their first day. Several months of one head can then share a due date. They are filled oldest month first.
- **Fees start date (DEC-32):** after the rule above, a fee due before `fees.start_date` is not created. Previous dues already cover that time.
- **Transport:** created from the student's stop, one for each month from the start date. The fee is the stop's monthly fee.
- **Billed** means the due date has arrived, or money has been paid towards it.
- If the school changes a plan during the year, only unbilled fees change. Billed fees never change.
- **Limits on a change (DEC-53):** once any student has a fee from a plan, how often it is charged and who pays it are fixed, and its amount cannot be emptied. A new amount or due day changes only due dates after today, and never moves one to today or earlier.
- **Amounts added during the year (DEC-53):** a student who already has fees gets the new fee only for due dates after today. A student with no fees yet gets everything above.
- **Class and stream (DEC-53):** a student's fees come from the plan of exactly their section's class and stream. There is no fallback.
- **Terms (DEC-53):** 2, 3 or 4 equal terms from the first month of the school year, each due in its first month. A ONCE fee is due in the first month of the school year.
- **Leaving mid-year:** unpaid fees due after the leaving date are cancelled with the reason "Left school". Fees due on or before it stay owed, and so does a fee whose due date in the class's plan was on or before it (DEC-68). **[NEW]**

### RULE-02: Discounts
1. Start with the full fee (gross).
2. Take off the sibling discount: gross x percentage, rounded.
3. Take off the manual discount from what is left. It is a percentage or a rupee amount, and never more than what is left.
4. Add GST on the result, if that head has a GST rate, rounded.

- Example: ₹1,000 with 10% sibling and 20% manual is 1,000 - 100 = 900, then 900 - 180 = ₹720.
- **Who counts as a sibling:** students in the same `family` who are active this year. The oldest by date of birth pays the full fee. The 2nd, 3rd and later children use TBL-29. Twins with the same date of birth are ordered by admission number. **[NEW]**
- **Older child leaves (Q-37):** the default keeps the discount until the school year ends. The other choice stops it from the next month. Billed fees never change.

### RULE-03: Limits on discounts and removed fines
- The limit is a rupee total for each student in each school year. It adds manual discounts and removed fines together, given by any accountant.
- Up to the limit, the accountant can approve. Above it, the principal enters their password on the same screen.
- A reason is always required, and every approval goes to the history.
- Only the principal can change the limit.
- A report shows the total given by each staff member.
- A cancelled adjustment no longer counts.

### RULE-25: Late fine (Q-19)
- The school picks None, Fixed or Daily, with days of grace and a maximum.
- There is one fine for each student for each due date, not one for each head. **[NEW]**
- Days late = today - due date - grace days. If this is zero or less, there is no fine.
- Fixed: the set amount. Daily: days late x daily amount. Both stop at the maximum.
- The fine grows only while a regular head of that due date is unpaid. Once those are paid, it is fixed at that day's amount.
- Previous dues and bounce charges never earn a fine. **[NEW]**
- The screen always works the fine out for today. It is saved as a charge when a receipt or a removal touches it.
- A saved fine never drops below what has already been paid towards it.
- Example: due 10 Dec, 5 days of grace, ₹10 a day, maximum ₹200. On 24 Dec it is 24 - 10 - 5 = 9 days, so ₹90.

### RULE-26: Previous dues (Q-44)
- One amount for each student, entered at the start or imported.
- The due date is the day before `fees.start_date`. No other fee can be older, because RULE-24 creates none before that date (DEC-32).
- `fees.start_date` is always the first day of a month. Setup asks "Fees start from" and offers each month of the current school year up to this month. It starts on this month. It cannot be changed once any student has a fee or previous dues.
- Example: a school starts on 14 December and keeps December. A student who owes ₹3,000 up to November gets ₹3,000 as previous dues, due 30 November. December's tuition, due on the 10th, is created as usual. April to November are not created.
- It can be corrected until money is paid towards it. After that, use a discount.

## 3. Collecting a fee

### RULE-01: Order of payment
1. The oldest due date is cleared first, with previous dues before everything.
2. Within one due date, regular heads are filled by the school's mode (RULE-22).
3. The late fine of that date comes last.
4. Only then does money move to the next due date.
5. Future months can be ticked only when this payment clears everything due today. Each ticked month must be paid in full.

The clerk cannot skip an older due.

### RULE-22: Auto-filling the amount received
**Input:** a whole number of rupees, the unpaid heads for each due date, and the school's mode. Clerks cannot change the mode.

For each due date in order, `amount` is the money still left, up to that date's regular total. If it covers the total, every head is paid in full. Otherwise:

**Mode A, Priority Order (default):** go through the heads by `fee_head.priority` and fill each one up to what is owed.

**Mode B, Proportional:** the weight of each head is what it owes.

**Mode C, School Percentages:**
1. The weight of each head is its `split_percent`. Heads without one share the "Others" percentage by what they owe.
2. Percentages, including Others, must add up to 100 in Settings.
3. Leave out heads that owe nothing or that the student does not have.
4. Work out each share: amount left x weight / total weight.
5. If any share is equal to or more than what a head owes, fill those heads, take that money off the amount left, and repeat step 4 for the rest.
6. If every remaining weight is 0, use what each head owes as its weight.

**Largest Remainder Method (last step of B and C):**
1. Round every share down to a whole rupee.
2. Count the rupees left over.
3. Give ₹1 each to the heads with the largest fractions. A tie goes to the head later in priority order.
4. No head gets more than ₹1 this way, and no head goes above what it owes.

Compare fractions with whole-number remainders. Do not use decimals.

**Worked examples.** Heads are in the order Tuition, Transport, Exam, Computer. Mode C is 50, 25, 15 and Others 10.

| Student owes | Amount | Mode A | Mode B | Mode C |
|---|---|---|---|---|
| 2,500 / 1,200 / 600 / 400 | 4,000 | 2,500 / 1,200 / 300 / 0 | 2,128 / 1,021 / 511 / 340 | 2,000 / 1,000 / 600 / 400 |
| 2,200 / none / 500 / 300 | 2,000 | 2,000 / - / 0 / 0 | 1,467 / - / 333 / 200 | 1,333 / - / 400 / 267 |
| 1,500 / 900 / 333 / 250 | 1,000 | 1,000 / 0 / 0 / 0 | 503 / 302 / 111 / 84 | 500 / 250 / 150 / 100 |
| 100 / 100 / 100 / 100 | 50 | 50 / 0 / 0 / 0 | 12 / 12 / 13 / 13 | 25 / 12 / 8 / 5 |

**Principal's override**
- Only the principal, with a reason and a history entry.
- It moves money between regular heads of the part-paid due date. The total for that date stays the same.
- It cannot skip an older due date, fill a late fine early, or go above what a head owes.

**Save is off** when the amount is blank or zero, is more than allowed, does not match the lines, or an override has no reason.

### RULE-27: Saving a receipt
All of this is one transaction. Everything is saved, or nothing is.
1. Check that the user may collect fees.
2. Work out the dues and the split again from the database. If they differ from the screen, stop and say "This student's fees have changed. Please check the amounts again."
3. Save any late fine charge.
4. Take the next receipt number.
5. Save the receipt, its lines, the cheque event if needed, and the history row.
6. Check that the lines add up to the total, then commit.
7. Print. If printing fails, the receipt is still saved. Show "Receipt saved, but it did not print" with a **Print again** button.

- The exact lines are kept forever. Reprints, refunds and bounced cheques use them. The formula is never run again for an old receipt.
- `print_snapshot_json` keeps the names, class, school details and balance as they were, so a reprint always matches. Reprints say DUPLICATE. **[NEW]**

### RULE-05: Receipt numbers
- `2026-27/0001`, restarting each 1 April. At least 4 digits, growing after 9999.
- The receipt date decides the financial year.
- The receipt also shows the academic year. If its label differs from the financial year, both are printed: "Academic year 2026-27, Financial year 2027-28". If they are the same, one line is enough.
- Numbers of cancelled and bounced receipts are never reused.
- A receipt is dated today. Only the principal can use an earlier date, with a reason. A date in a closed financial year is refused for everyone else.

### RULE-04: Payment types and cheques
- Cash, UPI, cheque, card or bank transfer. Reference numbers are optional.
- A cheque starts as PENDING. The dues go down at once, and the receipt says "Subject to cheque clearance".
- **Allowed changes:** PENDING to CLEARED or BOUNCED by the accountant. CLEARED to BOUNCED only by the principal, with a reason. BOUNCED never changes.
- **When it bounces:** the receipt is marked BOUNCED and its lines stop counting. The same dues become unpaid with their original due dates. Late fines are worked out as if the payment never happened. The bounce charge from Settings is added as a new fee, due that day.
- If a later receipt already paid newer dues, that receipt does not change. The reopened dues are now the oldest and are paid next.

### RULE-28: Cancelling a receipt (Q-22)
- The accountant can cancel on the day it was made. After that, only the principal can.
- A reason is required. The receipt stays on record, marked CANCELLED, and its dues become unpaid.
- A refunded receipt cannot be cancelled.
- If the daily cash count for that date is closed, only the principal can cancel. The cash book shows the reversal on today's date. **[NEW]**
- If today's count is closed, a cash receipt cannot be cancelled by anyone until the principal reopens today (DEC-96).

### RULE-06: Refunds
- Only the principal approves, with a reason. Each refund has its own voucher number, such as `2026-27/R-0001`.
- It chooses lines from one receipt. The total can never be more than those lines, less earlier refunds.
- Refused if the receipt is cancelled, bounced or its cheque is pending.
- The mode is cash, UPI or bank, starting on the original mode. For card and cheque payments it starts on bank.
- For each line the principal chooses **Fee cancelled** (the student no longer owes it, the default) or **Due again**. **[NEW]**
- A fee that is due again keeps its old due date, and its late fine is worked out as if it was never paid (DEC-87).

### RULE-15 and RULE-29: Unpaid fees
- **Overdue** means the due date has passed and money is still owed. **Part paid** means some has been paid. **Paid** means nothing is owed.
- The unpaid list shows each student's class, primary phone, total due, oldest due date and days late. It can be filtered by class, amount and days late.
- It can be printed as reminder slips or saved as an Excel phone list.

## 4. Daily book

### RULE-30: Cash count (Q-48)
- Expected cash = opening + cash receipts - cash refunds - cash expenses - cash salaries and advances - cash taken to the bank or by the owner + cash added.
- Opening is the last counted amount plus all cash in and out on the days since that count, so a day that was never counted loses nothing (DEC-94).
- UPI, card, bank and cleared cheques are shown in their own totals. Each of UPI, card and bank shows three lines: received, paid out (refunds, expenses, salaries and advances paid that way, DEC-137) and net (DEC-94). Pending cheques are shown separately and are not counted as received.
- If the counted cash differs, a note is required.
- After the count, new entries for that date are blocked. The principal can reopen it, with a reason.
- Recording cash taken to the bank is needed, or the count would be wrong after every deposit. **[NEW]**

### RULE-31: Expenses
- Date, category, paid to, amount and mode are required. Each one has a voucher number.
- They are cancelled with a reason, never deleted or edited. The accountant can cancel on the same day, and the principal can at any time.

## 5. Attendance

### RULE-09 and RULE-32: Student attendance
- One mark for each student each school day: Present, Absent, Late, Half day or Leave.
- Everyone starts as Present, so the teacher changes only the exceptions.
- It cannot be marked for a future date, a weekly day off or a holiday.
- Teachers can edit 7 days back, counting today as day 0. After that, only the principal or an admin can, with a reason. Every past edit records the old value, new value, user and time. The reason is asked for only after those 7 days (DEC-119).
- Attendance percentage = (Present + Late + half of Half days) / marked days. Leave counts as a marked day. **[NEW]**
- A student is counted only between their joining and leaving dates.
- If a holiday is added to a date that is already marked, the app asks first, keeps the marks and leaves them out of the percentage.

### RULE-33: Staff attendance (DEC-06)
For each staff member and day, in this order:
1. **Holiday or weekly day off:** HOLIDAY or WEEKLY_OFF. Never Absent.
2. **Approved leave:** PAID_LEAVE or UNPAID_LEAVE.
3. **Marked by hand:** keep it. A machine import never overwrites a hand mark.
4. **Punches:** sort them, and skip any punch within the double-tap time of the last one kept. The first is IN and the last is OUT.
   - One punch only: "Missing OUT", sent for review.
   - Worked time below the half-day limit: HALF_DAY.
   - IN later than start time + grace: LATE.
   - Otherwise: PRESENT.
5. **No punches:** ABSENT.

- **Seconds are dropped** from every machine time (cut to the minute) before any rule, so a punch at 08:20:30 is 08:20 (DEC-119).
- **No shift:** a staff member with no shift, or a day before their first shift, gets no automatic row. A row exists only for a day with a punch, an approved leave or a hand mark. A day with punches and no shift is ABSENT, sent for review with the reason "No shift", unless steps 1 to 3 apply first (holiday, weekly day off, approved leave or a hand mark). No day before a person first joined, and no day between leaving and coming back, has a row (DEC-112, DEC-119).

- A day that needs review cannot be finalised until the office fixes it.
- Finalised days are used by payroll. Only the principal can change one, with a reason, and never after that month's payroll is final.
- An unknown Machine User ID is kept in `raw_punches` and listed for matching. After matching, those days are worked out again.
- The database refuses the same machine, ID and time twice, so importing a file again adds nothing.
- Shifts that pass midnight are not supported. **[NEW]**
- Never store fingerprint or face data. If a file has such columns, they are not read.
- **Bad dates (DEC-124, TASK-078):** a punch before the setting `attendance.first_valid_date`, or later than the PC time plus 5 minutes, is a bad date. It is always stored as it came (the raw punches never change) and is NOT marked in the table: whether it is bad is worked out again each time a day is worked out, using the PC time of that moment. A punch that is a few minutes ahead of the PC is left out now and counts as soon as the PC time catches up. Bad dates are listed for review and left out of the day.
- **Late first punch (DEC-124, TASK-086):** only when the setting `attendance.first_punch_cutoff_minutes` is set. After steps 1 to 3, if the first good punch is later than shift start plus that number of minutes, the day is ABSENT, needs review, and says "Late punch needs approval: first punch 11:42". Only the Principal can choose Late, Half day or Keep absent (a hand mark with a reason). The Principal may also mark Present with the normal Mark selected, without a reason (DEC-127). While a day waits for this, a hand mark for it by anyone but the Principal is refused. A hand mark that the office made before the late punch was read does not count as the approval: the day still shows the review reason, with "Office marked Present" in the note, until the Principal decides. The day cannot be finalised before that.
- **Live view of today (DEC-124, TASK-085):** a display only. It never changes a stored day. The final day is worked out by steps 1 to 5.

## 6. Exams and results

### RULE-10 and RULE-34: Marks and results
- Marks can have up to two decimals and cannot be above the maximum.
- **Absent** counts as 0. **Medical**, approved by the principal, leaves that paper out. **Retest** uses the new marks. A blank mark means "not entered", and results cannot be finalised until it is filled.
- **Grace marks** need the principal and a reason, and are shown in the history. Marks plus grace cannot be above the maximum.
- Shares for a class must add up to exactly 100 before results are finalised.

**Working out the result**
1. For each subject and exam: percentage = (marks + grace) / maximum.
2. Subject result = sum of (percentage x share) / sum of the shares that counted. Medical papers are left out of both sums.
3. Overall = average of the main subjects, each counting the same. Activities are graded but not averaged. **[NEW]**
4. Percentages are kept to two decimals, rounded half up at each subject result and at the overall result.
5. If every exam of every subject was left out, there is no result and the principal decides.

- Example: half-yearly 40% share scored 60%, final 60% share scored 70%. Result = 0.4 x 60 + 0.6 x 70 = 66%. If the half-yearly was medical, the result is 70%.
- **Pass:** at least 33% in every main subject. The school can change this number. **[NEW]**
- **Starter grades** (editable): A1 91, A2 81, B1 71, B2 61, C1 51, C2 41, D 33, E 0. Each number is the lowest percentage for that grade. **[NEW]**
- A finalised result is locked. The principal can unlock it, with a reason.

### RULE-11 and RULE-35: Moving to the next class
- Pass suggests Promote, fail suggests Repeat, and no result leaves it to the principal.
- The principal can change any suggestion, with a reason.
- Unpaid fees show a warning. If promoted, the dues stay on the student with their original due dates and show as arrears from the earlier year.
- Moving up creates the new year's enrolment and its fees. Repeating does the same in the same class.
- Class 12 students who pass become PASSED_OUT.
- It can be undone until money is paid or attendance is marked in the new year (a later ticket, not TASK-066, DEC-128).

## 7. Students and certificates

### RULE-17 and RULE-36: Student records
- Required: name, date of birth, gender, admission date, class, and one parent's name and phone. The main contact must have a phone (DEC-50). From TASK-087 (DEC-125) the **ID card address** (28 characters at most) is also required at admission; an old or imported student with no full address is saved with it empty and flagged "check".
- **Possible duplicate:** same name and date of birth, or same parent phone and first name, or same SRN/APAAR ID. Warn and let staff continue. The exception is the SRN/APAAR ID, which the database refuses twice.
- Names are compared after removing extra spaces and ignoring capital letters.
- Admission numbers come from the app and are never reused. When importing, the school's own numbers are kept.
- Phone numbers are 10 digits after removing spaces, dashes, dots, brackets, +91 (or 91 in front of 10 digits) and a leading 0 (DEC-50). They may not start with 0 after that (DEC-51).
- Aadhaar numbers are not stored. **[NEW]**
- Students are never deleted. One entered by mistake is marked LEFT with the reason "Entered by mistake".
- **Import:** every row is checked first. The app shows the good rows and the problem rows with plain reasons. Nothing is saved until staff press Import, and then all good rows are saved together.

### RULE-14 and RULE-37: Certificates
- Each kind has its own number series. A cancelled number is not reused.
- **Transfer Certificate:** unpaid fees show a warning. Only the principal can allow it, with a reason. Issuing it marks the student LEFT from that date. A student can have only one live TC.
- A second print says DUPLICATE. The details printed are the saved ones.
- Bonafide needs an active student. Character certificates can also be given to past students.
- **Look (DEC-121, TASK-081):** a school may choose one of the ready designs or its own letterhead picture. The saved details are printed only in the space between the school's header and footer space. A duplicate prints in the look the original used.

## 8. Transport

### RULE-38
- A student has one stop at a time. Changing it ends the old one the day before the new one starts.
- The new fee applies from the next unbilled month.
- Assigning more students than the vehicle has seats shows a warning but is allowed.
- A changed stop fee affects only unbilled months.

## 9. Salaries

### RULE-39 (stage 3)
- One run for each month. It needs every day of that month finalised for every staff member.
- **Days without a row (DEC-120):** a staff member with no shift has no row for a day without punches, leave or a hand mark (RULE-33). Before a run is prepared, the app lists every paid staff member who has such days (and any day not finalised). The office gives them a shift or marks the days by hand. The run is not started until the list is empty, so nobody is paid for days nobody checked. **Days before joining, after leaving, and between leaving and coming back are not counted and are never in this list.**
- **Payable days** = days in the month - Absent - Unpaid leave - half of each Half day. Late does not reduce pay. **[NEW]**
- Payable days are counted in half days, so nothing is lost to decimals.
- Parts marked "reduces with absence": monthly amount x payable half days / (2 x days in the month), rounded by RULE-13. **[NEW]**
- PERCENT_OF_BASIC parts are worked out on the reduced Basic.
- Someone who joins or leaves during the month is paid only for the days in between.
- **Advances:** take the monthly recovery, or what is left if that is less. If net pay would go below zero, take less and carry the rest forward.
- The accountant prepares the run and the principal finalises it. A final run is locked. Mistakes are corrected in the next month with a named line.
- The app does not promise to follow PF, ESI or tax law. Rates are typed in by the school (REQ-62).

## 10. Logins, history and safety

### RULE-07 and RULE-40: Login
- Passwords have at least 8 characters. PINs have 4 to 6 digits. Both are stored only as salted PBKDF2-SHA256 hashes with 600,000 rounds.
- After 5 wrong PINs, the full password is required.
- After 5 wrong passwords, wait 1 minute. Each further mistake doubles the wait, up to 15 minutes. **[NEW]**
- The screen locks after 10 minutes without use. The principal can change this. Unsaved work is kept behind the lock.
- Restarting the app always needs the full password.
- The last active principal cannot be switched off.

### RULE-08, RULE-21 and RULE-41: The two printed codes
Setup prints one sheet with two codes. **[NEW]**

| Code | What it does | Used up? |
|---|---|---|
| Recovery Key | Opens the school's data and backups on a new PC or after Windows is reinstalled | No. It stays the same until the principal makes a new one |
| Password reset code | Resets the principal's password | Yes. A new one is printed after each use |

- Both are shown once and stored only in protected form.
- Setup asks the principal to type back part of the Recovery Key, to prove it was saved.
- If the backup password and Recovery Key are both lost, nobody can open the backups.
- The sheet also says to keep a Windows login password switched on.

### RULE-42: History
- Logins, permission changes, settings, money, marks, attendance corrections, certificates, backups and overrides are all recorded.
- Each row includes the fingerprint (hash) of the row before it. A check in Backup shows if any row was changed, or removed from the middle. It cannot show rows removed from the very end (DEC-33).
- Passwords, PINs, codes and keys are never written to the history or to logs. Any value whose name has the word key, code or passcode is removed. Only `key` alone (a setting's name), `udise_code`, `adapter_code` and `sort_key` are kept (DEC-34).

### RULE-19: Installing, updating and removing
- Every update makes and checks a backup first.
- Uninstalling keeps school data unless the user confirms twice.

### RULE-20: Problem reports and exports
- Problem reports never contain passwords, PIN hashes, codes, keys, or student and parent details.
- Hindi exports correctly to Excel (.xlsx, or CSV in UTF-8 with BOM) and PDF.
- **For PDF, "correctly" means how it looks and prints (DEC-22).** Searching or copying Hindi inside a PDF may miss some joined words, such as स्कूल, in Chrome and Edge. English text, names in English, receipt numbers and amounts must be searchable. When staff need Hindi as text, they use the Excel export.
- In exports, a text cell that starts with =, +, - or @ is stored as plain text, so Excel never runs it as a formula.

### RULE-16: Licence key
- One key for each school, checked offline with a digital signature. It never expires.
- A new key may also carry a paid-until date, signed with it (version 2, DEC-161). Until a later ticket after the release, the app only reads it: **nothing is locked by it**, and a key with a past date is still valid. Keys without a date (version 1) keep working and never expire.
- Spaces at the ends and capital letters in the school name are ignored.
- The app warns before the school name is changed.
- Without a valid key, the app opens in Practice mode only. School data already saved can always be viewed, backed up and exported. **[NEW]**
- Without a valid key, logging in, restoring a backup and entering a licence key also still work. Everything else that saves school data is refused with: "This needs a valid licence key. You can still view, back up and export your data." Practice mode is not limited (DEC-35).

### RULE-43: Practice mode (Q-45)
- It uses a separate database file with made-up students. A bold PRACTICE bar is always visible, and every printout says PRACTICE.
- It can be reset at any time. Nothing moves between practice and real data.

### RULE-12: Defaults for "each school chooses"
- Q-26: fees from the joining month onward.
- Q-37: keep the sibling discount until the school year ends.

## 11. Text

### RULE-44
- All text is stored as Unicode, in its standard combined form (NFC), so the same Hindi name always matches itself.
- Extra spaces at the ends and between words are removed when saving.
- Two invisible characters that come with pasted text are removed: the zero-width space (U+200B) and the byte order mark (U+FEFF). The zero-width joiner and non-joiner (U+200D and U+200C) stay, because Hindi needs them. Half of a broken character is dropped, and never stops the app (DEC-28).
- Search ignores capital letters. It looks at the English name, Hindi name, admission number and parent's phone.
- If no Hindi name is entered, printouts use the English name.

## 12. Settings

Every setting is one row in `app_setting`. "P" means only the principal can change it. "A" means the principal or an admin can.

| Key | Default | Who | What it does |
|---|---|---|---|
| `fees.split_mode` | A | P | Auto-fill mode: A, B or C |
| `fees.split_others_percent` | 10 | P | Others, for Mode C |
| `fees.fine_type` | NONE | P | NONE, FIXED or DAILY |
| `fees.fine_amount_paise` | 0 | P | Fixed amount, or amount for each day |
| `fees.fine_grace_days` | 0 | P | Days before a fine starts |
| `fees.fine_max_paise` | 0 | P | Highest fine for each due date. 0 means no maximum |
| `fees.accountant_limit_paise` | 0 | P | Discounts and removed fines for each student each year |
| `fees.bounce_charge_paise` | 0 | P | Added when a cheque bounces |
| `fees.start_date` | Set in setup | P | First day of the month from which the app creates fees. Fixed once a student has a fee |
| `fees.mid_year_joiner` | FROM_JOINING_MONTH | P | Or FULL_YEAR |
| `fees.sibling_leaves` | KEEP_TO_YEAR_END | P | Or STOP_NEXT_MONTH |
| `security.auto_lock_minutes` | 10 | P | 1 to 60 |
| `security.teacher_logins` | OFF | P | ON or OFF |
| `certificates.design` | STANDARD | P | STANDARD, CLASSIC, MODERN or LETTERHEAD (DEC-121) |
| `certificates.letterhead_id` | (empty) | P | The attachment of the school's letterhead picture (JPEG or PNG, A4 portrait, 2 MB at most) |
| `certificates.letterhead_top_mm` | 40 | P | Header space kept empty on a letterhead, 0 to 100 mm |
| `certificates.letterhead_bottom_mm` | 25 | P | Footer space kept empty on a letterhead, 0 to 100 mm |
| `staff.leave_by` | PRINCIPAL | P | Who may add and cancel staff leave: PRINCIPAL, PRINCIPAL_ADMIN, or ALL_OFFICE (Principal, Admin, Accountant and Receptionist) (DEC-112) |
| `security.attendance_edit_days` | 7 | P | Days a teacher can go back |
| `backup.daily_time` | 13:00 | A | When the daily backup is made |
| `backup.folder` | Set in setup | A | Backup folder on this PC |
| `backup.keep_daily` | 14 | A | Daily backups kept |
| `backup.keep_monthly` | 12 | A | Monthly backups kept |
| `backup.usb_reminder_days` | 7 | A | Days before the USB reminder |
| `calendar.weekly_off_days` | 7 | A | 1 is Monday, 7 is Sunday. More than one is allowed |
| `exam.pass_percent` | 33 | P | Lowest pass in each subject |
| `print.receipt_layout` | A4 | Any | A4 or THERMAL. Saved for each PC, not in the database |
| `print.receipt_hindi` | OFF | A | Show Hindi names on receipts |
| `idcards.style` | BAND | P | ID card look: BAND, ROUND or STRIPE (TASK-088) |
| `idcards.colour` | 1 | P | School colour of the ID cards, 1 to 10 (TASK-088) |
| `idcards.use_houses` | OFF | P | ON or OFF: show the house colour and name on student ID cards (TASK-088) |
| `attendance.first_punch_cutoff_minutes` | (empty = off) | P | Minutes after the shift start (1 to 480) after which a first punch waits for the Principal (TASK-086) |
| `attendance.first_valid_date` | 2020-01-01 | P | Punches before this date are bad dates (TASK-078) |
| `home.staff_today_order` | PROBLEMS_FIRST | P | Order of the Staff today card and Today tab: PROBLEMS_FIRST, BY_NAME or BY_IN_TIME (TASK-085) |

**Settings that tickets add (DEC-124, DEC-125).** They are not in the table above until the ticket is built, because a test (TEST-210) checks that the table and the code list the same settings. Each ticket adds its rows and its code together, and the Planner puts the rows into the table on the coder's branch in the same pull request; the line here is then removed.

No setting is waiting at present: every one is in the table above. A ticket that adds a setting puts its row in the table in the same pull request as its code (Waver allowed coders this one table edit, 28 December 2026).


**Allowed values (DEC-33):** percentages are 0 to 100. Backup counts and reminder days are at least 1. Other numbers and amounts are at least 0, unless the table says more. The four `fees.` amounts are whole rupees, so a value with paise is refused (RULE-13, DEC-34). Weekly off days are 1 to 7, at least one, with no repeats.

**Holidays** are kept in their own table (TBL-42), not in `app_setting`. They count as marked A: the principal or an admin can add, change and remove them (DEC-49).

## 13. Defaults

All 18 are confirmed for now (DEC-12). The Product Owner may still change any of them before Stage 1 starts.

| No. | Default I chose | Rule |
|---|---|---|
| N-01 | Fee collection waits if the PC's clock is earlier than the last record | RULE-23 |
| N-02 | When a student leaves, unpaid fees due after that date are cancelled | RULE-24 |
| N-03 | The oldest brother or sister pays the full fee | RULE-02 |
| N-04 | One late fine for each due date, and none on previous dues or bounce charges | RULE-25 |
| N-05 | Reprints say DUPLICATE | RULE-27 |
| N-06 | Cancelling a receipt from a closed cash day shows on today's cash book | RULE-28 |
| N-07 | For each refunded fee, the principal chooses Fee cancelled or Due again | RULE-06 |
| N-08 | The daily book records cash taken to the bank | RULE-30 |
| N-09 | Leave counts as a marked day in the attendance percentage | RULE-32 |
| N-10 | Staff shifts cannot pass midnight | RULE-33 |
| N-11 | Every main subject counts the same in the overall result | RULE-34 |
| N-12 | Pass is 33% in every main subject, with starter grades A1 to E | RULE-34 |
| N-13 | Aadhaar numbers are not stored | RULE-36 |
| N-14 | One day's pay is the monthly salary divided by the days in that month. Late does not reduce pay | RULE-39 |
| N-15 | Waiting time after 5 wrong passwords | RULE-40 |
| N-16 | Two separate printed codes on one sheet | RULE-41 |
| N-17 | Without a licence key, only Practice mode and viewing or exporting old data work | RULE-16 |
| N-18 | The Admin role runs users, students, attendance, exams and backups, but never approves money | ARCHITECTURE.md, section 8 |
