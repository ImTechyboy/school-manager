using Dapper;
using Microsoft.Data.Sqlite;

namespace SchoolManager.Data.Connection;

/// <summary>The rows a new database starts with (SCHEMA.md section 11).</summary>
internal static class FirstRunRows
{
    /// <summary>User 1, "System". It owns rows made by the app itself and cannot log in.</summary>
    private const int SystemUser = 1;

    // TBL-45 needs a start and an end time, and the specs give none. The school changes these on UI-29.
    private const string ShiftStart = "08:00";
    private const string ShiftEnd = "14:00";

    // BUSINESS_RULES.md section 12. print.receipt_layout is left out: it is kept for each PC, not here.
    // backup.folder and fees.start_date are empty until the Setup Wizard sets them.
    private static readonly (string Key, string Value)[] Settings =
    [
        ("fees.split_mode", "A"),
        ("fees.split_others_percent", "10"),
        ("fees.fine_type", "NONE"),
        ("fees.fine_amount_paise", "0"),
        ("fees.fine_grace_days", "0"),
        ("fees.fine_max_paise", "0"),
        ("fees.accountant_limit_paise", "0"),
        ("fees.bounce_charge_paise", "0"),
        ("fees.mid_year_joiner", "FROM_JOINING_MONTH"),
        ("fees.sibling_leaves", "KEEP_TO_YEAR_END"),
        ("fees.start_date", ""),
        ("security.auto_lock_minutes", "10"),
        ("security.teacher_logins", "OFF"),
        ("security.attendance_edit_days", "7"),
        ("backup.daily_time", "13:00"),
        ("backup.folder", ""),
        ("backup.keep_daily", "14"),
        ("backup.keep_monthly", "12"),
        ("backup.usb_reminder_days", "7"),
        ("calendar.weekly_off_days", "7"),
        ("exam.pass_percent", "33"),
        ("print.receipt_hindi", "OFF"),
        ("staff.leave_by", "PRINCIPAL"),
        ("home.staff_today_order", "PROBLEMS_FIRST"),
        ("attendance.first_punch_cutoff_minutes", ""),
        ("attendance.first_valid_date", "2020-01-01"),
        ("certificates.design", "STANDARD"),
        ("certificates.letterhead_id", ""),
        ("certificates.letterhead_top_mm", "40"),
        ("certificates.letterhead_bottom_mm", "25"),
        ("idcards.style", "BAND"),
        ("idcards.colour", "1"),
        ("idcards.use_houses", "OFF"),
    ];

    public static void Add(SqliteConnection connection, SqliteTransaction transaction, string now)
    {
        void Insert(string sql, object row) => connection.Execute(sql, row, transaction);

        Insert(
            """
            INSERT INTO app_user (id, username, display_name, role, must_change_password, created_at, created_by)
            VALUES (@User, 'system', 'System', 'SYSTEM', 0, @Now, @User);
            """,
            new { User = SystemUser, Now = now });

        string[] classes = ["Nursery", "LKG", "UKG", .. Enumerable.Range(1, 12).Select(number => $"Class {number}")];

        foreach (var (name, order) in classes.Select((name, index) => (name, index + 1)))
        {
            Insert(
                "INSERT INTO class_level (name, sort_order, created_at, created_by) VALUES (@Name, @Order, @Now, @User);",
                new { Name = name, Order = order, Now = now, User = SystemUser });
        }

        foreach (var name in new[] { "Science", "Commerce", "Arts" })
        {
            Insert(
                "INSERT INTO stream (name, created_at, created_by) VALUES (@Name, @Now, @User);",
                new { Name = name, Now = now, User = SystemUser });
        }

        // In priority order. Previous dues, late fines and bounce charges get no sibling discount.
        (string Name, string Kind, bool Sibling)[] heads =
        [
            ("Previous dues", "PREVIOUS_DUES", false),
            ("Tuition", "REGULAR", true),
            ("Transport", "TRANSPORT", true),
            ("Exam", "REGULAR", true),
            ("Computer", "REGULAR", true),
            ("Late fine", "LATE_FINE", false),
            ("Bounce charge", "BOUNCE_CHARGE", false),
        ];

        foreach (var (head, priority) in heads.Select((head, index) => (head, index + 1)))
        {
            Insert(
                """
                INSERT INTO fee_head (name, kind, priority, sibling_discount_applies, created_at, created_by)
                VALUES (@Name, @Kind, @Priority, @Sibling, @Now, @User);
                """,
                new { head.Name, head.Kind, Priority = priority, head.Sibling, Now = now, User = SystemUser });
        }

        AddGradeScale(connection, transaction, now);

        foreach (var name in new[] { "Teachers", "Office", "Drivers" })
        {
            Insert(
                """
                INSERT INTO shift_group (name, start_time, end_time, created_at, created_by)
                VALUES (@Name, @Start, @End, @Now, @User);
                """,
                new { Name = name, Start = ShiftStart, End = ShiftEnd, Now = now, User = SystemUser });
        }

        // PF and ESI are a share of Basic (RULE-39). The other parts are fixed amounts.
        (string Name, string Kind, string Calculation, bool Reduces, bool Basic)[] parts =
        [
            ("Basic", "EARNING", "FIXED", true, true),
            ("HRA", "EARNING", "FIXED", true, false),
            ("Other allowance", "EARNING", "FIXED", true, false),
            ("PF", "DEDUCTION", "PERCENT_OF_BASIC", false, false),
            ("ESI", "DEDUCTION", "PERCENT_OF_BASIC", false, false),
            ("Professional tax", "DEDUCTION", "FIXED", false, false),
        ];

        foreach (var (part, order) in parts.Select((part, index) => (part, index + 1)))
        {
            Insert(
                """
                INSERT INTO salary_component
                    (name, kind, calculation, reduces_with_absence, is_basic, sort_order, created_at, created_by)
                VALUES (@Name, @Kind, @Calculation, @Reduces, @Basic, @Order, @Now, @User);
                """,
                new { part.Name, part.Kind, part.Calculation, part.Reduces, part.Basic, Order = order, Now = now, User = SystemUser });
        }

        foreach (var name in new[] { "Electricity", "Repairs", "Stationery", "Fuel", "Other" })
        {
            Insert(
                "INSERT INTO expense_category (name, created_at, created_by) VALUES (@Name, @Now, @User);",
                new { Name = name, Now = now, User = SystemUser });
        }

        foreach (var (key, value) in Settings)
        {
            Insert(
                "INSERT INTO app_setting (key, value, updated_at, updated_by) VALUES (@Key, @Value, @Now, @User);",
                new { Key = key, Value = value, Now = now, User = SystemUser });
        }
    }

    // The starter grades of RULE-34. Each number is the lowest percentage for that grade, times 100.
    private static void AddGradeScale(SqliteConnection connection, SqliteTransaction transaction, string now)
    {
        var scale = connection.ExecuteScalar<long>(
            """
            INSERT INTO grade_scale (name, created_at, created_by) VALUES ('Standard', @Now, @User)
            RETURNING id;
            """,
            new { Now = now, User = SystemUser },
            transaction);

        (string Grade, int Minimum)[] bands =
        [
            ("A1", 9100), ("A2", 8100), ("B1", 7100), ("B2", 6100), ("C1", 5100), ("C2", 4100), ("D", 3300), ("E", 0),
        ];

        foreach (var (grade, minimum) in bands)
        {
            connection.Execute(
                "INSERT INTO grade_band (grade_scale_id, grade, min_percent_x100) VALUES (@Scale, @Grade, @Minimum);",
                new { Scale = scale, Grade = grade, Minimum = minimum },
                transaction);
        }
    }
}
