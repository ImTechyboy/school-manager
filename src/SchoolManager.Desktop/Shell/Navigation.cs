using SchoolManager.Application.Security;
using SchoolManager.Domain.Students;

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

/// <summary>A screen that the quick search can open.</summary>
/// <param name="IsPart">True for a part of the page, such as a tab. The title says which one.</param>
public sealed record SearchPlace(string Title, PageId Page, bool IsPart = false);

/// <summary>The menu, and which of its pages each role may open (ARCHITECTURE.md section 8).</summary>
public static class Navigation
{
    // Parts of the Students page, and the tabs of Fees (DEC-79).
    public const string NewAdmission = "New admission";
    public const string ImportStudents = "Import students";
    public const string CollectFee = "Collect fee";
    public const string Receipts = "Receipts";
    public const string Cheques = "Cheques";
    public const string UnpaidFees = "Unpaid fees";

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

    /// <summary>The screens of this role where every typed word starts a word of the name.</summary>
    public static IReadOnlyList<SearchPlace> Find(Role role, string text)
    {
        var words = TextCleaner.Clean(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return words.Length == 0
            ? []
            : Places(role)
                .Where(place => words.All(word => place.Title.Split(' ').Any(part => part.StartsWith(word, StringComparison.OrdinalIgnoreCase))))
                .ToList();
    }

    private static IEnumerable<SearchPlace> Places(Role role)
    {
        var parts = new List<SearchPlace>();

        if (May(role, Verb.Create, Area.StudentDetails))
        {
            parts.Add(new(NewAdmission, PageId.Students, IsPart: true));
            parts.Add(new(ImportStudents, PageId.Students, IsPart: true));
        }

        if (May(role, Verb.Create, Area.FeeCollection))
        {
            parts.AddRange(new[] { CollectFee, Receipts, Cheques, UnpaidFees }.Select(tab => new SearchPlace(tab, PageId.Fees, IsPart: true)));
        }

        return For(role).Append(About).Select(item => new SearchPlace(item.Title, item.Page)).Concat(parts);
    }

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
