# Database Schema

**Status:** Approved on 24 December 2026 (DEC-11).
**Size:** 73 tables (TBL-01 to TBL-73), 2 views, 94 indexes, 35 protection triggers.
**Ready-to-run copy:** `schema/0001_initial.sql` holds exactly the same commands.

## 1. How to read this file

- A *table* is like one sheet in a workbook. A *foreign key* is a link from a row in one table to a row in another.
- An *index* makes searching fast. A *trigger* is a rule the database enforces by itself.
- Every table is `STRICT`, so SQLite refuses the wrong kind of value, such as a decimal in a money column.

## 2. Rules for every table

| Topic | Rule |
|---|---|
| Money | Whole paise in an INTEGER column ending in `_paise`. Never REAL. ₹4,000 is stored as 400000 |
| Percentages | `_bp` columns hold hundredths of a percent, so 12.5% is 1250. `_x100` columns hold marks or percentages times 100 |
| Dates | TEXT as `YYYY-MM-DD`, using the PC's local date. Impossible dates are refused |
| Times saved by the app | TEXT in UTC, like `2026-12-24T09:00:00Z`. Screens show local time |
| Machine punches | Local time, exactly as the machine gave it |
| Yes or no | INTEGER 1 or 0 |
| Who and when | `created_at` and `created_by` are on every business table. Rows that can be edited also have `updated_at`, `updated_by` and `row_version` |
| Two people editing | An update must include `WHERE id = $id AND row_version = $version`, then add 1. If no row changes, show "Someone else changed this. Reload and try again." |
| Deleting | `ON DELETE RESTRICT` nearly everywhere. `CASCADE` is used only for the parts of a set-up item (grade bands, plan due dates, salary lines, section teachers) and draft payslip lines |
| Retired items | Set `is_active = 0`. They leave the pick lists but stay in old records |
| Commands | Always parameterized. Values are never joined into the SQL text |

## 3. Settings for every connection

Run these in this order each time the database is opened.

```sql
PRAGMA cipher = 'sqlcipher';
PRAGMA legacy = 4;
PRAGMA key = "x'<64 hex digits of the data key>'";
PRAGMA foreign_keys = ON;
PRAGMA busy_timeout = 5000;
PRAGMA journal_mode = WAL;
PRAGMA synchronous = FULL;
```

The key line is the only command built as text, because SQLite does not accept a parameter there. The app must check that the key is exactly 64 hex digits first, and must never log this command.

## 4. Numbers without duplicates or gaps

Receipt, refund, expense, certificate, payslip, staff and admission numbers all come from TBL-06.

1. Start the save with `BEGIN IMMEDIATE`, so nobody else can save at the same moment.
2. Read `next_number` for the series and scope, for example `RECEIPT` and `2026-27`. If the row is missing, add it with 1.
3. Add 1 to `next_number`.
4. Save the document with that number, its lines and its history row.
5. Commit everything together.

- If anything fails, all of it is undone, including the number. So there are no gaps.
- Cancelled and bounced documents keep their numbers.
- `UNIQUE` columns are a second guard against duplicates.
- `request_id` is a random ID made when the screen opens. A double click sends the same ID, so the second save is refused and the first receipt is shown.
- For series that do not restart, the scope is `ALL`. RECEIPT, REFUND and EXPENSE restart each April, so their scope is the financial year.

## 5. What a student owes

- `charge` (TBL-30) holds what is owed. `receipt_line` (TBL-34) holds what was paid. The balance is always worked out from these and is never stored separately, so it cannot drift.
- Use the view `v_charge_balance` for one student and `v_student_dues` for lists.
- Cancelling or bouncing a receipt changes only its status. Its lines stop counting, so exactly the dues it paid become unpaid again.
- **Refund, fee cancelled:** add the refund line, then add the same amount to `charge.credited_paise`.
- **Refund, due again:** add the refund line only.

## 6. How the main tables connect

```mermaid
erDiagram
  family ||--o{ student : "brothers and sisters"
  student ||--o{ guardian : has
  student ||--o{ enrolment : "one each year"
  academic_year ||--o{ class_section : has
  class_level ||--o{ class_section : has
  class_section ||--o{ enrolment : contains
  fee_head ||--o{ fee_plan : "priced in"
  fee_plan ||--o{ fee_plan_due : "due on"
  student ||--o{ charge : owes
  fee_plan_due ||--o{ charge : creates
  charge ||--o{ charge_adjustment : "discounts"
  student ||--o{ receipt : pays
  financial_year ||--o{ receipt : numbers
  receipt ||--|{ receipt_line : "split into"
  charge ||--o{ receipt_line : "paid by"
  receipt ||--o{ refund : "given back by"
  receipt_line ||--o{ refund_line : "given back by"
  receipt ||--o{ cheque_event : tracks
  attendance_register ||--|{ student_attendance : contains
  enrolment ||--o{ student_attendance : has
  attendance_machine ||--o{ raw_punches : records
  staff ||--o{ daily_staff_attendance : has
  staff ||--o{ payslip : receives
  payroll_run ||--|{ payslip : contains
  exam ||--|{ exam_class : "used by"
  exam_class ||--|{ exam_subject : has
  exam_subject ||--o{ mark : has
  enrolment ||--o{ mark : earns
  enrolment ||--o| final_result : gets
  student ||--o{ certificate : receives
  bus_route ||--|{ bus_stop : has
  bus_stop ||--o{ student_transport : serves
  app_user ||--o{ audit_log : writes
```

`raw_punches` has no direct link to `staff`. It is matched through `machine_user`, so unknown Machine User IDs can be kept.

## 7. Table list

| ID | Table | What it holds |
|---|---|---|
| TBL-01 | `schema_version` | One row for each upgrade script that has run. |
| TBL-02 | `school_profile` | The school's details. Exactly one row. |
| TBL-03 | `app_setting` | One row for each setting. The allowed keys are in BUSINESS_RULES.md, section 12. |
| TBL-04 | `academic_year` | School years, like 2026-27. |
| TBL-05 | `financial_year` | April to March years, used for receipt numbers and reports. |
| TBL-06 | `number_series` | The next number for each kind of document. |
| TBL-07 | `attachment` | Photos, logos and documents, kept inside the locked database. |
| TBL-08 | `audit_log` | The permanent history. Rows can only be added. |
| TBL-09 | `backup_log` | Every backup and restore attempt. |
| TBL-10 | `import_batch` | Every file imported. |
| TBL-11 | `app_user` | People who can log in. User 1 is "System" and can never log in. |
| TBL-12 | `recovery_code` | One-time codes that reset the principal's password. Only the hash is kept. |
| TBL-13 | `class_level` | Nursery to Class 12. Unused ones are hidden, not deleted. |
| TBL-14 | `stream` | Science, Commerce, Arts and so on. |
| TBL-15 | `class_section` | One section in one school year, like Class 8 A. |
| TBL-16 | `subject` | Subjects, and activities graded outside the main subjects. |
| TBL-17 | `class_subject` | Which subjects a class studies in a year. |
| TBL-18 | `section_teacher` | Extra teachers for a section. This decides which classes a teacher can open. |
| TBL-19 | `family` | Links brothers and sisters. |
| TBL-20 | `student` | One row for each student, kept forever. |
| TBL-21 | `guardian` | Parents and guardians. |
| TBL-22 | `student_document` | Birth certificate, old TC and similar papers. |
| TBL-23 | `enrolment` | A student in a class for one school year. |
| TBL-24 | `student_subject` | Optional subjects a student has chosen. |
| TBL-25 | `fee_head` | Fee types, in the school's priority order. |
| TBL-26 | `fee_plan` | What a class pays for one fee type in one year. |
| TBL-27 | `fee_plan_due` | Each due date in a plan. |
| TBL-28 | `fee_opt_out` | A fee type one student does not pay, such as Computer. |
| TBL-29 | `sibling_discount_rule` | Discount for the 2nd, 3rd and later child. |
| TBL-30 | `charge` | One amount a student owes: one fee type on one due date. |
| TBL-31 | `concession` | A standing manual discount for a student, such as a scholarship. |
| TBL-32 | `charge_adjustment` | Each manual discount or removed fine. These count towards the accountant's limit. |
| TBL-33 | `receipt` | One payment. Never deleted, and its numbers never change. |
| TBL-34 | `receipt_line` | The exact split, saved once. Reprints, refunds and bounces use these rows. |
| TBL-35 | `cheque_event` | Each change of a cheque's state. |
| TBL-36 | `refund` | Refund vouchers. |
| TBL-37 | `refund_line` | Which receipt lines the refund gives back. |
| TBL-38 | `expense_category` | Such as Electricity, Repairs and Stationery. |
| TBL-39 | `expense` | Money paid out. Cancelled, never deleted. |
| TBL-40 | `cash_movement` | Cash taken to the bank, or added to the cash box. |
| TBL-41 | `cash_day` | The daily cash count. |
| TBL-42 | `holiday` | Holidays, as a range of dates. |
| TBL-43 | `attendance_register` | Shows that a section was marked on a date. |
| TBL-44 | `student_attendance` | One student on one date. |
| TBL-45 | `shift_group` | Working hours for a group of staff. |
| TBL-46 | `staff_shift` | Which shift a staff member follows, from which date. |
| TBL-47 | `attendance_machine` | Each attendance machine. |
| TBL-48 | `machine_user` | Links a Machine User ID to a staff member. |
| TBL-49 | `raw_punches` | Every punch, exactly as the machine gave it. No fingerprint or face data. |
| TBL-50 | `daily_staff_attendance` | The worked-out or hand-marked result for each day. |
| TBL-51 | `staff_leave` | Approved leave. |
| TBL-52 | `grade_scale` | A named set of grades. |
| TBL-53 | `grade_band` | Each grade in a scale. Percentages are stored times 100. |
| TBL-54 | `exam` | An exam in a school year. |
| TBL-55 | `exam_class` | An exam for one class, with its share of the final result. |
| TBL-56 | `exam_subject` | Maximum and pass marks for a subject. Marks are stored times 100. |
| TBL-57 | `mark` | One student's marks in one paper. |
| TBL-58 | `activity_grade` | Grades for activities outside the main subjects. |
| TBL-59 | `report_remark` | The teacher's remark on a report card. |
| TBL-60 | `final_result` | The year's result and the principal's decision. |
| TBL-61 | `certificate` | Transfer, bonafide and character certificates. |
| TBL-62 | `vehicle` | School buses and vans. |
| TBL-63 | `bus_route` | A bus route. |
| TBL-64 | `bus_stop` | A stop and its monthly fee. |
| TBL-65 | `student_transport` | A student's stop, from one date to another. |
| TBL-66 | `staff` | Teachers and other staff, kept after they leave. |
| TBL-67 | `salary_component` | Parts of a salary, such as Basic, HRA and PF. |
| TBL-68 | `staff_salary` | A staff member's salary from a date. |
| TBL-69 | `staff_salary_line` | The amount or percentage for each part. |
| TBL-70 | `staff_advance` | Money given early and taken back from salary. |
| TBL-71 | `payroll_run` | One month's salaries. |
| TBL-72 | `payslip` | One staff member's salary for a month. |
| TBL-73 | `payslip_line` | Each earning, deduction and advance recovery on a payslip. |

## 8. Table definitions

## A. System and school

### TBL-01 `schema_version`

One row for each upgrade script that has run.

```sql
CREATE TABLE schema_version (
  version INTEGER PRIMARY KEY,
  name TEXT NOT NULL,
  script_sha256 TEXT NOT NULL,
  app_version TEXT NOT NULL,
  applied_at TEXT NOT NULL
) STRICT;
```

### TBL-02 `school_profile`

The school's details. Exactly one row.

```sql
CREATE TABLE school_profile (
  id INTEGER PRIMARY KEY CHECK (id = 1),
  name TEXT NOT NULL CHECK (length(trim(name)) > 0),
  name_hindi TEXT,
  address TEXT NOT NULL DEFAULT '',
  address_hindi TEXT,
  phone TEXT NOT NULL DEFAULT '',
  email TEXT,
  board TEXT,
  affiliation_no TEXT,
  udise_code TEXT,
  registration_no TEXT,
  gstin TEXT,
  logo_id INTEGER REFERENCES attachment(id) ON DELETE RESTRICT,
  signature_label TEXT NOT NULL DEFAULT 'Authorised signature',
  academic_start_month INTEGER NOT NULL DEFAULT 4 CHECK (academic_start_month BETWEEN 1 AND 12),
  licence_key TEXT,
  is_practice INTEGER NOT NULL DEFAULT 0 CHECK (is_practice IN (0,1)),
  setup_completed_at TEXT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
CREATE INDEX ix_school_profile_logo_id ON school_profile(logo_id);
```

### TBL-03 `app_setting`

One row for each setting. The allowed keys are in BUSINESS_RULES.md, section 12.

```sql
CREATE TABLE app_setting (
  key TEXT PRIMARY KEY,
  value TEXT NOT NULL,
  updated_at TEXT NOT NULL,
  updated_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT
) STRICT;
```

### TBL-04 `academic_year`

School years, like 2026-27.

```sql
CREATE TABLE academic_year (
  id INTEGER PRIMARY KEY,
  label TEXT NOT NULL UNIQUE,
  start_date TEXT NOT NULL CHECK (date(start_date) IS start_date),
  end_date TEXT NOT NULL CHECK (date(end_date) IS end_date),
  is_current INTEGER NOT NULL DEFAULT 0 CHECK (is_current IN (0,1)),
  is_closed INTEGER NOT NULL DEFAULT 0 CHECK (is_closed IN (0,1)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  CHECK (end_date > start_date)
) STRICT;
CREATE UNIQUE INDEX ux_academic_year_current ON academic_year(is_current) WHERE is_current = 1;
```

### TBL-05 `financial_year`

April to March years, used for receipt numbers and reports.

```sql
CREATE TABLE financial_year (
  id INTEGER PRIMARY KEY,
  label TEXT NOT NULL UNIQUE,
  start_date TEXT NOT NULL UNIQUE CHECK (date(start_date) IS start_date),
  end_date TEXT NOT NULL CHECK (date(end_date) IS end_date),
  is_closed INTEGER NOT NULL DEFAULT 0 CHECK (is_closed IN (0,1)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  CHECK (substr(start_date,6) = '04-01' AND substr(end_date,6) = '03-31')
) STRICT;
```

### TBL-06 `number_series`

The next number for each kind of document.

```sql
CREATE TABLE number_series (
  id INTEGER PRIMARY KEY,
  series TEXT NOT NULL CHECK (series IN ('ADMISSION','RECEIPT','REFUND','EXPENSE','PAYSLIP','TC','BONAFIDE','CHARACTER','STAFF')),
  scope TEXT NOT NULL,
  next_number INTEGER NOT NULL DEFAULT 1 CHECK (next_number >= 1),
  min_digits INTEGER NOT NULL DEFAULT 4 CHECK (min_digits BETWEEN 1 AND 8),
  UNIQUE (series, scope)
) STRICT;
```

### TBL-07 `attachment`

Photos, logos and documents, kept inside the locked database.

```sql
CREATE TABLE attachment (
  id INTEGER PRIMARY KEY,
  kind TEXT NOT NULL CHECK (kind IN ('PHOTO','LOGO','DOCUMENT')),
  file_name TEXT NOT NULL,
  mime_type TEXT NOT NULL CHECK (mime_type IN ('image/jpeg','image/png','application/pdf')),
  sha256 TEXT NOT NULL,
  content BLOB NOT NULL CHECK (length(content) <= 2097152),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT
) STRICT;
```

### TBL-08 `audit_log`

The permanent history. Rows can only be added.

```sql
CREATE TABLE audit_log (
  id INTEGER PRIMARY KEY,
  at TEXT NOT NULL,
  user_id INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  user_name TEXT NOT NULL,
  action TEXT NOT NULL,
  entity TEXT NOT NULL,
  entity_id INTEGER,
  reason TEXT,
  old_json TEXT,
  new_json TEXT,
  prev_hash TEXT NOT NULL,
  row_hash TEXT NOT NULL UNIQUE
) STRICT;
CREATE INDEX ix_audit_entity ON audit_log(entity, entity_id);
CREATE INDEX ix_audit_user_at ON audit_log(user_id, at);
```

### TBL-09 `backup_log`

Every backup and restore attempt.

```sql
CREATE TABLE backup_log (
  id INTEGER PRIMARY KEY,
  kind TEXT NOT NULL CHECK (kind IN ('DAILY','USB','MANUAL','PRE_UPDATE','PRE_RESTORE','RESTORE')),
  file_path TEXT NOT NULL,
  size_bytes INTEGER,
  sha256 TEXT,
  succeeded INTEGER NOT NULL CHECK (succeeded IN (0,1)),
  message TEXT,
  at TEXT NOT NULL,
  user_id INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT
) STRICT;
CREATE INDEX ix_backup_at ON backup_log(at);
```

### TBL-10 `import_batch`

Every file imported.

```sql
CREATE TABLE import_batch (
  id INTEGER PRIMARY KEY,
  kind TEXT NOT NULL CHECK (kind IN ('STUDENTS','PUNCHES')),
  file_name TEXT NOT NULL,
  file_sha256 TEXT NOT NULL,
  rows_total INTEGER NOT NULL,
  rows_added INTEGER NOT NULL,
  rows_skipped INTEGER NOT NULL,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  CHECK (rows_added + rows_skipped = rows_total)
) STRICT;
```

### Group B. Users

### TBL-11 `app_user`

People who can log in. User 1 is "System" and can never log in.

```sql
CREATE TABLE app_user (
  id INTEGER PRIMARY KEY,
  username TEXT NOT NULL COLLATE NOCASE UNIQUE,
  display_name TEXT NOT NULL,
  role TEXT NOT NULL CHECK (role IN ('SYSTEM','PRINCIPAL','ADMIN','ACCOUNTANT','ADMISSION','RECEPTION','TEACHER')),
  staff_id INTEGER UNIQUE REFERENCES staff(id) ON DELETE RESTRICT,
  password_hash TEXT,
  pin_hash TEXT,
  must_change_password INTEGER NOT NULL DEFAULT 1 CHECK (must_change_password IN (0,1)),
  failed_pin_count INTEGER NOT NULL DEFAULT 0,
  failed_password_count INTEGER NOT NULL DEFAULT 0,
  wait_until TEXT,
  theme TEXT NOT NULL DEFAULT 'LIGHT' CHECK (theme IN ('LIGHT','DARK')),
  sidebar_folded INTEGER NOT NULL DEFAULT 0 CHECK (sidebar_folded IN (0,1)),
  is_active INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0,1)),
  last_login_at TEXT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  CHECK (role = 'SYSTEM' OR password_hash IS NOT NULL)
) STRICT;
```

### TBL-12 `recovery_code`

One-time codes that reset the principal's password. Only the hash is kept.

```sql
CREATE TABLE recovery_code (
  id INTEGER PRIMARY KEY,
  code_hash TEXT NOT NULL,
  created_at TEXT NOT NULL,
  used_at TEXT,
  replaced_at TEXT
) STRICT;
CREATE UNIQUE INDEX ux_recovery_code_live ON recovery_code((used_at IS NULL)) WHERE used_at IS NULL AND replaced_at IS NULL;
```

### Group C. Classes and subjects

### TBL-13 `class_level`

Nursery to Class 12. Unused ones are hidden, not deleted.

```sql
CREATE TABLE class_level (
  id INTEGER PRIMARY KEY,
  name TEXT NOT NULL UNIQUE,
  sort_order INTEGER NOT NULL UNIQUE,
  result_style TEXT NOT NULL DEFAULT 'BOTH' CHECK (result_style IN ('MARKS','GRADES','BOTH')),
  is_active INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0,1)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
```

### TBL-14 `stream`

Science, Commerce, Arts and so on.

```sql
CREATE TABLE stream (
  id INTEGER PRIMARY KEY,
  name TEXT NOT NULL UNIQUE,
  is_active INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0,1)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
```

### TBL-15 `class_section`

One section in one school year, like Class 8 A.

```sql
CREATE TABLE class_section (
  id INTEGER PRIMARY KEY,
  academic_year_id INTEGER NOT NULL REFERENCES academic_year(id) ON DELETE RESTRICT,
  class_level_id INTEGER NOT NULL REFERENCES class_level(id) ON DELETE RESTRICT,
  stream_id INTEGER REFERENCES stream(id) ON DELETE RESTRICT,
  name TEXT NOT NULL,
  class_teacher_id INTEGER REFERENCES staff(id) ON DELETE RESTRICT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
CREATE UNIQUE INDEX ux_class_section ON class_section(academic_year_id, class_level_id, ifnull(stream_id,0), name);
CREATE INDEX ix_class_section_class_level_id ON class_section(class_level_id);
CREATE INDEX ix_class_section_stream_id ON class_section(stream_id);
CREATE INDEX ix_class_section_class_teacher_id ON class_section(class_teacher_id);
```

### TBL-16 `subject`

Subjects, and activities graded outside the main subjects.

```sql
CREATE TABLE subject (
  id INTEGER PRIMARY KEY,
  name TEXT NOT NULL UNIQUE,
  name_hindi TEXT,
  kind TEXT NOT NULL DEFAULT 'MAIN' CHECK (kind IN ('MAIN','ACTIVITY')),
  is_active INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0,1)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
```

### TBL-17 `class_subject`

Which subjects a class studies in a year.

```sql
CREATE TABLE class_subject (
  id INTEGER PRIMARY KEY,
  academic_year_id INTEGER NOT NULL REFERENCES academic_year(id) ON DELETE RESTRICT,
  class_level_id INTEGER NOT NULL REFERENCES class_level(id) ON DELETE RESTRICT,
  stream_id INTEGER REFERENCES stream(id) ON DELETE RESTRICT,
  subject_id INTEGER NOT NULL REFERENCES subject(id) ON DELETE RESTRICT,
  is_optional INTEGER NOT NULL DEFAULT 0 CHECK (is_optional IN (0,1)),
  sort_order INTEGER NOT NULL DEFAULT 0,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
CREATE UNIQUE INDEX ux_class_subject ON class_subject(academic_year_id, class_level_id, ifnull(stream_id,0), subject_id);
CREATE INDEX ix_class_subject_class_level_id ON class_subject(class_level_id);
CREATE INDEX ix_class_subject_stream_id ON class_subject(stream_id);
CREATE INDEX ix_class_subject_subject_id ON class_subject(subject_id);
```

### TBL-18 `section_teacher`

Extra teachers for a section. This decides which classes a teacher can open.

```sql
CREATE TABLE section_teacher (
  id INTEGER PRIMARY KEY,
  class_section_id INTEGER NOT NULL REFERENCES class_section(id) ON DELETE CASCADE,
  staff_id INTEGER NOT NULL REFERENCES staff(id) ON DELETE RESTRICT,
  subject_id INTEGER REFERENCES subject(id) ON DELETE RESTRICT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT
) STRICT;
CREATE UNIQUE INDEX ux_section_teacher ON section_teacher(class_section_id, staff_id, ifnull(subject_id,0));
CREATE INDEX ix_section_teacher_staff_id ON section_teacher(staff_id);
CREATE INDEX ix_section_teacher_subject_id ON section_teacher(subject_id);
```

### Group D. Students

### TBL-19 `family`

Links brothers and sisters.

```sql
CREATE TABLE family (
  id INTEGER PRIMARY KEY,
  label TEXT NOT NULL,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
```

### TBL-20 `student`

One row for each student, kept forever.

```sql
CREATE TABLE student (
  id INTEGER PRIMARY KEY,
  admission_no TEXT NOT NULL UNIQUE,
  family_id INTEGER REFERENCES family(id) ON DELETE RESTRICT,
  full_name TEXT NOT NULL CHECK (length(trim(full_name)) > 0),
  name_hindi TEXT,
  search_text TEXT NOT NULL,
  date_of_birth TEXT NOT NULL CHECK (date(date_of_birth) IS date_of_birth),
  gender TEXT NOT NULL CHECK (gender IN ('MALE','FEMALE','OTHER')),
  category TEXT,
  blood_group TEXT,
  srn_apaar_id TEXT,
  address TEXT NOT NULL DEFAULT '',
  previous_school TEXT,
  photo_id INTEGER REFERENCES attachment(id) ON DELETE RESTRICT,
  admission_date TEXT NOT NULL CHECK (date(admission_date) IS admission_date),
  status TEXT NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE','LEFT','PASSED_OUT')),
  left_on TEXT CHECK (date(left_on) IS left_on),
  left_reason TEXT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  CHECK ((status = 'ACTIVE') = (left_on IS NULL))
) STRICT;
CREATE INDEX ix_student_name ON student(full_name COLLATE NOCASE);
CREATE INDEX ix_student_dob ON student(date_of_birth);
CREATE INDEX ix_student_status ON student(status);
CREATE UNIQUE INDEX ux_student_srn ON student(srn_apaar_id) WHERE srn_apaar_id IS NOT NULL;
CREATE INDEX ix_student_family_id ON student(family_id);
CREATE INDEX ix_student_photo_id ON student(photo_id);
```

### TBL-21 `guardian`

Parents and guardians.

```sql
CREATE TABLE guardian (
  id INTEGER PRIMARY KEY,
  student_id INTEGER NOT NULL REFERENCES student(id) ON DELETE RESTRICT,
  relation TEXT NOT NULL CHECK (relation IN ('FATHER','MOTHER','GUARDIAN')),
  full_name TEXT NOT NULL,
  name_hindi TEXT,
  phone TEXT,
  phone_digits TEXT,
  email TEXT,
  occupation TEXT,
  is_primary INTEGER NOT NULL DEFAULT 0 CHECK (is_primary IN (0,1)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
CREATE UNIQUE INDEX ux_guardian_primary ON guardian(student_id) WHERE is_primary = 1;
CREATE INDEX ix_guardian_phone ON guardian(phone_digits);
```

### TBL-22 `student_document`

Birth certificate, old TC and similar papers.

```sql
CREATE TABLE student_document (
  id INTEGER PRIMARY KEY,
  student_id INTEGER NOT NULL REFERENCES student(id) ON DELETE RESTRICT,
  attachment_id INTEGER NOT NULL REFERENCES attachment(id) ON DELETE RESTRICT,
  title TEXT NOT NULL,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT
) STRICT;
CREATE INDEX ix_student_document_student_id ON student_document(student_id);
CREATE INDEX ix_student_document_attachment_id ON student_document(attachment_id);
```

### TBL-23 `enrolment`

A student in a class for one school year.

```sql
CREATE TABLE enrolment (
  id INTEGER PRIMARY KEY,
  student_id INTEGER NOT NULL REFERENCES student(id) ON DELETE RESTRICT,
  academic_year_id INTEGER NOT NULL REFERENCES academic_year(id) ON DELETE RESTRICT,
  class_section_id INTEGER NOT NULL REFERENCES class_section(id) ON DELETE RESTRICT,
  roll_no INTEGER CHECK (roll_no > 0),
  joined_on TEXT NOT NULL CHECK (date(joined_on) IS joined_on),
  left_on TEXT CHECK (date(left_on) IS left_on),
  is_new_admission INTEGER NOT NULL DEFAULT 0 CHECK (is_new_admission IN (0,1)),
  sibling_discount_until TEXT CHECK (date(sibling_discount_until) IS sibling_discount_until),
  outcome TEXT CHECK (outcome IN ('PROMOTED','REPEATED','LEFT','PASSED_OUT')),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  UNIQUE (student_id, academic_year_id)
) STRICT;
CREATE UNIQUE INDEX ux_enrolment_roll ON enrolment(class_section_id, roll_no) WHERE roll_no IS NOT NULL AND left_on IS NULL;
CREATE INDEX ix_enrolment_academic_year_id ON enrolment(academic_year_id);
```

### TBL-24 `student_subject`

Optional subjects a student has chosen.

```sql
CREATE TABLE student_subject (
  enrolment_id INTEGER NOT NULL REFERENCES enrolment(id) ON DELETE RESTRICT,
  class_subject_id INTEGER NOT NULL REFERENCES class_subject(id) ON DELETE RESTRICT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  PRIMARY KEY (enrolment_id, class_subject_id)
) STRICT;
CREATE INDEX ix_student_subject_class_subject_id ON student_subject(class_subject_id);
```

### Group E. Fees and receipts

### TBL-25 `fee_head`

Fee types, in the school's priority order.

```sql
CREATE TABLE fee_head (
  id INTEGER PRIMARY KEY,
  name TEXT NOT NULL UNIQUE,
  name_hindi TEXT,
  kind TEXT NOT NULL DEFAULT 'REGULAR' CHECK (kind IN ('REGULAR','TRANSPORT','PREVIOUS_DUES','LATE_FINE','BOUNCE_CHARGE')),
  priority INTEGER NOT NULL UNIQUE,
  gst_rate_bp INTEGER NOT NULL DEFAULT 0 CHECK (gst_rate_bp BETWEEN 0 AND 10000),
  split_percent INTEGER CHECK (split_percent BETWEEN 0 AND 100),
  sibling_discount_applies INTEGER NOT NULL DEFAULT 1 CHECK (sibling_discount_applies IN (0,1)),
  is_active INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0,1)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
CREATE UNIQUE INDEX ux_fee_head_special ON fee_head(kind) WHERE kind <> 'REGULAR';
```

### TBL-26 `fee_plan`

What a class pays for one fee type in one year.

```sql
CREATE TABLE fee_plan (
  id INTEGER PRIMARY KEY,
  academic_year_id INTEGER NOT NULL REFERENCES academic_year(id) ON DELETE RESTRICT,
  class_level_id INTEGER NOT NULL REFERENCES class_level(id) ON DELETE RESTRICT,
  stream_id INTEGER REFERENCES stream(id) ON DELETE RESTRICT,
  fee_head_id INTEGER NOT NULL REFERENCES fee_head(id) ON DELETE RESTRICT,
  frequency TEXT NOT NULL CHECK (frequency IN ('MONTHLY','TERM','ONCE')),
  applies_to TEXT NOT NULL DEFAULT 'ALL' CHECK (applies_to IN ('ALL','NEW_ONLY')),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
CREATE UNIQUE INDEX ux_fee_plan ON fee_plan(academic_year_id, class_level_id, ifnull(stream_id,0), fee_head_id);
CREATE INDEX ix_fee_plan_class_level_id ON fee_plan(class_level_id);
CREATE INDEX ix_fee_plan_stream_id ON fee_plan(stream_id);
CREATE INDEX ix_fee_plan_fee_head_id ON fee_plan(fee_head_id);
```

### TBL-27 `fee_plan_due`

Each due date in a plan.

```sql
CREATE TABLE fee_plan_due (
  id INTEGER PRIMARY KEY,
  fee_plan_id INTEGER NOT NULL REFERENCES fee_plan(id) ON DELETE CASCADE,
  period_label TEXT NOT NULL,
  due_date TEXT NOT NULL CHECK (date(due_date) IS due_date),
  amount_paise INTEGER NOT NULL CHECK (amount_paise > 0 AND amount_paise % 100 = 0),
  UNIQUE (fee_plan_id, due_date)
) STRICT;
```

### TBL-28 `fee_opt_out`

A fee type one student does not pay, such as Computer.

```sql
CREATE TABLE fee_opt_out (
  enrolment_id INTEGER NOT NULL REFERENCES enrolment(id) ON DELETE RESTRICT,
  fee_head_id INTEGER NOT NULL REFERENCES fee_head(id) ON DELETE RESTRICT,
  reason TEXT NOT NULL CHECK (length(trim(reason)) > 0),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  PRIMARY KEY (enrolment_id, fee_head_id)
) STRICT;
CREATE INDEX ix_fee_opt_out_fee_head_id ON fee_opt_out(fee_head_id);
```

### TBL-29 `sibling_discount_rule`

Discount for the 2nd, 3rd and later child.

```sql
CREATE TABLE sibling_discount_rule (
  academic_year_id INTEGER NOT NULL REFERENCES academic_year(id) ON DELETE RESTRICT,
  child_position INTEGER NOT NULL CHECK (child_position >= 2),
  percent_bp INTEGER NOT NULL CHECK (percent_bp BETWEEN 0 AND 10000),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  PRIMARY KEY (academic_year_id, child_position)
) STRICT;
```

### TBL-30 `charge`

One amount a student owes: one fee type on one due date.

```sql
CREATE TABLE charge (
  id INTEGER PRIMARY KEY,
  student_id INTEGER NOT NULL REFERENCES student(id) ON DELETE RESTRICT,
  enrolment_id INTEGER REFERENCES enrolment(id) ON DELETE RESTRICT,
  fee_head_id INTEGER NOT NULL REFERENCES fee_head(id) ON DELETE RESTRICT,
  fee_plan_due_id INTEGER REFERENCES fee_plan_due(id) ON DELETE RESTRICT,
  source TEXT NOT NULL CHECK (source IN ('PLAN','TRANSPORT','PREVIOUS_DUES','LATE_FINE','BOUNCE')),
  period_label TEXT NOT NULL,
  due_date TEXT NOT NULL CHECK (date(due_date) IS due_date),
  gross_paise INTEGER NOT NULL CHECK (gross_paise >= 0),
  sibling_discount_paise INTEGER NOT NULL DEFAULT 0 CHECK (sibling_discount_paise >= 0),
  adjusted_paise INTEGER NOT NULL DEFAULT 0 CHECK (adjusted_paise >= 0),
  gst_paise INTEGER NOT NULL DEFAULT 0 CHECK (gst_paise >= 0),
  credited_paise INTEGER NOT NULL DEFAULT 0 CHECK (credited_paise >= 0),
  net_paise INTEGER NOT NULL GENERATED ALWAYS AS (gross_paise - sibling_discount_paise - adjusted_paise + gst_paise - credited_paise) STORED CHECK (net_paise >= 0),
  fine_as_of TEXT CHECK (date(fine_as_of) IS fine_as_of),
  bounced_receipt_id INTEGER UNIQUE REFERENCES receipt(id) ON DELETE RESTRICT,
  cancelled_at TEXT,
  cancelled_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  cancel_reason TEXT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  CHECK (net_paise % 100 = 0),
  CHECK ((cancelled_at IS NULL) = (cancel_reason IS NULL))
) STRICT;
CREATE INDEX ix_charge_student_due ON charge(student_id, due_date);
CREATE INDEX ix_charge_due ON charge(due_date);
CREATE UNIQUE INDEX ux_charge_plan ON charge(enrolment_id, fee_plan_due_id) WHERE fee_plan_due_id IS NOT NULL AND cancelled_at IS NULL;
CREATE UNIQUE INDEX ux_charge_transport ON charge(enrolment_id, due_date) WHERE source = 'TRANSPORT' AND cancelled_at IS NULL;
CREATE UNIQUE INDEX ux_charge_fine ON charge(student_id, due_date) WHERE source = 'LATE_FINE' AND cancelled_at IS NULL;
CREATE UNIQUE INDEX ux_charge_previous ON charge(student_id) WHERE source = 'PREVIOUS_DUES' AND cancelled_at IS NULL;
CREATE INDEX ix_charge_fee_head_id ON charge(fee_head_id);
CREATE INDEX ix_charge_fee_plan_due_id ON charge(fee_plan_due_id);
```

### TBL-31 `concession`

A standing manual discount for a student, such as a scholarship.

```sql
CREATE TABLE concession (
  id INTEGER PRIMARY KEY,
  enrolment_id INTEGER NOT NULL REFERENCES enrolment(id) ON DELETE RESTRICT,
  fee_head_id INTEGER NOT NULL REFERENCES fee_head(id) ON DELETE RESTRICT,
  percent_bp INTEGER CHECK (percent_bp BETWEEN 1 AND 10000),
  amount_paise INTEGER CHECK (amount_paise > 0 AND amount_paise % 100 = 0),
  from_date TEXT NOT NULL CHECK (date(from_date) IS from_date),
  to_date TEXT NOT NULL CHECK (date(to_date) IS to_date),
  reason TEXT NOT NULL CHECK (length(trim(reason)) > 0),
  ended_at TEXT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  CHECK ((percent_bp IS NULL) <> (amount_paise IS NULL))
) STRICT;
CREATE INDEX ix_concession_enrolment_id ON concession(enrolment_id);
CREATE INDEX ix_concession_fee_head_id ON concession(fee_head_id);
```

### TBL-32 `charge_adjustment`

Each manual discount or removed fine. These count towards the accountant's limit.

```sql
CREATE TABLE charge_adjustment (
  id INTEGER PRIMARY KEY,
  charge_id INTEGER NOT NULL REFERENCES charge(id) ON DELETE RESTRICT,
  concession_id INTEGER REFERENCES concession(id) ON DELETE RESTRICT,
  kind TEXT NOT NULL CHECK (kind IN ('DISCOUNT','FINE_REMOVED')),
  amount_paise INTEGER NOT NULL CHECK (amount_paise > 0 AND amount_paise % 100 = 0),
  reason TEXT NOT NULL CHECK (length(trim(reason)) > 0),
  approved_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  reversed_at TEXT,
  reversed_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT
) STRICT;
CREATE INDEX ix_charge_adjustment_charge_id ON charge_adjustment(charge_id);
CREATE INDEX ix_charge_adjustment_concession_id ON charge_adjustment(concession_id);
```

### TBL-33 `receipt`

One payment. Never deleted, and its numbers never change.

```sql
CREATE TABLE receipt (
  id INTEGER PRIMARY KEY,
  receipt_no TEXT NOT NULL UNIQUE,
  financial_year_id INTEGER NOT NULL REFERENCES financial_year(id) ON DELETE RESTRICT,
  academic_year_id INTEGER NOT NULL REFERENCES academic_year(id) ON DELETE RESTRICT,
  student_id INTEGER NOT NULL REFERENCES student(id) ON DELETE RESTRICT,
  receipt_date TEXT NOT NULL CHECK (date(receipt_date) IS receipt_date),
  total_paise INTEGER NOT NULL CHECK (total_paise > 0 AND total_paise % 100 = 0),
  balance_after_paise INTEGER NOT NULL CHECK (balance_after_paise >= 0),
  mode TEXT NOT NULL CHECK (mode IN ('CASH','UPI','CHEQUE','CARD','BANK')),
  reference TEXT,
  cheque_status TEXT CHECK (cheque_status IN ('PENDING','CLEARED','BOUNCED')),
  split_mode TEXT NOT NULL CHECK (split_mode IN ('A','B','C')),
  override_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  override_reason TEXT,
  status TEXT NOT NULL DEFAULT 'VALID' CHECK (status IN ('VALID','CANCELLED','BOUNCED')),
  status_at TEXT,
  status_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  status_reason TEXT,
  print_snapshot_json TEXT NOT NULL CHECK (json_valid(print_snapshot_json)),
  request_id TEXT NOT NULL UNIQUE,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  CHECK ((mode = 'CHEQUE') = (cheque_status IS NOT NULL)),
  CHECK ((override_by IS NULL) = (override_reason IS NULL)),
  CHECK ((status = 'VALID') = (status_reason IS NULL)),
  CHECK ((status = 'BOUNCED') = (ifnull(cheque_status,'') = 'BOUNCED'))
) STRICT;
CREATE INDEX ix_receipt_date ON receipt(receipt_date);
CREATE INDEX ix_receipt_financial_year_id ON receipt(financial_year_id);
CREATE INDEX ix_receipt_academic_year_id ON receipt(academic_year_id);
CREATE INDEX ix_receipt_student_id ON receipt(student_id);
```

### TBL-34 `receipt_line`

The exact split, saved once. Reprints, refunds and bounces use these rows.

```sql
CREATE TABLE receipt_line (
  id INTEGER PRIMARY KEY,
  receipt_id INTEGER NOT NULL REFERENCES receipt(id) ON DELETE RESTRICT,
  line_no INTEGER NOT NULL,
  charge_id INTEGER NOT NULL REFERENCES charge(id) ON DELETE RESTRICT,
  head_name TEXT NOT NULL,
  period_label TEXT NOT NULL,
  amount_paise INTEGER NOT NULL CHECK (amount_paise > 0 AND amount_paise % 100 = 0),
  gst_part_paise INTEGER NOT NULL DEFAULT 0 CHECK (gst_part_paise BETWEEN 0 AND amount_paise),
  UNIQUE (receipt_id, line_no),
  UNIQUE (receipt_id, charge_id)
) STRICT;
CREATE INDEX ix_receipt_line_charge_id ON receipt_line(charge_id);
```

### TBL-35 `cheque_event`

Each change of a cheque's state.

```sql
CREATE TABLE cheque_event (
  id INTEGER PRIMARY KEY,
  receipt_id INTEGER NOT NULL REFERENCES receipt(id) ON DELETE RESTRICT,
  from_status TEXT,
  to_status TEXT NOT NULL CHECK (to_status IN ('PENDING','CLEARED','BOUNCED')),
  event_date TEXT NOT NULL CHECK (date(event_date) IS event_date),
  reason TEXT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT
) STRICT;
CREATE INDEX ix_cheque_event_receipt_id ON cheque_event(receipt_id);
```

### TBL-36 `refund`

Refund vouchers.

```sql
CREATE TABLE refund (
  id INTEGER PRIMARY KEY,
  voucher_no TEXT NOT NULL UNIQUE,
  financial_year_id INTEGER NOT NULL REFERENCES financial_year(id) ON DELETE RESTRICT,
  receipt_id INTEGER NOT NULL REFERENCES receipt(id) ON DELETE RESTRICT,
  refund_date TEXT NOT NULL CHECK (date(refund_date) IS refund_date),
  total_paise INTEGER NOT NULL CHECK (total_paise > 0 AND total_paise % 100 = 0),
  mode TEXT NOT NULL CHECK (mode IN ('CASH','UPI','BANK')),
  reference TEXT,
  reason TEXT NOT NULL CHECK (length(trim(reason)) > 0),
  approved_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  print_snapshot_json TEXT NOT NULL CHECK (json_valid(print_snapshot_json)),
  request_id TEXT NOT NULL UNIQUE,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT
) STRICT;
CREATE INDEX ix_refund_date ON refund(refund_date);
CREATE INDEX ix_refund_financial_year_id ON refund(financial_year_id);
CREATE INDEX ix_refund_receipt_id ON refund(receipt_id);
```

### TBL-37 `refund_line`

Which receipt lines the refund gives back.

```sql
CREATE TABLE refund_line (
  id INTEGER PRIMARY KEY,
  refund_id INTEGER NOT NULL REFERENCES refund(id) ON DELETE RESTRICT,
  receipt_line_id INTEGER NOT NULL REFERENCES receipt_line(id) ON DELETE RESTRICT,
  amount_paise INTEGER NOT NULL CHECK (amount_paise > 0 AND amount_paise % 100 = 0),
  effect TEXT NOT NULL CHECK (effect IN ('FEE_CANCELLED','DUE_AGAIN')),
  UNIQUE (refund_id, receipt_line_id)
) STRICT;
CREATE INDEX ix_refund_line_receipt_line_id ON refund_line(receipt_line_id);
```

### Group F. Daily book

### TBL-38 `expense_category`

Such as Electricity, Repairs and Stationery.

```sql
CREATE TABLE expense_category (
  id INTEGER PRIMARY KEY,
  name TEXT NOT NULL UNIQUE,
  is_active INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0,1)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
```

### TBL-39 `expense`

Money paid out. Cancelled, never deleted.

```sql
CREATE TABLE expense (
  id INTEGER PRIMARY KEY,
  voucher_no TEXT NOT NULL UNIQUE,
  financial_year_id INTEGER NOT NULL REFERENCES financial_year(id) ON DELETE RESTRICT,
  expense_date TEXT NOT NULL CHECK (date(expense_date) IS expense_date),
  category_id INTEGER NOT NULL REFERENCES expense_category(id) ON DELETE RESTRICT,
  paid_to TEXT NOT NULL,
  amount_paise INTEGER NOT NULL CHECK (amount_paise > 0),
  mode TEXT NOT NULL CHECK (mode IN ('CASH','UPI','CHEQUE','CARD','BANK')),
  reference TEXT,
  note TEXT,
  cancelled_at TEXT,
  cancelled_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  cancel_reason TEXT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  CHECK ((cancelled_at IS NULL) = (cancel_reason IS NULL))
) STRICT;
CREATE INDEX ix_expense_date ON expense(expense_date);
CREATE INDEX ix_expense_financial_year_id ON expense(financial_year_id);
CREATE INDEX ix_expense_category_id ON expense(category_id);
```

### TBL-40 `cash_movement`

Cash taken to the bank, or added to the cash box.

```sql
CREATE TABLE cash_movement (
  id INTEGER PRIMARY KEY,
  movement_date TEXT NOT NULL CHECK (date(movement_date) IS movement_date),
  kind TEXT NOT NULL CHECK (kind IN ('TO_BANK','ADDED','TAKEN_BY_OWNER')),
  amount_paise INTEGER NOT NULL CHECK (amount_paise > 0),
  note TEXT,
  cancelled_at TEXT,
  cancelled_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  cancel_reason TEXT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT
) STRICT;
CREATE INDEX ix_cash_movement_date ON cash_movement(movement_date);
```

### TBL-41 `cash_day`

The daily cash count.

```sql
CREATE TABLE cash_day (
  business_date TEXT PRIMARY KEY CHECK (date(business_date) IS business_date),
  opening_paise INTEGER NOT NULL,
  expected_paise INTEGER NOT NULL,
  counted_paise INTEGER NOT NULL CHECK (counted_paise >= 0),
  gap_paise INTEGER NOT NULL GENERATED ALWAYS AS (counted_paise - expected_paise) STORED,
  gap_note TEXT,
  closed_at TEXT NOT NULL,
  closed_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  reopened_at TEXT,
  CHECK (counted_paise = expected_paise OR length(trim(ifnull(gap_note,''))) > 0)
) STRICT;
```

### Group G. Attendance

### TBL-42 `holiday`

Holidays, as a range of dates.

```sql
CREATE TABLE holiday (
  id INTEGER PRIMARY KEY,
  name TEXT NOT NULL,
  from_date TEXT NOT NULL CHECK (date(from_date) IS from_date),
  to_date TEXT NOT NULL CHECK (date(to_date) IS to_date),
  applies_to TEXT NOT NULL DEFAULT 'BOTH' CHECK (applies_to IN ('STUDENTS','STAFF','BOTH')),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  CHECK (to_date >= from_date)
) STRICT;
CREATE INDEX ix_holiday_dates ON holiday(from_date, to_date);
```

### TBL-43 `attendance_register`

Shows that a section was marked on a date.

```sql
CREATE TABLE attendance_register (
  id INTEGER PRIMARY KEY,
  class_section_id INTEGER NOT NULL REFERENCES class_section(id) ON DELETE RESTRICT,
  attendance_date TEXT NOT NULL CHECK (date(attendance_date) IS attendance_date),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  UNIQUE (class_section_id, attendance_date)
) STRICT;
CREATE INDEX ix_register_date ON attendance_register(attendance_date);
```

### TBL-44 `student_attendance`

One student on one date.

```sql
CREATE TABLE student_attendance (
  register_id INTEGER NOT NULL REFERENCES attendance_register(id) ON DELETE RESTRICT,
  enrolment_id INTEGER NOT NULL REFERENCES enrolment(id) ON DELETE RESTRICT,
  status TEXT NOT NULL CHECK (status IN ('PRESENT','ABSENT','LATE','HALF_DAY','LEAVE')),
  note TEXT,
  PRIMARY KEY (register_id, enrolment_id)
) STRICT;
CREATE INDEX ix_student_attendance_enrolment_id ON student_attendance(enrolment_id);
```

### TBL-45 `shift_group`

Working hours for a group of staff.

```sql
CREATE TABLE shift_group (
  id INTEGER PRIMARY KEY,
  name TEXT NOT NULL UNIQUE,
  start_time TEXT NOT NULL CHECK (strftime('%H:%M', start_time) IS start_time),
  end_time TEXT NOT NULL CHECK (strftime('%H:%M', end_time) IS end_time),
  grace_minutes INTEGER NOT NULL DEFAULT 10 CHECK (grace_minutes >= 0),
  half_day_below_minutes INTEGER NOT NULL DEFAULT 240 CHECK (half_day_below_minutes > 0),
  double_tap_minutes INTEGER NOT NULL DEFAULT 2 CHECK (double_tap_minutes >= 0),
  weekly_off_days TEXT NOT NULL DEFAULT '7',
  is_active INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0,1)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  CHECK (end_time > start_time)
) STRICT;
```

### TBL-46 `staff_shift`

Which shift a staff member follows, from which date.

```sql
CREATE TABLE staff_shift (
  id INTEGER PRIMARY KEY,
  staff_id INTEGER NOT NULL REFERENCES staff(id) ON DELETE RESTRICT,
  shift_group_id INTEGER NOT NULL REFERENCES shift_group(id) ON DELETE RESTRICT,
  from_date TEXT NOT NULL CHECK (date(from_date) IS from_date),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  UNIQUE (staff_id, from_date)
) STRICT;
CREATE INDEX ix_staff_shift_shift_group_id ON staff_shift(shift_group_id);
```

### TBL-47 `attendance_machine`

Each attendance machine.

```sql
CREATE TABLE attendance_machine (
  id INTEGER PRIMARY KEY,
  name TEXT NOT NULL UNIQUE,
  adapter_code TEXT NOT NULL DEFAULT 'FILE_ONLY',
  ip_address TEXT,
  port INTEGER CHECK (port BETWEEN 1 AND 65535),
  column_map_json TEXT CHECK (column_map_json IS NULL OR json_valid(column_map_json)),
  is_active INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0,1)),
  last_sync_at TEXT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
```

### TBL-48 `machine_user`

Links a Machine User ID to a staff member.

```sql
CREATE TABLE machine_user (
  id INTEGER PRIMARY KEY,
  machine_id INTEGER NOT NULL REFERENCES attendance_machine(id) ON DELETE RESTRICT,
  machine_user_id TEXT NOT NULL,
  staff_id INTEGER NOT NULL REFERENCES staff(id) ON DELETE RESTRICT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  UNIQUE (machine_id, machine_user_id)
) STRICT;
CREATE INDEX ix_machine_user_staff_id ON machine_user(staff_id);
```

### TBL-49 `raw_punches`

Every punch, exactly as the machine gave it. No fingerprint or face data.

```sql
CREATE TABLE raw_punches (
  id INTEGER PRIMARY KEY,
  machine_id INTEGER NOT NULL REFERENCES attendance_machine(id) ON DELETE RESTRICT,
  machine_user_id TEXT NOT NULL,
  punched_at TEXT NOT NULL CHECK (strftime('%Y-%m-%dT%H:%M:%S', punched_at) IS punched_at),
  direction TEXT CHECK (direction IN ('IN','OUT')),
  source TEXT NOT NULL CHECK (source IN ('FILE','LAN')),
  import_batch_id INTEGER REFERENCES import_batch(id) ON DELETE RESTRICT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  UNIQUE (machine_id, machine_user_id, punched_at)
) STRICT;
CREATE INDEX ix_raw_punches_at ON raw_punches(punched_at);
CREATE INDEX ix_raw_punches_import_batch_id ON raw_punches(import_batch_id);
```

### TBL-50 `daily_staff_attendance`

The worked-out or hand-marked result for each day.

```sql
CREATE TABLE daily_staff_attendance (
  id INTEGER PRIMARY KEY,
  staff_id INTEGER NOT NULL REFERENCES staff(id) ON DELETE RESTRICT,
  attendance_date TEXT NOT NULL CHECK (date(attendance_date) IS attendance_date),
  status TEXT NOT NULL CHECK (status IN ('PRESENT','LATE','HALF_DAY','ABSENT','PAID_LEAVE','UNPAID_LEAVE','HOLIDAY','WEEKLY_OFF')),
  first_in TEXT,
  last_out TEXT,
  worked_minutes INTEGER CHECK (worked_minutes >= 0),
  source TEXT NOT NULL CHECK (source IN ('MACHINE','MANUAL','CALENDAR')),
  review_reason TEXT,
  is_final INTEGER NOT NULL DEFAULT 0 CHECK (is_final IN (0,1)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  UNIQUE (staff_id, attendance_date),
  CHECK (is_final = 0 OR review_reason IS NULL)
) STRICT;
CREATE INDEX ix_dsa_date ON daily_staff_attendance(attendance_date);
```

### TBL-51 `staff_leave`

Approved leave.

```sql
CREATE TABLE staff_leave (
  id INTEGER PRIMARY KEY,
  staff_id INTEGER NOT NULL REFERENCES staff(id) ON DELETE RESTRICT,
  from_date TEXT NOT NULL CHECK (date(from_date) IS from_date),
  to_date TEXT NOT NULL CHECK (date(to_date) IS to_date),
  is_paid INTEGER NOT NULL CHECK (is_paid IN (0,1)),
  reason TEXT NOT NULL DEFAULT '',
  approved_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  cancelled_at TEXT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  CHECK (to_date >= from_date)
) STRICT;
CREATE INDEX ix_staff_leave_staff_id ON staff_leave(staff_id);
```

### Group H. Exams and results

### TBL-52 `grade_scale`

A named set of grades.

```sql
CREATE TABLE grade_scale (
  id INTEGER PRIMARY KEY,
  name TEXT NOT NULL UNIQUE,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
```

### TBL-53 `grade_band`

Each grade in a scale. Percentages are stored times 100.

```sql
CREATE TABLE grade_band (
  id INTEGER PRIMARY KEY,
  grade_scale_id INTEGER NOT NULL REFERENCES grade_scale(id) ON DELETE CASCADE,
  grade TEXT NOT NULL,
  min_percent_x100 INTEGER NOT NULL CHECK (min_percent_x100 BETWEEN 0 AND 10000),
  remark TEXT,
  UNIQUE (grade_scale_id, grade),
  UNIQUE (grade_scale_id, min_percent_x100)
) STRICT;
```

### TBL-54 `exam`

An exam in a school year.

```sql
CREATE TABLE exam (
  id INTEGER PRIMARY KEY,
  academic_year_id INTEGER NOT NULL REFERENCES academic_year(id) ON DELETE RESTRICT,
  name TEXT NOT NULL,
  sort_order INTEGER NOT NULL DEFAULT 0,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  UNIQUE (academic_year_id, name)
) STRICT;
```

### TBL-55 `exam_class`

An exam for one class, with its share of the final result.

```sql
CREATE TABLE exam_class (
  id INTEGER PRIMARY KEY,
  exam_id INTEGER NOT NULL REFERENCES exam(id) ON DELETE RESTRICT,
  class_level_id INTEGER NOT NULL REFERENCES class_level(id) ON DELETE RESTRICT,
  stream_id INTEGER REFERENCES stream(id) ON DELETE RESTRICT,
  share_percent INTEGER NOT NULL CHECK (share_percent BETWEEN 0 AND 100),
  grade_scale_id INTEGER NOT NULL REFERENCES grade_scale(id) ON DELETE RESTRICT,
  is_locked INTEGER NOT NULL DEFAULT 0 CHECK (is_locked IN (0,1)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
CREATE UNIQUE INDEX ux_exam_class ON exam_class(exam_id, class_level_id, ifnull(stream_id,0));
CREATE INDEX ix_exam_class_class_level_id ON exam_class(class_level_id);
CREATE INDEX ix_exam_class_stream_id ON exam_class(stream_id);
CREATE INDEX ix_exam_class_grade_scale_id ON exam_class(grade_scale_id);
```

### TBL-56 `exam_subject`

Maximum and pass marks for a subject. Marks are stored times 100.

```sql
CREATE TABLE exam_subject (
  id INTEGER PRIMARY KEY,
  exam_class_id INTEGER NOT NULL REFERENCES exam_class(id) ON DELETE RESTRICT,
  class_subject_id INTEGER NOT NULL REFERENCES class_subject(id) ON DELETE RESTRICT,
  max_marks_x100 INTEGER NOT NULL CHECK (max_marks_x100 > 0),
  pass_marks_x100 INTEGER NOT NULL CHECK (pass_marks_x100 >= 0),
  exam_date TEXT CHECK (date(exam_date) IS exam_date),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  UNIQUE (exam_class_id, class_subject_id),
  CHECK (pass_marks_x100 <= max_marks_x100)
) STRICT;
CREATE INDEX ix_exam_subject_class_subject_id ON exam_subject(class_subject_id);
```

### TBL-57 `mark`

One student's marks in one paper.

```sql
CREATE TABLE mark (
  id INTEGER PRIMARY KEY,
  exam_subject_id INTEGER NOT NULL REFERENCES exam_subject(id) ON DELETE RESTRICT,
  enrolment_id INTEGER NOT NULL REFERENCES enrolment(id) ON DELETE RESTRICT,
  status TEXT NOT NULL CHECK (status IN ('SCORED','ABSENT','MEDICAL','RETEST')),
  marks_x100 INTEGER CHECK (marks_x100 >= 0),
  grace_x100 INTEGER NOT NULL DEFAULT 0 CHECK (grace_x100 >= 0),
  grace_reason TEXT,
  medical_approved_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  UNIQUE (exam_subject_id, enrolment_id),
  CHECK ((status IN ('SCORED','RETEST')) = (marks_x100 IS NOT NULL)),
  CHECK (status NOT IN ('MEDICAL','RETEST') OR medical_approved_by IS NOT NULL),
  CHECK (grace_x100 = 0 OR grace_reason IS NOT NULL)
) STRICT;
CREATE INDEX ix_mark_enrolment_id ON mark(enrolment_id);
```

### TBL-58 `activity_grade`

Grades for activities outside the main subjects.

```sql
CREATE TABLE activity_grade (
  id INTEGER PRIMARY KEY,
  exam_id INTEGER NOT NULL REFERENCES exam(id) ON DELETE RESTRICT,
  enrolment_id INTEGER NOT NULL REFERENCES enrolment(id) ON DELETE RESTRICT,
  class_subject_id INTEGER NOT NULL REFERENCES class_subject(id) ON DELETE RESTRICT,
  grade TEXT NOT NULL,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  UNIQUE (exam_id, enrolment_id, class_subject_id)
) STRICT;
CREATE INDEX ix_activity_grade_enrolment_id ON activity_grade(enrolment_id);
CREATE INDEX ix_activity_grade_class_subject_id ON activity_grade(class_subject_id);
```

### TBL-59 `report_remark`

The teacher's remark on a report card.

```sql
CREATE TABLE report_remark (
  id INTEGER PRIMARY KEY,
  exam_id INTEGER NOT NULL REFERENCES exam(id) ON DELETE RESTRICT,
  enrolment_id INTEGER NOT NULL REFERENCES enrolment(id) ON DELETE RESTRICT,
  remark TEXT NOT NULL CHECK (length(remark) <= 300),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  UNIQUE (exam_id, enrolment_id)
) STRICT;
CREATE INDEX ix_report_remark_enrolment_id ON report_remark(enrolment_id);
```

### TBL-60 `final_result`

The year's result and the principal's decision.

```sql
CREATE TABLE final_result (
  enrolment_id INTEGER PRIMARY KEY REFERENCES enrolment(id) ON DELETE RESTRICT,
  percent_x100 INTEGER CHECK (percent_x100 BETWEEN 0 AND 10000),
  grade TEXT,
  outcome TEXT NOT NULL CHECK (outcome IN ('PASS','FAIL','NO_RESULT')),
  suggestion TEXT NOT NULL CHECK (suggestion IN ('PROMOTE','REPEAT','PRINCIPAL_TO_DECIDE')),
  decision TEXT CHECK (decision IN ('PROMOTE','REPEAT')),
  decision_reason TEXT,
  decided_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  detail_json TEXT NOT NULL CHECK (json_valid(detail_json)),
  finalised_at TEXT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
```

### Group I. Certificates

### TBL-61 `certificate`

Transfer, bonafide and character certificates.

```sql
CREATE TABLE certificate (
  id INTEGER PRIMARY KEY,
  kind TEXT NOT NULL CHECK (kind IN ('TC','BONAFIDE','CHARACTER')),
  certificate_no TEXT NOT NULL,
  student_id INTEGER NOT NULL REFERENCES student(id) ON DELETE RESTRICT,
  issued_on TEXT NOT NULL CHECK (date(issued_on) IS issued_on),
  dues_paise INTEGER NOT NULL DEFAULT 0 CHECK (dues_paise >= 0),
  dues_allowed_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  dues_reason TEXT,
  print_snapshot_json TEXT NOT NULL CHECK (json_valid(print_snapshot_json)),
  cancelled_at TEXT,
  cancelled_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  cancel_reason TEXT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  UNIQUE (kind, certificate_no),
  CHECK (kind <> 'TC' OR dues_paise = 0 OR (dues_allowed_by IS NOT NULL AND dues_reason IS NOT NULL))
) STRICT;
CREATE UNIQUE INDEX ux_certificate_live_tc ON certificate(student_id) WHERE kind = 'TC' AND cancelled_at IS NULL;
```

### Group J. Transport

### TBL-62 `vehicle`

School buses and vans.

```sql
CREATE TABLE vehicle (
  id INTEGER PRIMARY KEY,
  registration_no TEXT NOT NULL UNIQUE,
  name TEXT,
  seats INTEGER NOT NULL CHECK (seats > 0),
  driver_name TEXT,
  driver_phone TEXT,
  is_active INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0,1)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
```

### TBL-63 `bus_route`

A bus route.

```sql
CREATE TABLE bus_route (
  id INTEGER PRIMARY KEY,
  name TEXT NOT NULL UNIQUE,
  vehicle_id INTEGER REFERENCES vehicle(id) ON DELETE RESTRICT,
  is_active INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0,1)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
CREATE INDEX ix_bus_route_vehicle_id ON bus_route(vehicle_id);
```

### TBL-64 `bus_stop`

A stop and its monthly fee.

```sql
CREATE TABLE bus_stop (
  id INTEGER PRIMARY KEY,
  route_id INTEGER NOT NULL REFERENCES bus_route(id) ON DELETE RESTRICT,
  name TEXT NOT NULL,
  stop_order INTEGER NOT NULL,
  pickup_time TEXT,
  drop_time TEXT,
  monthly_fee_paise INTEGER NOT NULL CHECK (monthly_fee_paise >= 0 AND monthly_fee_paise % 100 = 0),
  is_active INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0,1)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  UNIQUE (route_id, name)
) STRICT;
```

### TBL-65 `student_transport`

A student's stop, from one date to another.

```sql
CREATE TABLE student_transport (
  id INTEGER PRIMARY KEY,
  enrolment_id INTEGER NOT NULL REFERENCES enrolment(id) ON DELETE RESTRICT,
  bus_stop_id INTEGER NOT NULL REFERENCES bus_stop(id) ON DELETE RESTRICT,
  from_date TEXT NOT NULL CHECK (date(from_date) IS from_date),
  to_date TEXT CHECK (date(to_date) IS to_date),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  CHECK (to_date IS NULL OR to_date >= from_date)
) STRICT;
CREATE UNIQUE INDEX ux_student_transport_live ON student_transport(enrolment_id) WHERE to_date IS NULL;
CREATE INDEX ix_student_transport_bus_stop_id ON student_transport(bus_stop_id);
```

### Group K. Staff and salaries

### TBL-66 `staff`

Teachers and other staff, kept after they leave.

```sql
CREATE TABLE staff (
  id INTEGER PRIMARY KEY,
  staff_no TEXT NOT NULL UNIQUE,
  full_name TEXT NOT NULL,
  name_hindi TEXT,
  designation TEXT NOT NULL,
  phone TEXT,
  address TEXT,
  date_of_birth TEXT CHECK (date(date_of_birth) IS date_of_birth),
  joined_on TEXT NOT NULL CHECK (date(joined_on) IS joined_on),
  left_on TEXT CHECK (date(left_on) IS left_on),
  bank_name TEXT,
  bank_account TEXT,
  bank_ifsc TEXT,
  pan TEXT,
  uan TEXT,
  esi_no TEXT,
  photo_id INTEGER REFERENCES attachment(id) ON DELETE RESTRICT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
CREATE INDEX ix_staff_name ON staff(full_name COLLATE NOCASE);
CREATE INDEX ix_staff_photo_id ON staff(photo_id);
```

### TBL-67 `salary_component`

Parts of a salary, such as Basic, HRA and PF.

```sql
CREATE TABLE salary_component (
  id INTEGER PRIMARY KEY,
  name TEXT NOT NULL UNIQUE,
  kind TEXT NOT NULL CHECK (kind IN ('EARNING','DEDUCTION')),
  calculation TEXT NOT NULL CHECK (calculation IN ('FIXED','PERCENT_OF_BASIC')),
  reduces_with_absence INTEGER NOT NULL DEFAULT 1 CHECK (reduces_with_absence IN (0,1)),
  is_basic INTEGER NOT NULL DEFAULT 0 CHECK (is_basic IN (0,1)),
  sort_order INTEGER NOT NULL DEFAULT 0,
  is_active INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0,1)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1
) STRICT;
CREATE UNIQUE INDEX ux_salary_component_basic ON salary_component(is_basic) WHERE is_basic = 1;
```

### TBL-68 `staff_salary`

A staff member's salary from a date.

```sql
CREATE TABLE staff_salary (
  id INTEGER PRIMARY KEY,
  staff_id INTEGER NOT NULL REFERENCES staff(id) ON DELETE RESTRICT,
  from_date TEXT NOT NULL CHECK (date(from_date) IS from_date),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  UNIQUE (staff_id, from_date)
) STRICT;
```

### TBL-69 `staff_salary_line`

The amount or percentage for each part.

```sql
CREATE TABLE staff_salary_line (
  staff_salary_id INTEGER NOT NULL REFERENCES staff_salary(id) ON DELETE CASCADE,
  component_id INTEGER NOT NULL REFERENCES salary_component(id) ON DELETE RESTRICT,
  amount_paise INTEGER CHECK (amount_paise >= 0),
  percent_bp INTEGER CHECK (percent_bp BETWEEN 0 AND 10000),
  PRIMARY KEY (staff_salary_id, component_id),
  CHECK ((amount_paise IS NULL) <> (percent_bp IS NULL))
) STRICT;
CREATE INDEX ix_staff_salary_line_component_id ON staff_salary_line(component_id);
```

### TBL-70 `staff_advance`

Money given early and taken back from salary.

```sql
CREATE TABLE staff_advance (
  id INTEGER PRIMARY KEY,
  staff_id INTEGER NOT NULL REFERENCES staff(id) ON DELETE RESTRICT,
  advance_date TEXT NOT NULL CHECK (date(advance_date) IS advance_date),
  amount_paise INTEGER NOT NULL CHECK (amount_paise > 0),
  monthly_recovery_paise INTEGER NOT NULL CHECK (monthly_recovery_paise > 0),
  mode TEXT NOT NULL CHECK (mode IN ('CASH','UPI','CHEQUE','BANK')),
  note TEXT,
  approved_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  cancelled_at TEXT,
  cancel_reason TEXT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT
) STRICT;
CREATE INDEX ix_staff_advance_staff_id ON staff_advance(staff_id);
```

### TBL-71 `payroll_run`

One month's salaries.

```sql
CREATE TABLE payroll_run (
  id INTEGER PRIMARY KEY,
  month TEXT NOT NULL UNIQUE CHECK (month GLOB '[0-9][0-9][0-9][0-9]-[0-1][0-9]'),
  status TEXT NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT','FINAL')),
  finalised_at TEXT,
  finalised_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  CHECK ((status = 'FINAL') = (finalised_at IS NOT NULL))
) STRICT;
```

### TBL-72 `payslip`

One staff member's salary for a month.

```sql
CREATE TABLE payslip (
  id INTEGER PRIMARY KEY,
  payroll_run_id INTEGER NOT NULL REFERENCES payroll_run(id) ON DELETE RESTRICT,
  staff_id INTEGER NOT NULL REFERENCES staff(id) ON DELETE RESTRICT,
  payslip_no TEXT UNIQUE,
  days_in_month INTEGER NOT NULL CHECK (days_in_month BETWEEN 28 AND 31),
  payable_half_days INTEGER NOT NULL CHECK (payable_half_days BETWEEN 0 AND 62),
  earnings_paise INTEGER NOT NULL CHECK (earnings_paise >= 0),
  deductions_paise INTEGER NOT NULL CHECK (deductions_paise >= 0),
  net_paise INTEGER NOT NULL GENERATED ALWAYS AS (earnings_paise - deductions_paise) STORED CHECK (net_paise >= 0),
  paid_on TEXT CHECK (date(paid_on) IS paid_on),
  paid_mode TEXT CHECK (paid_mode IN ('CASH','UPI','CHEQUE','BANK')),
  paid_reference TEXT,
  print_snapshot_json TEXT CHECK (print_snapshot_json IS NULL OR json_valid(print_snapshot_json)),
  created_at TEXT NOT NULL,
  created_by INTEGER NOT NULL REFERENCES app_user(id) ON DELETE RESTRICT,
  updated_at TEXT,
  updated_by INTEGER REFERENCES app_user(id) ON DELETE RESTRICT,
  row_version INTEGER NOT NULL DEFAULT 1,
  UNIQUE (payroll_run_id, staff_id),
  CHECK ((paid_on IS NULL) = (paid_mode IS NULL))
) STRICT;
CREATE INDEX ix_payslip_paid ON payslip(paid_on);
CREATE INDEX ix_payslip_staff_id ON payslip(staff_id);
```

### TBL-73 `payslip_line`

Each earning, deduction and advance recovery on a payslip.

```sql
CREATE TABLE payslip_line (
  id INTEGER PRIMARY KEY,
  payslip_id INTEGER NOT NULL REFERENCES payslip(id) ON DELETE CASCADE,
  component_id INTEGER REFERENCES salary_component(id) ON DELETE RESTRICT,
  advance_id INTEGER REFERENCES staff_advance(id) ON DELETE RESTRICT,
  name TEXT NOT NULL,
  kind TEXT NOT NULL CHECK (kind IN ('EARNING','DEDUCTION')),
  amount_paise INTEGER NOT NULL CHECK (amount_paise >= 0),
  CHECK (component_id IS NULL OR advance_id IS NULL)
) STRICT;
CREATE INDEX ix_payslip_line_payslip_id ON payslip_line(payslip_id);
CREATE INDEX ix_payslip_line_component_id ON payslip_line(component_id);
CREATE INDEX ix_payslip_line_advance_id ON payslip_line(advance_id);
```

## 9. Views

```sql
CREATE VIEW v_charge_balance AS
SELECT c.id AS charge_id, c.student_id, c.enrolment_id, c.fee_head_id, c.source, c.period_label, c.due_date, c.net_paise,
  ifnull((SELECT sum(l.amount_paise) FROM receipt_line l JOIN receipt r ON r.id = l.receipt_id
          WHERE l.charge_id = c.id AND r.status = 'VALID'), 0)
  - ifnull((SELECT sum(f.amount_paise) FROM refund_line f JOIN receipt_line l ON l.id = f.receipt_line_id
          WHERE l.charge_id = c.id), 0) AS paid_paise
FROM charge c WHERE c.cancelled_at IS NULL;

CREATE VIEW v_student_dues AS
SELECT student_id, due_date, sum(net_paise - paid_paise) AS owed_paise
FROM v_charge_balance GROUP BY student_id, due_date HAVING sum(net_paise - paid_paise) > 0;
```

## 10. Protection triggers

These stop money and history records from being changed, even by a coding mistake.

```sql
CREATE TRIGGER tr_audit_log_no_update BEFORE UPDATE ON audit_log BEGIN SELECT RAISE(ABORT, 'audit_log rows cannot be changed'); END;
CREATE TRIGGER tr_audit_log_no_delete BEFORE DELETE ON audit_log BEGIN SELECT RAISE(ABORT, 'audit_log rows cannot be changed'); END;
CREATE TRIGGER tr_raw_punches_no_update BEFORE UPDATE ON raw_punches BEGIN SELECT RAISE(ABORT, 'raw_punches rows cannot be changed'); END;
CREATE TRIGGER tr_raw_punches_no_delete BEFORE DELETE ON raw_punches BEGIN SELECT RAISE(ABORT, 'raw_punches rows cannot be changed'); END;
CREATE TRIGGER tr_receipt_line_no_update BEFORE UPDATE ON receipt_line BEGIN SELECT RAISE(ABORT, 'receipt_line rows cannot be changed'); END;
CREATE TRIGGER tr_receipt_line_no_delete BEFORE DELETE ON receipt_line BEGIN SELECT RAISE(ABORT, 'receipt_line rows cannot be changed'); END;
CREATE TRIGGER tr_refund_no_update BEFORE UPDATE ON refund BEGIN SELECT RAISE(ABORT, 'refund rows cannot be changed'); END;
CREATE TRIGGER tr_refund_no_delete BEFORE DELETE ON refund BEGIN SELECT RAISE(ABORT, 'refund rows cannot be changed'); END;
CREATE TRIGGER tr_refund_line_no_update BEFORE UPDATE ON refund_line BEGIN SELECT RAISE(ABORT, 'refund_line rows cannot be changed'); END;
CREATE TRIGGER tr_refund_line_no_delete BEFORE DELETE ON refund_line BEGIN SELECT RAISE(ABORT, 'refund_line rows cannot be changed'); END;
CREATE TRIGGER tr_cheque_event_no_update BEFORE UPDATE ON cheque_event BEGIN SELECT RAISE(ABORT, 'cheque_event rows cannot be changed'); END;
CREATE TRIGGER tr_cheque_event_no_delete BEFORE DELETE ON cheque_event BEGIN SELECT RAISE(ABORT, 'cheque_event rows cannot be changed'); END;
CREATE TRIGGER tr_schema_version_no_update BEFORE UPDATE ON schema_version BEGIN SELECT RAISE(ABORT, 'schema_version rows cannot be changed'); END;
CREATE TRIGGER tr_schema_version_no_delete BEFORE DELETE ON schema_version BEGIN SELECT RAISE(ABORT, 'schema_version rows cannot be changed'); END;
CREATE TRIGGER tr_receipt_no_delete BEFORE DELETE ON receipt BEGIN SELECT RAISE(ABORT, 'receipt rows cannot be deleted'); END;
CREATE TRIGGER tr_charge_no_delete BEFORE DELETE ON charge BEGIN SELECT RAISE(ABORT, 'charge rows cannot be deleted'); END;
CREATE TRIGGER tr_charge_adjustment_no_delete BEFORE DELETE ON charge_adjustment BEGIN SELECT RAISE(ABORT, 'charge_adjustment rows cannot be deleted'); END;
CREATE TRIGGER tr_expense_no_delete BEFORE DELETE ON expense BEGIN SELECT RAISE(ABORT, 'expense rows cannot be deleted'); END;
CREATE TRIGGER tr_cash_movement_no_delete BEFORE DELETE ON cash_movement BEGIN SELECT RAISE(ABORT, 'cash_movement rows cannot be deleted'); END;
CREATE TRIGGER tr_certificate_no_delete BEFORE DELETE ON certificate BEGIN SELECT RAISE(ABORT, 'certificate rows cannot be deleted'); END;
CREATE TRIGGER tr_student_no_delete BEFORE DELETE ON student BEGIN SELECT RAISE(ABORT, 'student rows cannot be deleted'); END;
CREATE TRIGGER tr_enrolment_no_delete BEFORE DELETE ON enrolment BEGIN SELECT RAISE(ABORT, 'enrolment rows cannot be deleted'); END;
CREATE TRIGGER tr_staff_no_delete BEFORE DELETE ON staff BEGIN SELECT RAISE(ABORT, 'staff rows cannot be deleted'); END;
CREATE TRIGGER tr_app_user_no_delete BEFORE DELETE ON app_user BEGIN SELECT RAISE(ABORT, 'app_user rows cannot be deleted'); END;
CREATE TRIGGER tr_staff_advance_no_delete BEFORE DELETE ON staff_advance BEGIN SELECT RAISE(ABORT, 'staff_advance rows cannot be deleted'); END;
CREATE TRIGGER tr_recovery_code_no_delete BEFORE DELETE ON recovery_code BEGIN SELECT RAISE(ABORT, 'recovery_code rows cannot be deleted'); END;
CREATE TRIGGER tr_receipt_fixed BEFORE UPDATE OF receipt_no, financial_year_id, academic_year_id, student_id, receipt_date, total_paise, balance_after_paise, mode, reference, split_mode, override_by, override_reason, print_snapshot_json, request_id, created_at, created_by ON receipt BEGIN SELECT RAISE(ABORT, 'receipt details cannot be changed'); END;
CREATE TRIGGER tr_expense_fixed BEFORE UPDATE OF voucher_no, financial_year_id, expense_date, category_id, paid_to, amount_paise, mode, reference, note, created_at, created_by ON expense BEGIN SELECT RAISE(ABORT, 'expense details cannot be changed'); END;
CREATE TRIGGER tr_certificate_fixed BEFORE UPDATE OF kind, certificate_no, student_id, issued_on, dues_paise, dues_allowed_by, dues_reason, print_snapshot_json, created_at, created_by ON certificate BEGIN SELECT RAISE(ABORT, 'certificate details cannot be changed'); END;
CREATE TRIGGER tr_receipt_status BEFORE UPDATE OF status ON receipt WHEN OLD.status <> 'VALID' AND NEW.status <> OLD.status BEGIN SELECT RAISE(ABORT, 'a cancelled or bounced receipt cannot be reopened'); END;
CREATE TRIGGER tr_receipt_status_refunded BEFORE UPDATE OF status ON receipt WHEN NEW.status <> 'VALID' AND EXISTS (SELECT 1 FROM refund WHERE receipt_id = NEW.id) BEGIN SELECT RAISE(ABORT, 'a refunded receipt cannot be cancelled or bounced'); END;
CREATE TRIGGER tr_receipt_line_not_over AFTER INSERT ON receipt_line WHEN (SELECT paid_paise > net_paise FROM v_charge_balance WHERE charge_id = NEW.charge_id) IS NOT 0 BEGIN SELECT RAISE(ABORT, 'payment is more than the fee owed'); END;
CREATE TRIGGER tr_charge_not_below_paid AFTER UPDATE ON charge WHEN (SELECT paid_paise > net_paise FROM v_charge_balance WHERE charge_id = NEW.id) IS 1 OR (NEW.cancelled_at IS NOT NULL AND OLD.cancelled_at IS NULL AND EXISTS (SELECT 1 FROM receipt_line l JOIN receipt r ON r.id = l.receipt_id WHERE l.charge_id = NEW.id AND r.status = 'VALID')) BEGIN SELECT RAISE(ABORT, 'fee cannot go below what is already paid'); END;
CREATE TRIGGER tr_refund_line_not_over AFTER INSERT ON refund_line WHEN (SELECT sum(f.amount_paise) FROM refund_line f WHERE f.receipt_line_id = NEW.receipt_line_id) > (SELECT amount_paise FROM receipt_line WHERE id = NEW.receipt_line_id) OR (SELECT l.receipt_id FROM receipt_line l WHERE l.id = NEW.receipt_line_id) <> (SELECT receipt_id FROM refund WHERE id = NEW.refund_id) BEGIN SELECT RAISE(ABORT, 'refund is more than was paid'); END;
CREATE TRIGGER tr_refund_allowed BEFORE INSERT ON refund WHEN NOT EXISTS (SELECT 1 FROM receipt WHERE id = NEW.receipt_id AND status = 'VALID' AND ifnull(cheque_status,'CLEARED') = 'CLEARED') BEGIN SELECT RAISE(ABORT, 'this receipt cannot be refunded'); END;
```

## 11. Rows added on first run

| Table | Rows |
|---|---|
| `app_user` | User 1, System, with no password. It owns rows made by the app itself |
| `class_level` | Nursery, LKG, UKG, Class 1 to Class 12 |
| `stream` | Science, Commerce, Arts |
| `fee_head` | Previous dues, Tuition, Transport, Exam, Computer, Late fine, Bounce charge |
| `grade_scale` and `grade_band` | One starter scale, listed in RULE-34 |
| `shift_group` | Teachers, Office, Drivers |
| `salary_component` | Basic, HRA, Other allowance, PF, ESI, Professional tax |
| `expense_category` | Electricity, Repairs, Stationery, Fuel, Other |
| `app_setting` | Every key in BUSINESS_RULES.md section 12, with its default |

Amounts, rates and percentages for PF, ESI and tax start at 0. The school fills them in.

**Starting values (DEC-30)**
- `app_user`: the username is `system`.
- `fee_head`: priority follows the order above. Previous dues, Late fine and Bounce charge get no sibling discount.
- `grade_scale`: the name is Standard.
- `shift_group`: 08:00 to 14:00, only because the table needs times. A shift counts as not confirmed while `updated_at` is empty, and is not used until the school saves it once.
- `salary_component`: PF and ESI are a percentage of Basic, and the rest are fixed. Earnings reduce with absence, and deductions do not.
- `app_setting`: `backup.folder` and `fees.start_date` are empty until the Setup Wizard saves them. `print.receipt_layout` is not a row, because it is kept for each PC. `staff.leave_by` starts as `PRINCIPAL`. A new school gets the row at first run, and a school made before it gets the row from `0002_staff_leave_by.sql` (DEC-112).

## 12. Upgrading the database

1. Each change is a new numbered file, such as `0002_add_library.sql`. A file that has been released is never edited.
2. On start, the app compares `schema_version` with its own files. If the database is newer than the app, it stops and says "This data was saved by a newer version. Please update the app."
3. Before any upgrade it makes a PRE_UPDATE backup and checks that the backup opens.
4. All new files run in one transaction with a `schema_version` row for each. Then `PRAGMA foreign_key_check` and `PRAGMA integrity_check` run.
5. If anything fails, everything is undone and the app stays on the old version.
6. Every upgrade has a test that starts from a filled database of the previous version.
7. **Links are switched off only while upgrading (DEC-31).** The runner sends `PRAGMA foreign_keys = OFF` just before the transaction, because SQLite ignores it inside one. It switches them on again afterwards, always, even after a failure, and reads the setting back. If they are not on, it closes the connection and reports an error. The check in step 4 finds any broken link before anything is saved.
8. **To change a table in a way that `ALTER TABLE` cannot,** a script first removes all views and triggers, because some of them use the table and would stop the change. It makes the new table under a temporary name, copies the rows, removes the old table, and renames the new one. It names every column, because calculated columns cannot be copied. Then it makes the table's indexes, and all views and triggers, again. TEST-030 counts must still match. It never renames the old table first, because that would move the links of other tables to the wrong one.

### Changes made by later migrations

The table definitions above are the first version (0001). Later numbered files change them, and the files in `src/SchoolManager.Data/Migrations/` are the truth. A number follows the merge order, not the ticket (DEC-125).
- **0002 `staff_leave_by`:** one new row in `app_setting` (`staff.leave_by`).
- **0003 `t52_link` (TASK-077, TASK-078):** `raw_punches.machine_flags` (the two flags the machine sends); on `attendance_machine`: `machine_number`, `check_minutes`, `link_on`, `last_read_ok_at`, `last_error`, `last_record_count`; one new `app_setting` row for the first valid date.
- **0004 `certificate_look` (TASK-081):** four `app_setting` rows (`certificates.design`, `certificates.letterhead_id`, `certificates.letterhead_top_mm`, `certificates.letterhead_bottom_mm`).
- **0005 `first_punch_cutoff` (TASK-086):** one `app_setting` row (`attendance.first_punch_cutoff_minutes`) and `daily_staff_attendance.marked_by_principal` (1 when the Principal hand-marked the day; an earlier mark by another person never counts as a decision).
- **0006 `t52_job` (TASK-078 part 2):** `attendance_machine.failed_reads` (reads that failed since the last good one) and `attendance_machine.last_warning` (the warning shown on the Machines tab, for example a drop in the record count, until somebody has seen it).
- **TASK-087 (houses, DEC-125):** a new table `house` (`name` unique without regard to capitals, `colour` one of RED, GREEN, BLUE, YELLOW, ORANGE or PURPLE, `is_active`; a house is never deleted, only made inactive) and four columns on `student`: `house_id` (at most one house, links to `house`), `id_card_address` (at most 28 characters, checked by the program), `id_card_address_by_hand` (1 once a user typed it) and `id_card_address_check` (1 until a user saves it by hand). Students saved before get the full address cut at the end of a word within 28 characters and the check flag.

## 13. What has been tested

Tested on 24 December 2026 on Linux. Windows is checked in Stage 0.

- The whole script runs and passes SQLite's integrity and foreign key checks.
- 21 wrong actions were tried and all were refused. They include paying more than is owed, reusing a receipt number, editing or deleting a receipt, reopening a bounced receipt, refunding a pending cheque, changing the history, and importing the same punch twice.
- With 5,000 students, about 240,000 fee rows and 40,000 receipts, one student's fees took 0.2 ms, a name search 0.6 ms, and the full unpaid list about 0.33 seconds. A 4 GB PC will be slower, so the unpaid list must load in the background.
- The locked file made with the pinned package was opened by the separate SQLCipher 4.5.6 program with the right key. A wrong key was refused.
