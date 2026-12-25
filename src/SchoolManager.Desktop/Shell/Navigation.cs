using SchoolManager.Application.Security;

namespace SchoolManager.Desktop.Shell;

public enum PageId
{
    Home,
    Students,
    Fees,
    Attendance,
    Exams,
    Transport,
    DailyBook,
    Reports,
    Staff,
    Certificates,
    Backup,
    Settings,

    /// <summary>Opened from the info button in the top bar, not from the menu (DEC-44).</summary>
    About,
}

/// <summary>One line of the menu (UI_GUIDE.md section 2).</summary>
/// <param name="Lower">True for the group that stays at the bottom.</param>
public sealed record MenuItem(PageId Page, string Title, string Icon, bool Lower);

/// <summary>The menu, and which of its pages each role may open (ARCHITECTURE.md section 8).</summary>
public static class Navigation
{
    private static readonly MenuItem[] All =
    [
        new(PageId.Home, "Home", "IconHome", false),
        new(PageId.Students, "Students", "IconStudents", false),
        new(PageId.Fees, "Fees", "IconFees", false),
        new(PageId.Attendance, "Attendance", "IconAttendance", false),
        new(PageId.Exams, "Exams", "IconExams", false),
        new(PageId.Transport, "Transport", "IconTransport", false),
        new(PageId.DailyBook, "Daily book", "IconDailyBook", false),
        new(PageId.Reports, "Reports", "IconReports", false),
        new(PageId.Staff, "Staff & Payroll", "IconStaff", true),
        new(PageId.Certificates, "Certificates", "IconCertificates", true),
        new(PageId.Backup, "Backup", "IconBackup", true),
        new(PageId.Settings, "Settings", "IconSettings", true),
    ];

    /// <summary>UI-46, which every role may open.</summary>
    public static MenuItem About { get; } = new(PageId.About, "About and problem report", "IconInfo", false);

    public static IReadOnlyList<MenuItem> For(Role role) => All.Where(item => Shown(item.Page, role)).ToList();

    private static bool Shown(PageId page, Role role) => page switch
    {
        PageId.Home => true,
        PageId.Students => May(role, Verb.View, Area.StudentDetails),
        PageId.Fees => May(role, Verb.View, Area.FeesOwedAndReceipts) || May(role, Verb.Create, Area.FeeCollection),
        PageId.Attendance => May(role, Verb.View, Area.StudentAttendance, Area.StaffAttendance),
        PageId.Exams => May(role, Verb.View, Area.ExamSetup, Area.Marks, Area.FinalResults),
        PageId.Transport => May(role, Verb.View, Area.Transport),
        PageId.DailyBook => May(role, Verb.View, Area.DailyBook) || May(role, Verb.Create, Area.CashCount),
        // Reports print and export, so they are for those who may do that with something.
        PageId.Reports => May(role, Verb.Export, Enum.GetValues<Area>()),
        PageId.Staff => May(role, Verb.View, Area.StaffDetails, Area.Salaries),
        PageId.Certificates => May(role, Verb.View, Area.Certificates),
        PageId.Backup => May(role, Verb.Create, Area.Backup),
        // The accountant opens it only to look at the fee setup (DEC-53).
        PageId.Settings => May(role, Verb.View, Area.Settings, Area.FeeSetup),
        _ => false,
    };

    private static bool May(Role role, Verb verb, params Area[] areas) =>
        areas.Any(area => RolePermissions.For(role, new Permission(area, verb)) != Grant.No);
}
