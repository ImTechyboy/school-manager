using System.Globalization;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Application.Common;

/// <summary>Who may change a setting (BUSINESS_RULES.md section 12).</summary>
public enum SettingOwner
{
    Principal,
    PrincipalOrAdmin,
}

/// <summary>Reads a stored value. False if it is outside the allowed range.</summary>
public delegate bool SettingReader<T>(string text, out T value);

/// <summary>What every setting has, whatever its value is.</summary>
public interface ISetting
{
    string Key { get; }

    SettingOwner Owner { get; }
}

/// <summary>One setting: its key, who changes it, and how its text is read and written.</summary>
public sealed class Setting<T>(string key, SettingOwner owner, SettingReader<T> read, Func<T, string> write) : ISetting
{
    public string Key { get; } = key;

    public SettingOwner Owner { get; } = owner;

    public bool TryRead(string text, out T value) => read(text, out value);

    public string Write(T value) => write(value);
}

/// <summary>Typed values from <c>app_setting</c>, each with its allowed range.</summary>
public interface ISettings
{
    T Get<T>(Setting<T> setting);

    /// <summary>Saves a value, or says why it is not allowed. The caller checks the permission.</summary>
    Result Set<T>(Setting<T> setting, T value, CurrentUser user);
}

public enum MidYearJoiner
{
    FromJoiningMonth,
    FullYear,
}

public enum SiblingLeaves
{
    KeepToYearEnd,
    StopNextMonth,
}

/// <summary>Who may record or cancel staff leave (Issue 107, DEC-112). The Principal always may.</summary>
public enum LeaveBy
{
    Principal,
    PrincipalAdmin,
    AllOffice,
}

/// <summary>How the first rows of "Staff today" on Home are put (TASK-085).</summary>
public enum StaffTodayOrder
{
    ProblemsFirst,
    ByName,
    ByInTime,
}

/// <summary>How a certificate looks (DEC-121). The first three are ready designs. LETTERHEAD prints on the school's own picture.</summary>
public enum CertificateDesign
{
    Standard,
    Classic,
    Modern,
    Letterhead,
}

/// <summary>The three upright ID card styles (DEC-125, TASK-088): a colour band at the top, a round photo, or a stripe at the side.</summary>
public enum IdCardStyle
{
    Band,
    Round,
    Stripe,
}

/// <summary>Every setting kept in the database. <c>print.receipt_layout</c> is kept for each PC instead.</summary>
public static class Settings
{
    private const SettingOwner P = SettingOwner.Principal;
    private const SettingOwner A = SettingOwner.PrincipalOrAdmin;

    public static readonly Setting<SplitMode> SplitMode = Choice("fees.split_mode", P,
        ("A", Domain.Fees.SplitMode.PriorityOrder),
        ("B", Domain.Fees.SplitMode.Proportional),
        ("C", Domain.Fees.SplitMode.SchoolPercentages));

    public static readonly Setting<int> SplitOthersPercent = Number("fees.split_others_percent", P, 0, 100);

    public static readonly Setting<FineType> FineType = Choice("fees.fine_type", P,
        ("NONE", Domain.Fees.FineType.None), ("FIXED", Domain.Fees.FineType.Fixed), ("DAILY", Domain.Fees.FineType.Daily));

    public static readonly Setting<long> FineAmountPaise = WholeRupees("fees.fine_amount_paise", P);

    public static readonly Setting<int> FineGraceDays = Number("fees.fine_grace_days", P, 0, int.MaxValue);

    public static readonly Setting<long> FineMaxPaise = WholeRupees("fees.fine_max_paise", P);

    public static readonly Setting<long> AccountantLimitPaise = WholeRupees("fees.accountant_limit_paise", P);

    public static readonly Setting<long> BounceChargePaise = WholeRupees("fees.bounce_charge_paise", P);

    public static readonly Setting<MidYearJoiner> MidYearJoiner = Choice("fees.mid_year_joiner", P,
        ("FROM_JOINING_MONTH", Common.MidYearJoiner.FromJoiningMonth), ("FULL_YEAR", Common.MidYearJoiner.FullYear));

    public static readonly Setting<SiblingLeaves> SiblingLeaves = Choice("fees.sibling_leaves", P,
        ("KEEP_TO_YEAR_END", Common.SiblingLeaves.KeepToYearEnd), ("STOP_NEXT_MONTH", Common.SiblingLeaves.StopNextMonth));

    /// <summary>Null until setup saves it. Only the first day of a month is allowed (DEC-32).</summary>
    public static readonly Setting<DateOnly?> FeesStartDate = new(
        "fees.start_date",
        P,
        (string text, out DateOnly? value) =>
        {
            value = null;

            if (text.Length == 0)
            {
                return true;
            }

            if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || date.Day != 1)
            {
                return false;
            }

            value = date;
            return true;
        },
        value => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "");

    public static readonly Setting<int> AutoLockMinutes = Number("security.auto_lock_minutes", P, 1, 60);

    public static readonly Setting<bool> TeacherLogins = OnOff("security.teacher_logins", P);

    public static readonly Setting<int> AttendanceEditDays = Number("security.attendance_edit_days", P, 0, int.MaxValue);

    public static readonly Setting<TimeOnly> BackupDailyTime = new(
        "backup.daily_time",
        A,
        (string text, out TimeOnly value) =>
            TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out value),
        value => value.ToString("HH:mm", CultureInfo.InvariantCulture));

    /// <summary>Empty means backups are not set up (DEC-30).</summary>
    public static readonly Setting<string> BackupFolder = new(
        "backup.folder",
        A,
        (string text, out string value) =>
        {
            value = text;
            return true;
        },
        value => value);

    public static readonly Setting<int> BackupKeepDaily = Number("backup.keep_daily", A, 1, int.MaxValue);

    public static readonly Setting<int> BackupKeepMonthly = Number("backup.keep_monthly", A, 1, int.MaxValue);

    public static readonly Setting<int> UsbReminderDays = Number("backup.usb_reminder_days", A, 1, int.MaxValue);

    /// <summary>Days from 1 (Monday) to 7 (Sunday), stored with commas between them.</summary>
    public static readonly Setting<IReadOnlyList<int>> WeeklyOffDays = new(
        "calendar.weekly_off_days",
        A,
        (string text, out IReadOnlyList<int> value) =>
        {
            var parts = text.Split(',');
            var days = new List<int>(parts.Length);

            foreach (var part in parts)
            {
                if (part is not [>= '1' and <= '7'] || days.Contains(part[0] - '0'))
                {
                    value = [];
                    return false;
                }

                days.Add(part[0] - '0');
            }

            value = days;
            return true;
        },
        value => string.Join(',', value));

    public static readonly Setting<int> ExamPassPercent = Number("exam.pass_percent", P, 0, 100);

    public static readonly Setting<LeaveBy> StaffLeaveBy = Choice("staff.leave_by", P,
        ("PRINCIPAL", LeaveBy.Principal), ("PRINCIPAL_ADMIN", LeaveBy.PrincipalAdmin), ("ALL_OFFICE", LeaveBy.AllOffice));

    /// <summary>The order of the staff on the "Staff today" card of Home and in the Today tab of staff attendance (TASK-085). Changed by the Principal.</summary>
    public static readonly Setting<StaffTodayOrder> HomeStaffTodayOrder = Choice("home.staff_today_order", P,
        ("PROBLEMS_FIRST", StaffTodayOrder.ProblemsFirst), ("BY_NAME", StaffTodayOrder.ByName), ("BY_IN_TIME", StaffTodayOrder.ByInTime));

    public static readonly Setting<bool> ReceiptHindi = OnOff("print.receipt_hindi", A);

    public static readonly Setting<CertificateDesign> CertificateDesign = Choice("certificates.design", P,
        ("STANDARD", Common.CertificateDesign.Standard), ("CLASSIC", Common.CertificateDesign.Classic),
        ("MODERN", Common.CertificateDesign.Modern), ("LETTERHEAD", Common.CertificateDesign.Letterhead));

    public static readonly Setting<IdCardStyle> IdCardsStyle = Choice("idcards.style", P,
        ("BAND", IdCardStyle.Band), ("ROUND", IdCardStyle.Round), ("STRIPE", IdCardStyle.Stripe));

    /// <summary>One of the 10 school colours of the ID cards, 1 to 10 (TASK-088).</summary>
    public static readonly Setting<int> IdCardsColour = Number("idcards.colour", P, 1, 10);

    /// <summary>ON: a student with a house takes the colour of the house on the ID card.</summary>
    public static readonly Setting<bool> IdCardsUseHouses = OnOff("idcards.use_houses", P);

    /// <summary>The attachment of the school's letterhead picture. Null until one is chosen.</summary>
    public static readonly Setting<long?> LetterheadId = new(
        "certificates.letterhead_id",
        P,
        (string text, out long? value) =>
        {
            value = null;

            if (text.Length == 0)
            {
                return true;
            }

            if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            {
                return false;
            }

            value = id;
            return true;
        },
        value => value?.ToString(CultureInfo.InvariantCulture) ?? "");

    /// <summary>Whole millimetres kept empty at the top and the bottom of a letterhead, 0 to 100.</summary>
    public static readonly Setting<int> LetterheadTopMm = Number("certificates.letterhead_top_mm", P, 0, 100);

    public static readonly Setting<int> LetterheadBottomMm = Number("certificates.letterhead_bottom_mm", P, 0, 100);

    /// <summary>
    /// Minutes after the shift start (1 to 480) after which a first punch waits for the Principal (TASK-086). Null, kept as empty
    /// text, means it is off.
    /// </summary>
    public static readonly Setting<int?> FirstPunchCutoffMinutes = new(
        "attendance.first_punch_cutoff_minutes",
        P,
        (string text, out int? value) =>
        {
            value = null;

            if (text.Length == 0)
            {
                return true;
            }

            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) || minutes is < 1 or > 480)
            {
                return false;
            }

            value = minutes;
            return true;
        },
        value => value?.ToString(CultureInfo.InvariantCulture) ?? "");

    /// <summary>A punch before this day is a bad date (TASK-078). Changed by the Principal.</summary>
    public static readonly Setting<DateOnly> FirstValidDate = new(
        "attendance.first_valid_date",
        P,
        (string text, out DateOnly value) =>
            DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out value),
        value => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    /// <summary>Every setting above. It must stay below them.</summary>
    public static readonly IReadOnlyList<ISetting> All =
        typeof(Settings).GetFields().Select(field => field.GetValue(null)).OfType<ISetting>().ToList();

    private static Setting<int> Number(string key, SettingOwner owner, int minimum, int maximum) => new(
        key,
        owner,
        (string text, out int value) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
            && value >= minimum && value <= maximum,
        value => value.ToString(CultureInfo.InvariantCulture));

    // NumberStyles.None allows digits only, so an amount below zero is refused. Fees are whole rupees
    // (RULE-13), so paise are refused too (DEC-34).
    private static Setting<long> WholeRupees(string key, SettingOwner owner) => new(
        key,
        owner,
        (string text, out long value) =>
            long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value % 100 == 0,
        value => value.ToString(CultureInfo.InvariantCulture));

    private static Setting<T> Choice<T>(string key, SettingOwner owner, params (string Text, T Value)[] choices)
        where T : struct, Enum => new(
            key,
            owner,
            (string text, out T value) =>
            {
                var found = Array.FindIndex(choices, choice => choice.Text == text);
                value = found < 0 ? default : choices[found].Value;
                return found >= 0;
            },
            value => Array.Find(choices, choice => EqualityComparer<T>.Default.Equals(choice.Value, value)).Text ?? "");

    private static Setting<bool> OnOff(string key, SettingOwner owner) => new(
        key,
        owner,
        (string text, out bool value) =>
        {
            value = text == "ON";
            return value || text == "OFF";
        },
        value => value ? "ON" : "OFF");
}
