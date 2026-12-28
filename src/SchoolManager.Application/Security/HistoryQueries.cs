using SchoolManager.Application.Common;

namespace SchoolManager.Application.Security;

/// <summary>The "Type" filter of UI-44.</summary>
public enum HistoryKind
{
    Students,
    Fees,
    School,
    Users,
    Backups,
}

/// <summary>What UI-44 looks for. An empty part is not looked at.</summary>
/// <param name="To">This day is still in.</param>
public sealed record HistoryFilter(
    DateOnly? From = null, DateOnly? To = null, long? UserId = null, HistoryKind? Kind = null, bool OldestFirst = false);

/// <summary>One value, before and after. Null where there was none.</summary>
public sealed record HistoryValue(string Name, string? Before, string? After);

/// <summary>One line of the history, in plain words.</summary>
/// <param name="About">Whose record it is, such as a student or a receipt number.</param>
/// <param name="IsHidden">The reader may not see the details. They were left out when it was read (DEC-82).</param>
public sealed record HistoryLine(
    long Id, DateTimeOffset At, string User, string What, string? About, string? Reason, bool IsHidden,
    IReadOnlyList<HistoryValue> Values);

/// <param name="Lines">Those of this page only.</param>
/// <param name="Count">On all pages.</param>
/// <param name="Page">Starts at 1. The last page, if there are fewer than was asked for.</param>
/// <param name="Any">Whether the school has any history at all.</param>
public sealed record HistoryPage(IReadOnlyList<HistoryLine> Lines, int Count, int Page, bool Any);

public sealed record HistoryUser(long Id, string Name);

/// <summary>
/// Which details a role may read. Anything not named here is hidden, so a new kind of record stays
/// hidden until somebody decides otherwise.
/// </summary>
/// <param name="Everything">True for a role that sees all areas. Nothing is hidden then.</param>
public sealed record HistoryAccess(bool Everything, IReadOnlyList<string> Entities, IReadOnlyList<string> Settings)
{
    public const string Setting = "app_setting";

    // Each kind of record, its type in the filter, and the area of the role table that shows its
    // details. Null means that everyone who may open the history may read them.
    private static readonly Dictionary<string, (HistoryKind Kind, Area? Area)> Known = new()
    {
        ["student"] = (HistoryKind.Students, Area.StudentDetails),
        ["guardian"] = (HistoryKind.Students, Area.StudentDetails),
        ["enrolment"] = (HistoryKind.Students, Area.StudentDetails),
        ["student_subject"] = (HistoryKind.Students, Area.StudentDetails),
        ["family"] = (HistoryKind.Students, Area.StudentDetails),
        ["import_batch"] = (HistoryKind.Students, Area.StudentDetails),
        ["attendance_register"] = (HistoryKind.Students, Area.StudentAttendance),
        ["student_document"] = (HistoryKind.Students, Area.StudentDocuments),
        ["attachment"] = (HistoryKind.Students, Area.StudentDocuments),
        ["certificate"] = (HistoryKind.Students, Area.Certificates),
        ["id_card_export"] = (HistoryKind.Students, Area.Certificates),
        ["receipt"] = (HistoryKind.Fees, Area.FeesOwedAndReceipts),
        ["refund"] = (HistoryKind.Fees, Area.FeesOwedAndReceipts),
        ["expense"] = (HistoryKind.Fees, Area.DailyBook),
        ["cash_movement"] = (HistoryKind.Fees, Area.DailyBook),
        ["expense_category"] = (HistoryKind.Fees, Area.DailyBook),
        ["payroll_run"] = (HistoryKind.Fees, Area.Salaries),
        ["payslip"] = (HistoryKind.Fees, Area.Salaries),
        ["payslip_line"] = (HistoryKind.Fees, Area.Salaries),
        ["cash_day"] = (HistoryKind.Fees, Area.DailyBook),
        ["charge"] = (HistoryKind.Fees, Area.FeesOwedAndReceipts),
        ["charge_adjustment"] = (HistoryKind.Fees, Area.FeesOwedAndReceipts),
        ["concession"] = (HistoryKind.Fees, Area.FeesOwedAndReceipts),
        ["fee_opt_out"] = (HistoryKind.Fees, Area.FeesOwedAndReceipts),
        ["fee_head"] = (HistoryKind.Fees, Area.FeeSetup),
        ["fee_plan"] = (HistoryKind.Fees, Area.FeeSetup),
        ["sibling_discount_rule"] = (HistoryKind.Fees, Area.FeeSetup),
        ["financial_year"] = (HistoryKind.Fees, null),
        [Setting] = (HistoryKind.School, null),
        ["pc_setting"] = (HistoryKind.School, null),
        ["school_profile"] = (HistoryKind.School, null),
        ["academic_year"] = (HistoryKind.School, null),
        ["class_level"] = (HistoryKind.School, null),
        ["class_section"] = (HistoryKind.School, null),
        ["section_teacher"] = (HistoryKind.School, null),
        ["class_subject"] = (HistoryKind.School, null),
        ["subject"] = (HistoryKind.School, null),
        ["exam"] = (HistoryKind.School, Area.ExamSetup),
        ["exam_class"] = (HistoryKind.School, Area.ExamSetup),
        ["mark"] = (HistoryKind.Students, Area.Marks),
        ["activity_grade"] = (HistoryKind.Students, Area.Marks),
        ["report_remark"] = (HistoryKind.Students, Area.Marks),
        ["final_result"] = (HistoryKind.Students, Area.FinalResults),
        ["grade_scale"] = (HistoryKind.School, Area.ExamSetup),
        ["holiday"] = (HistoryKind.School, null),
        ["house"] = (HistoryKind.School, null),
        ["vehicle"] = (HistoryKind.School, Area.Transport),
        ["bus_route"] = (HistoryKind.School, Area.Transport),
        ["bus_stop"] = (HistoryKind.School, Area.Transport),
        ["student_transport"] = (HistoryKind.Students, Area.Transport),
        ["setup"] = (HistoryKind.School, null),
        ["app_user"] = (HistoryKind.Users, null),
        ["staff"] = (HistoryKind.Users, Area.StaffDetails),
        ["salary_component"] = (HistoryKind.Users, Area.Salaries),
        ["staff_salary"] = (HistoryKind.Users, Area.Salaries),
        ["staff_advance"] = (HistoryKind.Users, Area.Salaries),
        ["staff_leave"] = (HistoryKind.Users, Area.StaffAttendance),
        ["staff_attendance"] = (HistoryKind.Users, Area.StaffAttendance),
        ["shift_group"] = (HistoryKind.School, Area.MachinesAndShifts),
        ["attendance_machine"] = (HistoryKind.School, Area.MachinesAndShifts),
        ["machine_user"] = (HistoryKind.School, Area.MachinesAndShifts),
        ["backup_log"] = (HistoryKind.Backups, null),
        ["recovery_copy"] = (HistoryKind.Backups, null),
        ["clock"] = (HistoryKind.Backups, null),
        ["database"] = (HistoryKind.Backups, null),
    };

    public static HistoryAccess For(Role role)
    {
        bool May(Area? area) => area is not { } one || RolePermissions.For(role, new Permission(one, Verb.View)) != Grant.No;

        // An admin's grant is only for the items marked A (ARCHITECTURE.md section 8).
        var settings = RolePermissions.For(role, new Permission(Area.Settings, Verb.View));
        var entities = Known.Where(one => one.Key != Setting && May(one.Value.Area)).Select(one => one.Key).ToList();

        return new HistoryAccess(
            settings == Grant.Yes && entities.Count == Known.Count - 1,
            entities,
            settings == Grant.No
                ? []
                : Common.Settings.All.Where(one => settings == Grant.Yes || one.Owner == SettingOwner.PrincipalOrAdmin)
                    .Select(one => one.Key).ToList());
    }

    /// <summary>The records of one type.</summary>
    public static IReadOnlyList<string> Of(HistoryKind kind) =>
        Known.Where(one => one.Value.Kind == kind).Select(one => one.Key).ToList();

    public static bool IsKnown(string entity) => Known.ContainsKey(entity);
}

/// <summary>The permanent history (TBL-08). It is only ever read here, and nobody waits while it is.</summary>
public interface IHistoryRecords
{
    /// <summary>One page, the newest first unless the filter says otherwise. What the reader may not see is not read.</summary>
    Result<HistoryPage> Read(HistoryFilter filter, int page, HistoryAccess access);

    /// <summary>Everybody who has a login, the switched-off ones too, and the app itself.</summary>
    Result<IReadOnlyList<HistoryUser>> Users();

    /// <summary>
    /// The number of the first row that was changed, or follows a removed one. Null if all are good.
    /// Others can go on saving while it reads (DEC-34).
    /// </summary>
    Result<long?> FirstBadRow();
}

/// <summary>UI-44.</summary>
public sealed class ReadHistoryAction(IHistoryRecords records) : IAction
{
    public const string WrongDates = "The first date is after the last date.";

    public static Permission Permission => new(Area.History, Verb.View);

    public async Task<Result<HistoryPage>> RunAsync(CurrentUser user, HistoryFilter filter, int page)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var allowed = RolePermissions.Check<ReadHistoryAction>(user);

        return allowed.IsSuccess
            ? await Task.Run(() => records.Read(filter, page, HistoryAccess.For(user.Role)))
            : Result.Failure<HistoryPage>(allowed.Error!);
    }

    public async Task<Result<IReadOnlyList<HistoryUser>>> UsersAsync(CurrentUser user)
    {
        var allowed = RolePermissions.Check<ReadHistoryAction>(user);

        return allowed.IsSuccess
            ? await Task.Run(records.Users)
            : Result.Failure<IReadOnlyList<HistoryUser>>(allowed.Error!);
    }
}

/// <summary>"Check history" (RULE-42). The value is the first bad row, or null if all are good.</summary>
public sealed class CheckHistoryAction(IHistoryRecords records) : IAction
{
    public static Permission Permission => new(Area.History, Verb.View);

    public async Task<Result<long?>> RunAsync(CurrentUser user)
    {
        var allowed = RolePermissions.Check<CheckHistoryAction>(user);

        return allowed.IsSuccess ? await Task.Run(records.FirstBadRow) : Result.Failure<long?>(allowed.Error!);
    }
}
