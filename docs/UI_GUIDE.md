# UI Guide

**Status:** Approved on 24 December 2026 (DEC-11). Built from the approved choices in DEC-07.
**Pictures:** The [Collect Fee preview](https://claude.ai/artifact/Dqpr4uaambnNn8DJDC8ywg) shows the approved look. Where the preview and this file differ, this file wins. Two things have changed since the preview: rounding (RULE-22), and how the fee table behaves when space is short (UI-14).

## 1. Principles

1. Every screen has one clear main button.
2. Daily jobs take 3 clicks or fewer from Home.
3. Say what happened and what to do next, in plain English. Never show a code or a technical error.
4. Never use colour alone. Always add a word or an icon.
5. Nothing moves. There are no animations anywhere.

## 2. Screen size

- Design for **1366 x 768 at 100% scaling**. The Windows taskbar takes 48, so the app has **1366 x 720**. Nothing may be cut off at that size.
- The smallest window is **540 x 560** units (DEC-20, changed by DEC-151), so that half a screen works with the Windows 11 snap layouts at 1920 x 1080 (100%, 125%, 150%) and 1366 x 768 (100%, 125%). A 1366 x 768 screen at 125% scaling has only about 1093 x 566 units free above the taskbar. Under 820 units wide the top bar drops the app and user names, the search box shrinks, tabs and footer text wrap. Pages narrower than 1080 keep a 992 width and scroll sideways; nothing is cut. Larger windows give extra width to tables, not to forms. Forms stay at most 960 wide. A money total is never shortened with dots (DEC-151). **Since DEC-155 the main pages do not scroll sideways in a half-width window:** they wrap, hide spare columns and keep clear of an open side panel (Issue 253); only pages that are not yet changed still keep a 992 width and scroll sideways.
- Screens must also work at 125% scaling, on a 1366 x 768 screen.
- **Folding:** when the window is narrower than 1200 units, the sidebar folds by itself. At 1200 or wider, it goes back to what the user chose.
- **The menu button when narrower than 1200 (DEC-21):** it opens the full sidebar, 204 wide, **over** the page. The page does not move or get narrower. Choosing a page, Esc, clicking outside, or the button again closes it. Keyboard focus moves into the menu when it opens, and back to the button when it closes. This does not change the user's saved choice for wide windows.
- **Short windows:** below 720 high, the page content scrolls, and so does the upper menu group. The top bar, the footer and the lower menu group stay in place.
- The window never opens larger than the free area of the screen it is on, and a maximised window uses that screen's size, not the main screen's.

```
+--------------------------------------------------------------------+ 44
| [=] School Manager   Offline • Last backup: 24 Dec, 1:00 PM  [i] [Dark] Anita  _ [] x |
+-----------+--------------------------------------------------------+
| Home      | Page title                    [Search...      Ctrl K]  | 52
| Students  |--------------------------------------------------------|
| Fees      |                                                        |
| Attendance|                 page content                           |
| Exams     |                 (this area scrolls)                    |
| Transport |                                                        |
| Daily book|                                                        |
| Reports   |                                                        |
| ........  |                                                        |
| Staff & Payroll                                                    |
| Certificates                                                       |
| Backup    |                                                        |
| Settings  |--------------------------------------------------------|
| Lock/Out  | status message                  [Second] [Main button] | 60
+-----------+--------------------------------------------------------+
   204 wide, 56 when folded
```

- The top bar is also the window's title bar, so no height is wasted.
- **[i]** is the info button. It opens UI-46 for every role. Its hover text is "About and problem report" (DEC-44).
- The footer with the main button never scrolls away. Each page gives its main button to the window, which shows it here and presses it on Ctrl+S (DEC-46).
- If the last backup is more than 2 days old, the top bar text turns to the warning colour with an icon.

## 3. Colours

Screens use these names only. The hex codes live in `Theme/Colors.Light.xaml` and `Theme/Colors.Dark.xaml`.

| Name | Light | Dark | Used for |
|---|---|---|---|
| `Background` | #F7F5F2 | #161817 | Page |
| `Surface` | #FFFFFF | #212524 | Cards, tables, inputs |
| `SurfaceAlt` | #F0EDE8 | #2A2F2D | Table headings, disabled items |
| `Line` | #DDD8D1 | #3B4240 | Card borders and row lines (decoration only) |
| `Edge` | #8A837B | #7E8985 | Input and button borders |
| `Text` | #1F2423 | #EDF1EF | Main text |
| `TextMuted` | #57534E | #B4BCB8 | Labels and hints |
| `Primary` | #0F766E | #5FD3C6 | Main button, focus outline |
| `PrimaryHover` | #0B5F59 | #7FDDD2 | Main button under the mouse |
| `OnPrimary` | #FFFFFF | #0E1F1C | Text on Primary |
| `Selected` | #DCEDEA | #1F3D39 | Chosen menu item or row |
| `OnSelected` | #0B5A54 | #8FE3D9 | Text on Selected |
| `Success` | #166534 | #8FE3AB | Paid and success text |
| `SuccessSoft` | #DDF5E4 | #1C3A28 | Behind Success |
| `Warning` | #8A3F06 | #FBCB7A | Part paid and warnings |
| `WarningSoft` | #FDEFD8 | #40300F | Behind Warning |
| `Danger` | #991B1B | #FFB0A8 | Overdue, errors, Danger button |
| `DangerSoft` | #FDE5E2 | #472220 | Behind Danger |
| `OnDanger` | #FFFFFF | #2B0D0A | Text on the Danger button |
| `Info` | #1D4E89 | #A9CDF5 | Information text |
| `InfoSoft` | #E3EEF9 | #1E3247 | Behind Info |
| `Paper` | #FFFFFF | #FFFFFF | Print previews |
| `PaperText` | #16191D | #16191D | Text on Paper |

**Contrast, calculated.** WCAG AA needs 4.5 for text and 3 for borders and icons. Every pair below passes.

| Text or border | On | Light | Dark |
|---|---|---|---|
| Text | Background | 14.5 | 15.7 |
| Text | Surface | 15.7 | 13.6 |
| TextMuted | Background | 7.0 | 9.2 |
| TextMuted | Surface | 7.6 | 8.0 |
| TextMuted | SurfaceAlt | 6.5 | 7.0 |
| OnPrimary | Primary | 5.5 | 9.4 |
| OnPrimary | PrimaryHover | 7.5 | 10.7 |
| OnSelected | Selected | 6.7 | 7.9 |
| Success | SuccessSoft | 6.2 | 8.2 |
| Warning | WarningSoft | 6.6 | 8.5 |
| Danger | DangerSoft | 6.9 | 7.9 |
| OnDanger | Danger | 8.3 | 10.3 |
| Info | InfoSoft | 7.1 | 7.9 |
| Danger | Surface | 8.3 | 8.9 |
| Primary | Surface | 5.5 | 8.6 |
| Edge | Surface | 3.7 | 4.3 |
| Edge | Background | 3.4 | 4.9 |
| PaperText | Paper | 17.6 | 17.6 |

- The app starts in Light. Each user's choice is saved with their login (`app_user.theme`). The login screen uses the last user's choice on that PC. **DEC-156:** at login the look on the screen stays (the look follows the PC); the button still saves the choice on the current user.
- When Windows High Contrast is on, use the Windows system colours instead.
- **Paper is always white.** Receipts, certificates, report cards, PDFs and their previews use black text on white in both themes.
- **School colour later:** only `Primary`, `OnPrimary`, `Selected` and `OnSelected` may change. The app refuses a colour below 4.5 contrast.

## 4. Type

| Use | Font | Size and weight |
|---|---|---|
| Page title | Inter | 22, bold |
| Section title | Inter | 16, semibold |
| Body, table rows, buttons | Inter | 15, regular. Buttons are semibold |
| Labels, table headings, hints | Inter | 13, regular. Headings are semibold |
| Big numbers | Inter | 24, bold |
| Hindi on screen | Noto Sans Devanagari | Same sizes, with line height at least 1.5 |
| Everything printed | Noto Sans and Noto Sans Devanagari | See section 10 |

- All fonts are inside the app. Sizes are in WPF units, which equal pixels at 100% scaling. Nothing is smaller than 13.
- Numbers in tables use equal-width digits and are right-aligned.

## 5. Spacing and shape

| Item | Value |
|---|---|
| Spacing steps | 4, 8, 12, 16, 24 |
| Page padding | 16 |
| Corners | 8. Small table inputs use 6. Pills are fully round |
| Border | 1, `Line` for cards and `Edge` for inputs |
| Shadow | None, except one soft shadow on the drawer, pop-ups and menus |
| Input and button height | 40. The main button is 42. Amount received is 48 |
| Table row | 42 in lists. 31 in the fee breakdown |
| Click target | At least 32 x 32 |
| Icons | Line icons, 18, stroke 1.8, drawn as XAML paths. Sources must be MIT licensed |

## 6. Parts used everywhere

**Buttons:** Main (filled `Primary`, one on each screen), Second (outlined), Quiet (text only), Danger (filled `Danger`, only inside a confirmation).

**Inputs**
- The label is always above the box. A placeholder is only an example, never the label.
- Required fields are not starred. Optional ones say "(optional)".
- Errors appear under the box when the user leaves it, and again on Save. The first wrong box gets the cursor.
- Money boxes accept digits, commas and ₹. Anything else is refused with the message, never silently removed. They format when the user leaves the box.
- Commas must be in a sensible place (DEC-28). The last group has exactly three digits, middle groups have two or three, and the first has one to three. 4000, 4,000, 2,16,400 and 216,400 are accepted. 4,50, 4000,50, 40,00 and 4,,000 are refused with "Enter whole rupees only, like 4000."
- Dates can be typed as 24/12/2026 or picked from a calendar. This works the same on every PC, whatever its Windows region is (DEC-29).
- Outside date boxes, write every date, time and amount with `IndianFormat`: 24 Dec 2026, 1:05 PM, ₹2,16,400. Never use the PC's own format or `StringFormat` for these (RULE-23, DEC-29).

**Status pills:** soft tinted background, icon and word.

| Pill | Colour | Icon |
|---|---|---|
| Paid, Present, Cleared, Pass | Success | Tick |
| Part paid, Late, Half day, Pending | Warning | Clock |
| Overdue, Absent, Bounced, Fail | Danger | Exclamation |
| Not due yet, Due today, Leave, Holiday, Draft | Info | Dot |
| Cancelled, Left | Neutral | Line |

**Tables:** 50 rows on a page, headings that stay in view, sorting by clicking a heading, and a total row for money. Long names are cut with "..." and shown in full on hover. Lists load only the rows in view.

**Side drawer:** 430 wide, from the right, with the list still visible. Esc closes it. If something was changed, ask "Leave without saving?" with **Keep editing** and **Leave**.

**Confirmations:** only for things that are hard to undo. The button says what it does, such as "Cancel receipt", never "Yes" or "OK".

**Messages:** a success bar at the top of the page that stays until the next action. Problems use the danger bar. Nothing disappears on its own before it is read.

**Waiting:** nothing for the first 0.3 seconds. After that, "Loading students..." in place of the table. The app never freezes.

**Asking for the principal:** a small box titled "Principal's approval needed" with username, password and reason. It is used for limits, and does not log the clerk out.

## 7. The four page patterns

| Pattern | Layout | Used by |
|---|---|---|
| **List** | Filters in one row, the table, then the footer. Clicking a row opens the drawer or page | Students, receipts, expenses, staff |
| **Drawer** | One column of fields, buttons at the bottom | Quick views and short edits |
| **Work page** | Full page, sections in cards, fixed footer | Collect Fee, New Admission, Marks, Payroll, Setup |
| **Report** | Choices on the left (260 wide), white preview on the right, then Print, PDF and Excel | All reports, report cards, certificates |

**Words in lists and boxes (DEC-37):** "Previous", "Next", "1 to 50 of 120", "Total", "Close", "Approve", "Cancel", "Enter a reason." and "Only the principal can approve this."

**Every List page** also has:
- **Empty:** one friendly line and a button, such as "No students yet" with **Add student** and **Import from Excel**.
- **No match:** "Nothing matches these filters" with **Clear filters**.
- **Error:** "The list could not be loaded. Your data is safe. Try again." with **Try again**.
- **Excel** and **Print** buttons, if the role allows exporting.

## 8. Keyboard

| Key | What it does |
|---|---|
| Ctrl+K | Search students, receipts and screens |
| Ctrl+S | The main button, when it is on |
| Ctrl+N | New item on this page |
| Ctrl+P | Print |
| Alt+F | Collect Fee, from anywhere |
| Ctrl+L | Lock |
| Esc | Close the drawer, pop-up, search or opened menu |
| Tab, Shift+Tab | Next and previous box, in reading order |
| Enter | Next box in a form. Presses the button when one is focused. It never saves money by accident |
| Up, Down | Move in tables and lists |
| Left, Right, then Enter or Space | On a table's headings: move between them, then sort. The headings are one Tab stop before the rows (DEC-38) |
| F1 | Short help for this page |

The box in use always has a clear 2-wide `Primary` outline. When a button is switched off while the app works, the keyboard goes to the next sensible box or button when the work ends (DEC-48). The boxes that belong to the button are off while it saves (DEC-52).

**The five daily jobs, counted from Home**

| Job | Steps |
|---|---|
| Collect a fee and print | Type the name in search and press Enter, type the amount, press Ctrl+S |
| Mark attendance | Click Mark attendance, click the exceptions, Save |
| Find a student | Ctrl+K, type, Enter |
| Admit a student | Click New admission, fill the form, Save |
| See unpaid fees | Click Unpaid fees |

## 9. Screens

Roles: **P** Principal, **AD** Admin, **AC** Accountant, **AM** Admission Clerk, **R** Receptionist, **T** Teacher. The full table is in ARCHITECTURE.md, section 8. A screen a role cannot use is not shown in its menu.

### Starting and logging in

#### UI-01 Login
- **Who:** everyone. **Purpose:** log in with username and password.
- **Layout:** a 400-wide card in the centre with the school's logo and name, Username, Password with a show button, and **Log in**. "Forgot password?" is below.
- **Messages:** "Username or password is wrong." It never says which one. After 5 mistakes: "Too many tries. Wait 1 minute."
- **First login:** the user must choose their own password and a PIN.
- **Try Practice mode (DEC-100):** a quiet button below the card, shown when the school is set up. It opens the practice school, which has its own logins and a bold PRACTICE bar. It never shows or changes the real data.
- **Unlock this PC (DEC-41):** the same card, shown before login when this Windows user has no working key copy, or the data cannot be unlocked. One box, "Backup password or Recovery Key", and **Unlock**. Above it is the message from ARCHITECTURE.md section 6. A wrong answer says "That password or Recovery Key is not right." After a right answer, the login shows.

#### UI-02 Lock screen
- **Who:** the logged-in user. **Purpose:** unlock with a PIN.
- **Layout:** the name and 4 to 6 PIN dots. "Use password" and "Log in as someone else" are below. The page behind is fully hidden.
- **Messages:** "Wrong PIN. 3 tries left." After 5: "Please enter your password."
- **Log in as someone else:** warns if there is unsaved work.

#### UI-03 Setup wizard
- **Who:** the first user, once. **Purpose:** be ready to collect fees in under 10 minutes.
- **Layout:** steps on the left, one step on the right, **Back** and **Next** in the footer. Each step saves, so a power cut loses nothing.

| Step | Fields and defaults |
|---|---|
| 1. Licence | Licence key and school name. Or **Try Practice mode**. Or **Restore a backup**, for a school moving to a new PC (DEC-36) |
| 2. School | Address, phone, board, registration number, GSTIN (optional), logo (optional) |
| 3. Years | School year start month (April), current year (worked out from today), "Fees start from" (this month). Under it: "Enter anything unpaid from before this month as previous dues." |
| 4. Principal | Name, username, password, PIN |
| 5. Safety | Backup password, backup folder, then print the two codes. The principal types back 6 characters of the Recovery Key. A reminder says: "Keep a Windows login password switched on for this PC. Without it, a stolen PC can be opened." |
| 6. Classes | Tick classes, and set the number of sections (1) |
| 7. Fees | Fee types in order, amounts for each class, how often, due day (10) |
| 8. Payments | Auto-fill mode (A), late fine (none), accountant's limit (₹0) |
| 9. Printing | A4 or 80mm, choose the printer, **Print a test page** |
| 10. Finish | **Import students**, **Add a student** or **Go to Home** |

- Steps 6 to 9 can be skipped. Home then shows a "Finish setup" card.
- **Start setup again** is on the login that setup shows, only until step 5 is finished (DEC-76).

#### UI-04 Forgot password
- **Principal:** enter the Password reset code, then a new password. A new code is printed.
- **Everyone else:** "Ask the principal to reset your password."
- **Messages:** "This code is wrong or already used."

### Home (changes by role)

#### UI-05 Home, Accountant
```
| Good morning, Anita                               [Search... Ctrl K] |
| [ Collect fee ]  [ Unpaid fees ]  [ Add expense ]  [ Count cash ]    |
| Collected today   Cash in hand    Cheques waiting   Unpaid now       |
| ₹48,250           ₹31,400         3  (₹12,600)      ₹2,16,400        |
| Today's receipts                                       [See all]     |
| No.  Time  Student  Class  Amount  Paid by  Status                   |
```

#### UI-06 Home, Principal
- Three numbers: collected today, collected this month, students present today. Then the **Staff today** card (stage 3, TASK-085): date and time, a line about the machine, five counts (Present, Late, On leave, Not arrived yet, Absent) that filter the list, and a table of name with shift, In, Out and a status chip with an icon and a word. The first three rows follow `home.staff_today_order`. **See all staff** opens the Today tab of UI-27. Without a machine the card uses hand marks only.
- One bar chart: money collected each day for the last 14 days, with the numbers on hover and as a small table for keyboard users.
- **Staff today order:** the list follows the setting `home.staff_today_order`; the default is problems first. The words here win over the approved pictures (`docs/approved/task-085/`), which show present staff first only as a sample.
- **Not known (DEC-133):** a person with no punch and no hand mark, while the machine could not be read in time, shows a grey chip with the words "Not known" (with an icon). They are not counted in the five boxes and are not shown as Absent. The list can show them under "All" only. Off today staff are listed but not counted; a half-day hand mark counts as Present with the note "Half day" (DEC-131).
- **Needs you:** approvals, results to finalise, old backups, cash gaps, late punches to approve (TASK-086). Each has a button.

#### UI-07 Home, Teacher
- The teacher's classes as cards: "Class 8 A, 42 students. Attendance not marked" with **Mark attendance** and **Enter marks**. No fees and no salaries anywhere.

#### UI-08 Home, Admission Clerk and Receptionist
- Admission Clerk: **New admission**, **Import students**, **Certificates**, and the last 10 admissions.
- Receptionist: a large student search, **Staff attendance**, and today's absent students with parents' phones.

- Admin (DEC-157): a plain page with no money anywhere: a greeting, buttons only to the pages this admin may open, the backup status with a link to Backup, and the last 10 audit entries (user, time, kind of change) without money values.
- Tabs that wrap onto a second row (DEC-155) keep at least 8 units between tabs on a row and 6 between rows.

#### UI-09 Quick search (Ctrl+K)
- A box at the top centre, 640 wide. Results come in groups: Students, Receipts, Screens. At most 8 in each group.
- Each student shows name, Hindi name, admission number, class and parent's phone. Enter opens it. For the accountant, Ctrl+Enter opens Collect Fee.
- **Empty:** "Type a name, admission number, phone or receipt number."
- Teachers find only their own students. Receipts appear only for roles that can see fees.

### Students

#### UI-10 Students
- **Who:** all roles. Teachers see their own classes. **Pattern:** List.
- **Filters:** class, section, status (Active), and a name box.
- **Columns:** admission no., name, class, roll no., parent, phone, status.
- **Buttons:** **New admission** (P, AD, AM), **Import**, **Excel**, **Print**.
- **Row click:** a drawer with the photo, main details, **Open profile** and, for P and AC, **Collect fee**.

#### UI-11 Student profile
- **Who:** all roles, limited by role. **Pattern:** full page with tabs.
- **Tabs:** Details, Fees (P, AC), Attendance, Results, Documents, Certificates, History (P, AD).
- **Fees tab:** every due with its status, all receipts, discounts, and **Collect fee**, **Add discount**, **Opt out of a fee** and **Undo opt-out** (both P only, DEC-61). **Previous dues (DEC-102):** shows the amount, with **Edit** for the principal only, while no money is paid towards it. **Remove fine (DEC-102):** on an unpaid late fine, for P, and for AC up to the limit in Settings. A drawer asks for the amount and a reason. Above the limit, the principal enters their password in the same drawer, as for **Add discount** (RULE-03, BUG-226). The limit counts discounts and removed fines together, for each student and school year.
- **Details tab:** has a **Brothers and sisters** list with **Link** and **Remove** (P, AD, AM, DEC-75).
- **Edits** open in the drawer. **Buttons:** **Edit**, **Change section**, **Mark as left** (asks for a date and reason, and shows unpaid fees), and **Take back** for a student who left this school year (P, AD, DEC-68).

#### UI-12 New admission
- **Who:** P, AD, AM. **Pattern:** Work page, four cards on one scrolling page.

| Card | Fields |
|---|---|
| Student | Full name, Hindi name (optional), date of birth, gender, category, blood group, address (DEC-71), SRN/APAAR ID, photo (all optional from category on) |
| Parents | Father, mother or guardian: name, phone, occupation. At least one name and phone. "Main contact" is chosen, and must have a phone |
| Class | Admission number (filled in), admission date (today), class, section, stream, optional subjects, previous school |
| Fees | The year's fees for this class, brothers and sisters found by phone, bus stop, first due date |

- **Possible duplicate:** a warning bar with the matching student and **Open** or **Continue anyway**.
- **Fees start line (DEC-101, DEC-108):** shown under the Fees card only when the month the fees really start is after the admission month. That month is the later of the school's start month and the first month of the current school year. It reads "Fees start from <month>, the month this school began using the program. Anything owed before that is entered as previous dues." when the start month decides, and "Fees start from <month>, the start of this school year. Anything owed before that is entered as previous dues." when the school year decides. It follows the date and the class at once, and it goes away when the section is empty.
- **Messages:** "Enter the student's name", "Date of birth cannot be in the future", "Enter a 10-digit phone number".
- **Save:** goes to a success page with **Collect fee**, **Add another** and **Open profile**.

#### UI-13 Import students
- **Who:** P, AD, AM. **Steps:** download the sheet, choose the filled file, check, import.
- **Check page:** "212 ready, 6 need fixing". The problem rows show the row number and a plain reason. **Save problem rows to Excel** lets staff fix only those.
- **Brothers and sisters (DEC-75):** groups with the same parent phone, each with a tick box, and **Tick all**. Nothing is ticked at first. **Tick all** leaves out groups of more than 6 students and says so (DEC-78).
- **Main button:** "Import 212 students". Off when nothing is ready.

### Fees

**The Fees page has tabs in its title line (DEC-79):** Collect fee (first), Receipts, Cheques, Unpaid fees. A tab is shown when its ticket is built.

#### UI-14 Collect Fee
- **Who:** P and AC. **Purpose:** take one payment and print a receipt. **Rules:** RULE-01, RULE-22, RULE-27.

```
| Collect fee                                       [Search... Ctrl K]    |
| +---------------------------------------------+ +---------------------+ |
| | Student  [Asha Verma (1042), 8 A]  Due ₹4,800| | Receipt preview    | |
| | Amount received [ 4,000 ] [Fill ₹4,800]      | | (always white)     | |
| | Paid by [Cash][UPI][Cheque][Card][Bank]      | |                    | |
| | [ ] Also pay January   Reference [        ]  | | Sunrise School     | |
| +---------------------------------------------+ | Receipt no. ...     | |
| Fee       Due   Auto-allocated  Remaining Status| Tuition      2,500  | |
| December  4,800      4,000          800 Part paid| Transport   1,200  | |
|  Tuition  2,500      2,500            0 Paid    | Exam          300  | |
|  ...                                            | Total       ₹4,000 | |
| How it was split: Priority order. Late fine last.+---------------------+|
|-------------------------------------------------------------------------|
| Balanced: ₹4,000 / ₹4,000 ✓     [Change split (principal only)] [Save and print] |
```

- **Width at 1366 with the sidebar open:** main column 798, gap 16, receipt 316, page padding 16 each side.
- **Paid by:** five buttons of about equal width. The row gets the full width of the card, so each button is at least 120 wide at 1366 x 720 with the sidebar open; at 125% scaling each is at least 100. In a narrow window each is at least 85 wide and its text is never cut; where five do not fit beside each other (a window of about 546 wide) they stand in two rows. When the page is narrower than 960 the receipt goes under the form, and below 640 the Status column hides (BUG-771, BUG-852; the widths are those of the page, not of the window). They act as one group, and the arrow keys move between them.
- **Nothing is squeezed.** The left column (student card, messages, fee table, note) scrolls as one area. The fee table always shows all its rows and has no scroll bar of its own. The receipt has its own scroll. The footer stays in place.
- **Reason box:** one line, 40 high, right above the footer: label on the left, box on the right. It does not scroll (DEC-82). It shows only during an override.
- **Messages** use one line under the student card.

| Field | Default | Rule and message |
|---|---|---|
| Student | From search | Search by name, number or phone |
| Amount received | Empty, with the cursor in it | "Enter whole rupees only, like 4000." or "₹9,000 is more than the ₹4,800 that can be paid now." |
| Paid by | Cash | One of five |
| Reference | Off for cash | Label changes: UPI reference, Cheque number, Card reference, UTR number. All optional |
| Also pay (month) | Off | "January can only be paid in full, after everything due." |
| Reason | Hidden | "Enter a reason for changing the split." |

- **Tab order:** student, amount, Fill, Paid by, reference, future months, override, Save.
- **Clerk:** the split boxes are plain text, and the override button shows a lock.
- **Principal's override:** the regular heads of the part-paid month become boxes. **Undo change** goes back.
- **Change date:** a small link beside today's date. It asks for an earlier date and a reason, and needs the principal's approval (DEC-70).
- **Wrong clock:** "This PC's date looks wrong. Please check it before continuing." Save is off. **The date is right** opens the principal's approval box (RULE-23, DEC-39).
- **Nothing owed:** "Asha Verma has no unpaid fees" with the option to pay future months.
- **After saving:** the page shows the receipt number with **Print again** and **Next student**. The amount cannot be sent twice.
- **Print:** see section 10.

#### UI-15 Unpaid fees
- **Who:** P and AC. **Pattern:** List, loaded in the background.
- **Filters:** class, days late, smallest amount. **Columns:** tick box, student, class, phone, oldest due date, days late, total due.
- **Buttons:** **Print reminder slips**, **Excel phone list**, and **Collect** on each row.
- **Empty:** "Nobody owes fees. Well done!"

#### UI-16 Receipts
- **Who:** P and AC. **Pattern:** List. **Filters:** dates (today), paid by, status, number or name.
- **Columns:** number, date, student, class, amount, paid by, status, collected by.
- **Drawer:** the exact lines, status history, **Print again**, **Cancel receipt**, **Refund** (P).
- **Cancel receipt:** asks for a reason and says "₹4,000 will become unpaid again. The receipt stays on record."

#### UI-17 Cheques
- **Who:** P and AC. **Pattern:** List, showing Pending first. **Columns:** cheque number, received on, student, amount, days waiting, status.
- **Buttons on a row:** **Cleared** and **Bounced**. Bounced lists the dues that will reopen and the bounce charge.

#### UI-18 Refund
- **Who:** P. **Pattern:** Work page. Shows the receipt's lines with a refund box for each, "Fee cancelled" or "Due again", mode, reference and reason. With "Due again" and a late fine in the school's settings, it says that a late fine can be added (DEC-87).
- **Main button:** "Refund ₹500 and print". It asks once before saving, because a refund cannot be undone (DEC-83).

#### UI-19 Discounts
- **Who:** P and AC. **Pattern:** Drawer from the student's Fees tab.
- **Fields:** fee type, percentage or rupees, from month, to month, reason. It shows the new amount and "₹1,500 of ₹2,000 limit used".
- **Over the limit:** the principal's approval box opens.
- **On the Fees tab,** each discount has **End discount** (P, AC) and **Cancel discount** (P). Both ask for a reason and show what the student will owe (DEC-67).

#### UI-20 Fee setup
- **Who:** P edits, AC views. **Tabs:** Fee types (drag or use the arrows to set priority), Class amounts, Sibling discount, Late fine, Other rules.
- **Other rules (DEC-53):** mid-year joiners pay from the joining month or for the full year, the accountant's limit, and the bounce charge.
- **Fee types (DEC-53):** Previous dues, Late fine and Bounce charge are fixed. Transport can be moved but has no column in Class amounts.
- **Class amounts:** a grid of classes and fee types. **Copy from last year** and **Copy to other classes**.
- **Before saving a change:** "This changes 1,240 unbilled fees. Billed fees stay the same." If fees are missing, it adds "It also makes 40 new fees." (DEC-61)

#### UI-21 Auto-fill settings
- **Who:** P edits, AC views.
```
| How should one payment be split?                                  |
| (o) A. Priority order    Fill Tuition first, then the next        |
| ( ) B. Proportional      Share by what is owed                    |
| ( ) C. School percentages                                         |
|       Tuition [50]%  Transport [25]%  Exam [15]%  Others [10]%    |
|       Total 100% ✓                                                |
| Try it: amount [4,000]  -> Tuition 2,000 | Transport 1,000 | ...  |
```
- **Message:** "The percentages add up to 95%. They must total 100%." Save is off until they do.
- **Note shown:** "This affects new receipts only."

### Daily book

#### UI-22 Daily book
- **Who:** P and AC. **Layout:** the date with arrows, money in on the left, money out on the right, totals below.
- **Totals:** opening cash, cash in, cash out, expected cash. Then UPI, card and bank, each with received, paid out and net (DEC-94), and cleared cheques, and pending cheques on their own.
- **Buttons:** **Add expense**, **Cash to bank**, **Count cash**, **Print**.

#### UI-23 Expense and cash to bank
- **Pattern:** Drawer. Expense fields: date (today), category, paid to, amount, paid by, reference, note. Cash fields: kind, amount, note.

#### UI-24 Count cash
- **Pattern:** Drawer. A box for the number of each note (500, 200, 100, 50, 20, 10) and coins, or type the total.
- Shows expected, counted and the gap. A gap needs a note. **Main button:** "Close the day".

### Attendance

#### UI-25 Mark attendance
- **Who:** P, AD, and T for own classes. **Pattern:** Work page.
- **Layout:** class and date at the top. One row for each student: roll no., name, and five buttons (Present, Absent, Late, Half day, Leave). Everyone starts as Present.
- **Keyboard:** Up and Down move, and P, A, L, H and V set the mark.
- **Footer:** "38 present, 3 absent, 1 late" and **Save**.
- **Messages:** "Today is a holiday: Christmas." or "This date is more than 7 days old. Ask the principal."

#### UI-26 Attendance register
- **Pattern:** Report. A month grid for one class with totals and percentages. A4 landscape.

#### UI-27 Staff attendance
- **Who:** P, AD, AC and R. **Layout:** a list for one date with first in, last out, hours, status and source.
- **Needs review** is always at the top, with the reason and a quick fix.
- **Buttons:** **Import punches**, **Get from machine** (stage 3), **Finalise day**. Stage 3 adds a **Today** tab (the full Staff today list) and a **Review** list for bad dates and unmatched IDs.

#### UI-28 Import punches
- **Steps:** choose the machine and file, check, import. No machine preset exists; the school chooses its own column profile (DEC-124).
- **Other machines:** match columns once and save it as a profile.
- **Check page:** new punches, already imported, unknown IDs and unreadable rows.
- **Unknown ID:** "ID 27 is not matched to anyone" with a staff picker.

#### UI-29 Machines and shifts
- **Who:** P and AD. **Tabs:** Machines (name, type, IP address, port, **Test connection**), Shifts (name, start, end, grace, half-day limit, double-tap minutes, days off), Staff shifts.
- **Who can add leave:** a choice box in the same section (Principal only, Principal and Admin, or all office staff), changed by the Principal only (`staff.leave_by`, DEC-112).
- **Machine fields (stage 3, TASK-078):** adapter, address, port, machine number, check minutes, on or off, last read and result. **Fix Clock** (P, AD) is next to **Test connection**.
- **Connection failed:** "The machine did not answer. Check that it is on and connected. You can import a file instead."

### Exams

#### UI-30 Exam setup
- **Who:** P and AD. **Layout:** exams on the left. On the right, for each class: share, subjects, maximum marks, pass marks and dates.
- **Share total:** "Class 8 shares total 90%. They must total 100% before results are finalised."

#### UI-31 Marks entry
- **Who:** P, AD, and T for own subjects. **Pattern:** Work page.
- **Layout:** choose the exam, class and subject. Then a grid of roll no., name, marks, and Absent or Medical.
- Enter moves down. Marks save as each row is left, with "Saved 10:42 AM" in the footer.
- **Message:** "The maximum is 80." A blank is shown as "Not entered".

#### UI-32 Results and moving up
- **Who:** P. AD can view. **Steps:** check for missing marks, view results, decide, finalise.
- **Columns:** name, overall %, grade, result, suggestion, decision, unpaid fees.
- **Main button:** "Finalise Class 8 A". It is off while anything is missing and lists what is missing.

#### UI-33 Report cards
- **Who:** P, AD, and T for own classes. **Pattern:** Report. Choose the class, the students and the exam. Remarks can be typed beside the preview.
- **Exam choice (DEC-126):** the chosen exam is always a column, also with a share of 0. While some marks of the chosen exam or its parts are still missing, the card leaves out the result line and shows for each subject the percentage of the exams that have marks, with a note "Not all marks are in yet". Only a finalised class shows totals, grade and result. Students are found by enrolment, never by name (two students can have the same name). Preview is black on white in both themes.

### Certificates

#### UI-34 Certificates
- **Who:** P, AD, AM. **Pattern:** Report. Choose the kind and student, then fill in the reason, conduct and date.
- **Transfer Certificate with unpaid fees:** "Asha Verma owes ₹2,300. Only the principal can continue."
- **Issued tab:** a list with **Print duplicate** and **Cancel**.
- **Look tab (P only, stage 3, TASK-081):** four choices with a small picture each: the standard design, two more ready designs, or the school's own letterhead (**Choose picture...** and the space kept empty at the top and bottom, shown in grey). **Preview** and **Print test page** use made-up details (DEC-121).

#### UI-35 Student ID cards
- **Pattern:** Report. Choose a class or students. 10 cards on each A4 page, 85.6 x 54 mm (TASK-068; TASK-088 changes this to 9 upright cards of 54 x 85.6 mm with a 4 mm gap, and the old landscape card goes away). Students with no photo are listed first.
- **Preview, styles and houses (stage 3, TASK-088):** the preview of the first selected card comes with TASK-088 (DEC-125); TASK-068 has none. TASK-088 also adds the style and colour choice and the list "Check these before printing" (card address flagged); TASK-089 adds **Export for printer** (class-wise PDFs). Pictures and sizes: `docs/approved/task-088/`.

### Transport (stage 3)

#### UI-36 Transport
- **Who:** P and AD. AC and R can view. **Tabs:** Routes and stops (with fees), Vehicles, Students.
- **Students tab:** pick a route to see each stop's students and "32 of 40 seats".

### Staff and payroll

#### UI-37 Staff
- **Who:** P and AD. AC can view job and bank details. Only P changes the bank and tax numbers, and AD never sees them (DEC-114). **Pattern:** List with a profile drawer that has tabs along the top (DEC-114).
- **Tabs:** Details, Salary (P, AC), Attendance, Leave, Advances (P, AC), Payslips (P, AC). Stage 2 builds Details and Leave. The other tabs are added in the same drawer later.
- **Login column and linking a login:** P sees every login. AD sees only the logins that AD may manage on the Users screen. AC sees no login column, because AC has no access to Users (DEC-114).
- **Staff who have left:** the details are read-only. The bank and tax boxes of a left staff member can still be changed by P, with their own **Save** button, so the final salary reaches the right account (DEC-112).

#### UI-38 Salary setup
- **Who:** P. AC views. The list of salary parts with kind, calculation, and "reduces with absence".

#### UI-39 Payroll run (stage 3)
- **Who:** AC prepares, P finalises. **Steps:** check attendance, review salaries, finalise, pay and print.
- **Columns:** name, payable days, earnings, deductions, advance, net pay. Clicking a row shows every line.
- **Blocked:** "3 days are not finalised for 2 staff" with links.

### Reports and safety

#### UI-40 Reports
- **Layout:** a page of links in groups. Each opens the Report pattern.

| Group | Reports |
|---|---|
| Fees | Daily collection, collection by fee type, unpaid fees, discounts and removed fines by staff member, cancelled receipts, refunds, cheques |
| Money | Daily book, expenses by category |
| Students | Class list, admissions, students who left, birthdays |
| Attendance | Monthly register, low attendance, staff monthly |
| Exams | Class result sheet, subject averages |
| Staff | Salary register, advances |

- Money reports can be for a financial year or a school year, and say which on the page.

#### UI-41 Backup
- **Who:** P and AD. **Shows:** last backup, next backup, last USB copy, and the list of backups.
- **Buttons:** **Back up now**, **Copy to USB**, **Restore** (P), **Check history**, **New Recovery Key** (P).
- **Restore:** pick a file, enter the backup password or Recovery Key, see the school name and date inside it, then type RESTORE. The current data is saved first.
- **Before login:** the same restore steps open from step 1 of setup, or from the damaged-data message. They are never offered while the data is healthy (DEC-36).
- **Messages:** "This backup is damaged and cannot be used. Your current data has not changed."

#### UI-42 Settings
- **Who:** P. AD can change the items marked A in BUSINESS_RULES.md section 12. AC sees only the Fees section, and cannot change it (DEC-53).
- **Sections:** School, Classes and subjects, Calendar and holidays, Fees (UI-20, UI-21), Security, Exams and grades, Staff attendance (UI-29), Printing, Backup, Licence.
- Each section is one form with its own **Save**. Every change is written to the history.
- **Classes and subjects:** each section and each subject has **Rename** and **Remove** (DEC-45). Remove asks first. If it is refused, the message says what still uses it.

#### UI-43 Users
- **Who:** P and AD. **Pattern:** List and drawer. Fields: name, username, role, linked staff member.
- **Opens from:** the last tab in Settings (DEC-56).
- **Buttons:** **Add user**, **Reset password**, **Switch off**, and **Switch on** for a switched-off user. The new password, also after **Switch on**, is shown once and must be changed at login.
- Only the principal can add or change a Principal or Admin.
- **Reset password** is off on a principal's own row, with "Use the Password reset code to change your own password." (DEC-33)

#### UI-44 History
- **Who:** P and AD. **Pattern:** List, read-only. A tab in Settings, just before Users. **Filters:** dates, user, type. A row opens the old and new values side by side. For money, salaries and settings marked P, an admin does not see the values (DEC-82).

#### UI-45 Start a new school year
- **Who:** P. **Steps:** dates, copy classes and sections, copy fee amounts, moving up (UI-32), check, start.
- Each step can be left and continued later. The new year becomes current only at the last step.
- **Moving up into a class with streams (DEC-130):** a student of a class without streams who goes to a class with streams (for example Class 10 to Class 11) has no stream yet. The step shows, for each such student, a choice of stream and section, and a choice for a whole section at once with changes for single students. Until each student has one, Check names the student and Start is refused.
- **Fee amounts (DEC-130):** the step "copy fee amounts" shows every copied fee line with its new amount (whole rupees) that the Principal may change before Start. Dates move by whole years. Nothing in the old year changes. After Start, DEC-53 applies as usual.

#### UI-46 About and problem report
- **Who:** everyone, from the info button in the top bar (DEC-44). Version, licence and **Save problem report**. It shows a list of what is inside before saving.

#### UI-47 Unexpected problem
- **Text:** "Something went wrong. Your saved records are safe. Error number 7F3A."
- **Buttons:** **Try again**, **Go to Home**, **Save problem report**. It never shows technical text.

## 10. Printing

**All paper:** white, black text, Noto Sans. Colour is never needed to understand a page, because the test printer prints only black.

#### A4 receipt
- Portrait, 10 mm margins. Two copies on one page, **School copy** above and **Parent copy** below, with a dotted cut line at the middle.
- **Order:** logo, school name (and Hindi name), address, phone, registration number and GSTIN if entered. Then receipt number, date, academic year (and financial year if different), student, class, admission number and parent.
- **Lines:** each month, then each head and amount, any GST, Round-off if used, **Total received**, amount in words, paid by, reference, **Balance still due**, collected by, signature.
- Up to 12 lines fit in each half. With more, each copy gets its own page.
- **Go by the real height, not only the line count.** If long names wrap and a copy no longer fits in half a page, each copy gets its own page. If one copy needs more than one page, repeat the heading, add "Page 1 of 2", and keep the total, amount in words, balance and signature together. When the fees of a month go on, repeat its name, such as "December (continued)" (DEC-77).
- Cheques say "Subject to cheque clearance". Cancelled receipts print CANCELLED across the page, and bounced ones BOUNCED (DEC-76).

#### 80mm thermal receipt
- Paper 80 mm, printed area 72 mm, which is 576 dots at 203 dpi. The length follows the content.
- One column, 9 pt text, 13 pt school name, black only with no grey. Same order as A4, without the logo unless a black and white one is set.
- Sent to the printer as a picture, so Hindi always prints.
- **Until a thermal printer is bought,** check it with the preview and by printing the picture at true size on A4.

#### Other pages

| Page | Paper |
|---|---|
| Report card | A4 portrait, one student on each page, 12 mm margins |
| Transfer, bonafide and character certificates | A4 portrait, 15 mm margins, optional border |
| ID cards | A4, 10 on a page, with cut marks |
| Reminder slips | A4, 3 on a page |
| Payslip | A4, 2 on a page |
| Lists and registers | A4. Landscape when there are more than 7 columns |

- **Long tables:** headings repeat on every page, a row is never cut in half, and money totals come at the end. Every page says "Page 2 of 5" and the date printed.
- **Paper size wrong:** warn before printing.

## 11. Words to use

| Use | Do not use |
|---|---|
| Collect fee | Payment transaction |
| Unpaid fees | Defaulters, receivables |
| Cancel receipt | Void |
| History | Audit log |
| Backup | Database dump |
| Could not save. Nothing was changed. | Exception, error 0x... |

## 12. Checklist for every screen

1. Fits 1366 x 720 with the sidebar open, and works at 1080 x 560 with the sidebar folded. Between 540 and 1080 wide (a half-screen snap) nothing is cut; the main pages fit without sideways scrolling (DEC-155) and the rest scroll sideways until they are changed; the TEST-200 shell check covers the bar, search, tabs and footer at 960, 768, 683, 640, 546, 540 and 1080 (DEC-151).
2. Works in Light and Dark, using colour names only.
3. Can be used with the keyboard alone, with a visible outline.
4. Has its empty, loading, error and success states.
5. Shows Hindi names without cutting off the marks above or below the letters.
6. Uses Indian number format.
7. Hides what the role may not see, and the action also checks the permission.
