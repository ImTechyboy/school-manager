# School Manager: User Manual

**Status:** DRAFT for Stage 1. Written from the approved screens and rules, and to be checked against the finished Stage 1 build before it is handed to a school. Stage 2 and Stage 3 chapters are added when those stages are done. To make a PDF, open this file in any Markdown viewer and print it to PDF.

This guide is for the people in the school office. It uses plain words. A word in **bold** is a button or a page name on the screen.

## 1. What School Manager does

School Manager keeps your school's students, fees, receipts and daily cash in one program on your office PC. It works with no internet. Everything is saved on this PC in a locked file. Keep a Windows login password switched on for this PC: without it, a stolen PC can be opened.

## 2. Installing it

1. Copy `SchoolManagerSetup.exe` to the PC and double-click it. Ask the person who looks after your PCs if Windows asks for an administrator password.
2. Windows may show a blue box, **Windows protected your PC**. This is normal for a new program. Press **More info**, then **Run anyway**.
3. Accept the default answers and press **Install**. The program is put in `C:\Program Files\SchoolManager`. Your school's data is kept in `C:\ProgramData\SchoolManager`, never with the program.
4. Open **School Manager** from the Start menu.

To **update**, run the newer setup file in the same way. Close the program first, or let the setup close it. Your data stays. To **uninstall**, use Windows Settings, Apps. Answer the questions with their default answers, and your data is kept. Deleting data needs a tick box and typing DELETE.

## 3. The setup wizard (once, about 10 minutes)

The wizard saves after every step, so a power cut loses nothing. Have these ready: your licence key, the school's details, and a printer.

**Before you start, take a pen and paper.** You will choose a **username, a password and a PIN** for the principal. **Write the username down, and keep the paper locked away.** If you forget the username, nobody can log in. The password reset code printed at the end of the wizard helps with a forgotten password, but it is the username you must never lose.

| Step | What you do |
|---|---|
| 1. Licence | Type the licence key and the school name exactly as on your key. Or press **Try Practice mode** to learn first. Or **Restore a backup** if you are moving to a new PC. |
| 2. School | Address, phone, board, registration number. GSTIN and logo are optional. |
| 3. Years | The month your school year starts (April), the current year, and **Fees start from** (this month). Anything unpaid from before this month is entered later as previous dues (see chapter 5). |
| 4. Principal | The principal's name, **username, password and PIN**. |
| 5. Safety | A **backup password**, and the folder for backups. Then **print the two codes** (the Recovery Key and the password reset code) and type back six characters of the Recovery Key. Put the printed sheet somewhere safe, not on this PC. Keep a Windows login password switched on for this PC. |
| 6. Classes | Tick the classes and set the number of sections. |
| 7. Fees | The fee types, the amount for each class, how often, and the due day (the 10th). |
| 8. Payments | How a payment is shared, the late fine (none at first), and the accountant's limit for discounts. |
| 9. Printing | A4 or 80mm paper, the printer, and **Print a test page**. |
| 10. Finish | **Import students**, **Add a student**, or **Go to Home**. |

Steps 6 to 9 can be skipped for now. **Home** then shows a **Finish setup** card.

If you forget the password before step 5 is finished, use **Start setup again** on the login page. After step 5 it is never offered, because the printed reset code is then your way back in.

## 4. Who can do what

| Role | What they do |
|---|---|
| **Principal** | Everything, including users, backups, refunds and changing a payment split. Only the principal can reopen a counted day. |
| **Admin** | Runs the system, users and backups. Never collects, cancels or approves money. |
| **Accountant** | Collects fees, receipts, cheques, expenses and counts cash. Cannot give large discounts or change a split. |
| **Admission Clerk** | New admissions and imports. |
| **Receptionist** | Searches for students. |

A small school can use only the principal login. Each person should have their own login, so that the **History** page shows who did what.

## 5. Moving from a paper fee book (mid-year start)

1. In step 3 of the wizard, choose the month you start using the program as **Fees start from**. This cannot be changed after any student has a fee.
2. Add your students with **Import students** from Excel: press **Save the sheet**, fill it, then choose the file. The check page says how many rows are ready and shows the rows that need fixing, with the reason. **Save problem rows to Excel** lets you fix only those.
3. For each student who owes money from before, enter **one amount as previous dues**: put it in the **Previous dues** column of the Excel sheet. It is due on the day before your start month. It never earns a late fine. Later, the principal can add or correct it on the student's **Fees** tab, until money is paid towards it.
4. Example: you start on 14 December and keep December. A student owes ₹3,000 up to November. Enter ₹3,000 as previous dues. December's fee is made as usual, and April to November are not made.
5. A student's fees start from the later of the admission month, your start month, and the first month of the current school year. If that month is later than the admission month, anything owed before it is a previous dues amount. If the admission date is later, the fees of the months from the admission month up to now are made, and they are overdue.

## 6. Everyday work

**New admission.** Open **Students**, then **New admission**. Fill in the four cards: Student, Parents, Class and Fees. A warning appears if the student may already be in the school. Brothers and sisters are found by the parent's phone number, and the sibling discount is added. After saving, you can **Collect fee** at once.

**Collect a fee.** Open **Fees**, **Collect fee**. Find the student (Ctrl+K searches by name, admission number or phone), type the amount received, and the page shares it over the fees. The oldest due is always paid first, and the late fine of a date is paid last. Future months can be ticked only when everything due is paid. Save, and print the receipt on A4 or 80mm paper.

**Cancel a receipt.** Open **Receipts**, choose the receipt, press cancel and give a reason. The accountant can cancel on the same day. After that only the principal can. The receipt stays on record as CANCELLED, and the money is owed again.

**Cheques.** A cheque receipt says "Subject to cheque clearance". Mark it cleared or bounced when the bank tells you. A bounced cheque makes the same fees unpaid again.

**Refunds.** Only the principal gives a refund, from the receipt. It has its own voucher number. For each line choose **Fee cancelled** or **Due again**.

**Remove a late fine.** On the student's **Fees** tab, an unpaid late fine has a button to remove it. Give the amount and a reason. The accountant can do this up to the limit the principal set in Settings. Above the limit, the principal types their password in the same box. The limit counts discounts and removed fines together, for each student and school year. The report **Discounts and removed fines** shows who did it. If the school adds a late fine every day and the fee itself is still unpaid, a removed fine starts to grow again the next day, because the fee is still owing.

**Unpaid fees.** The **Unpaid fees** page lists who owes what, with phone numbers, and prints reminder slips. A student who left is marked.

**Reports.** The **Reports** page has Fees, Money and Students reports. Each can be printed, saved as PDF or sent to Excel.

## 7. The daily book and counting cash

The **Daily book** shows each day's money: cash in and out, the expenses, and what you took to the bank. UPI, card and bank payments each show money received, money paid out and what is left. A cheque that is still pending is shown apart and is not counted as received.

- **Add expense:** date, category, who was paid, amount and how it was paid. An expense is cancelled with a reason, never edited or deleted.
- **Cash to bank:** record every deposit, or the count will be wrong afterwards.
- **Count cash** at the end of the day: type the number of each note, or the total. The page shows what the cash should be, what you counted, and the gap. If there is a gap you must write a note. Then **Close the day**.
- After a day is closed, new cash entries for that day are refused. Only the principal can reopen it, with a reason, starting with the latest counted day.
- The next day starts with what was counted. If a day was never counted, its cash is still carried forward.

## 8. Backups

Open the **Backup** page. The program makes a daily backup by itself. When you close the program and a backup is due, it says "Making today's backup. Please wait."

- **Back up now** makes one at once.
- When you start a new school year, the program first makes a backup by itself. It is listed in the Backup page as "Back up now".
- **Copy to USB** puts a copy on a USB stick. Keep one in a different place from the PC.
- **Restore** is for the principal. Choose the file, type the backup password or the Recovery Key, check the school name and date, then type RESTORE. The current data is saved first.
- **Check history** checks that nothing was changed behind the program's back.
- **New Recovery Key** makes a new one. Print it and keep it safe. **Backups already made still need the old Recovery Key or their backup password, so keep the old paper too.**

If both the backup password and the Recovery Key are lost, nobody can open the backups.

## 9. Practice mode

Press **Try Practice mode** (in the wizard, or on the login page) to learn with made-up students. A bold **PRACTICE** bar is always visible, and every printout says PRACTICE. Nothing moves between practice and real data, and a real backup never contains practice data. **Reset practice data** starts it again.

## 10. Troubleshooting

**I forgot the username.** From the final Stage 1 build, the principal's username is printed on the reset sheet. A sheet printed earlier does not have it, so ask whoever set up the school. Without it nobody can log in, so always keep it written down.

**I forgot the password.** The principal uses **Forgot password** and the password reset code from the printed sheet. Everybody else asks the principal. A new code is printed after each use.

**The app says the date looks wrong.** The PC's clock is wrong. Fix the Windows date, then start the program again. If the date is right, the principal can say so on **Collect fee** with **The date is right**.

**It says "This needs a valid licence key".** The licence key is missing or the school name was changed. You can still view, back up and export your data. Enter the key under **Settings**.

**A student is missing.** Use the search (Ctrl+K), and check that the student is not marked as left.

**The program will not open after a power cut.** Start it again. It checks the data on start. If it shows a red message, do not delete anything: use **Restore** with your latest backup, or report the problem with the **i** button in the top bar.

**Report a problem.** Press the **i** button in the top bar, then **Save problem report**. It makes a file with no personal details. Send that file to your supplier.
