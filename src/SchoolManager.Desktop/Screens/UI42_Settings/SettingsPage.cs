using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI29_Machines;
using SchoolManager.Desktop.Screens.UI20_FeeSetup;
using SchoolManager.Desktop.Screens.UI43_Users;
using SchoolManager.Desktop.Screens.UI44_History;
using SchoolManager.Desktop.Screens.UI45_NewYear;
using SchoolManager.Domain.Licence;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>Where UI-42 reads and saves.</summary>
public sealed record SettingsParts(
    IClassStore Classes,
    ISubjectStore Subjects,
    ISchoolStore School,
    IHolidayStore Holidays,
    IUnitOfWorkFactory Work,
    IPcSettings Pc,
    IReceiptPrinter Printer,
    IFeeSetupStore Fees,
    IFeePercents Percents,
    IClock Clock,
    ILicenceStore Licence,
    IHistoryRecords History)
{
    /// <summary>What licence keys are checked with. Tests pass in their own.</summary>
    public string PublicKey { get; init; } = LicenceKey.AppPublicKey;

    /// <summary>Class teachers and subject teachers under Classes. Null leaves them out.</summary>
    public IClassTeacherStore? Teachers { get; init; }
    public IExamStore? Exams { get; init; }

    /// <summary>"New school year". Null leaves it out.</summary>
    public NewYearParts? NewYear { get; init; }

    /// <summary>Houses (TASK-087). Null leaves the section out.</summary>
    public IHouseStore? Houses { get; init; }

    /// <summary>The link to the machines, for Test connection. Null in Practice mode, which never reads a machine.</summary>
    public MachineLinkServices? MachineLink { get; init; }
}

/// <summary>
/// UI-42: the sections of TASK-020 and TASK-021, each with its own Save. The other sections belong to
/// their own tickets. An admin sees only those holding settings marked A, and History (UI-44) and Users
/// (UI-43), which open here too. The accountant sees only Fees.
/// </summary>
public sealed class SettingsPage : UserControl, IPageFooter, IFitsNarrow
{
    private readonly SegmentedChoice _tabs = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ContentControl _body = new() { IsTabStop = false, Margin = new Thickness(0, 12, 0, 0) };
    private readonly List<Func<FrameworkElement>> _sections = [];
    private int _shown = -1;

    public SettingsPage(SettingsParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        var all = RolePermissions.For(user.Role, SaveClassesAction.Permission) == Grant.Yes;
        var marked = RolePermissions.For(user.Role, SaveClassesAction.Permission) != Grant.No;
        var fees = RolePermissions.For(user.Role, ReadFeeTypesAction.Permission) == Grant.Yes;

        void Section(string name, bool shown, Func<FrameworkElement> make)
        {
            if (shown)
            {
                _tabs.Items.Add(name);
                _sections.Add(make);
            }
        }

        Section("School", all, () => new SchoolSection(parts.School, user, parts.PublicKey));
        Section("Classes", all, () => new ClassesSection(
            new ClassesViewModel(parts.Classes, user),
            parts.Teachers is { } teachers ? new TeachersPanel(teachers, user) : null));
        Section("Subjects", all, () => new SubjectsSection(new SubjectsViewModel(parts.Classes, parts.Subjects, user)));
        Section("Calendar and holidays", marked, () => new CalendarSection(parts.Work, parts.Holidays, user));
        Section("Houses", marked && parts.Houses is not null, () => new HousesSection(parts.Houses!, user));
        Section("Fees", fees, () => new FeeSetupView(parts.Fees, parts.Work, parts.Percents, user));
        Section(
            "Grades",
            RolePermissions.For(user.Role, ReadGradeScaleAction.Permission) != Grant.No && parts.Exams is not null,
            () => new GradesSection(parts.Exams!, user));
        Section("Security", all, () => new SecuritySection(parts.Work, user));
        Section("Printing", marked, () => new PrintingSection(parts.Work, parts.Pc, parts.Printer, user));
        Section("Licence", all, () => new LicenceSection(parts.Licence, user, parts.PublicKey));
        Section(
            "Staff attendance",
            RolePermissions.For(user.Role, ReadMachinesAction.Permission) != Grant.No,
            () => new MachinesSection(parts.Work, parts.Clock, user, parts.MachineLink));
        Section(
            "New school year",
            RolePermissions.For(user.Role, ReadNewYearAction.Permission) == Grant.Yes && parts.NewYear is not null,
            () => new NewYearSection(parts.NewYear!, user));
        Section(
            "History",
            RolePermissions.For(user.Role, ReadHistoryAction.Permission) != Grant.No,
            () => new HistoryView(parts.History, user));
        Section(
            "Users",
            RolePermissions.For(user.Role, ReadUsersAction.Permission) != Grant.No,
            () => new UsersSection(parts.Work, parts.Clock, user));

        // Each as wide as its own words: equal widths would cut "Calendar and holidays" on a small screen.
        _tabs.WrapAsTabs();
        _tabs.SelectionChanged += (_, _) => Choose(_tabs.SelectedIndex);
        var page = new StackPanel();
        page.Children.Add(_tabs);
        page.Children.Add(_body);
        Content = page;
        _tabs.SelectedIndex = 0;
    }

    // The sections that do not fit a half-width window yet keep the least width of 992 and scroll sideways, so nothing is cut off.
    // They come one by one (Issue 253 part 2); the other sections are checked by SettingsCheck.HalfWidth.
    private static readonly string[] NotYet = ["Classes", "Subjects", "Fees", "Licence", "Staff attendance", "New school year"];

    /// <summary>True while the section shown fits a window down to 540 (Issue 253, DEC-155).</summary>
    public bool FitsNarrow => _tabs.SelectedItem is string name && !NotYet.Contains(name);

    public Button? MainButton => _body.Content switch
    {
        IPageFooter own => own.MainButton,
        ISettingsSection form => form.SaveButton,
        UsersSection users => users.AddButton,
        _ => null,
    };

    public Button? NewButton => _body.Content switch
    {
        IPageFooter own => own.NewButton,
        UsersSection users => users.AddButton,
        _ => null,
    };

    public event EventHandler? MainButtonChanged;

    /// <summary>Asks before one form is left with changes not saved. False if the user stays.</summary>
    public Func<bool>? AskToLeave { get; set; }

    private void Choose(int tab)
    {
        if (tab == _shown || tab < 0)
        {
            return;
        }

        if (_body.Content is IUnsavedWork { HasUnsavedWork: true }
            && !(AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))())
        {
            _tabs.SelectedIndex = _shown;
            return;
        }

        _shown = tab;
        var section = _sections[tab]();

        // A section with tabs of its own has another Save on each.
        if (section is IPageFooter own)
        {
            own.MainButtonChanged += (_, _) => MainButtonChanged?.Invoke(this, EventArgs.Empty);
        }

        _body.Content = section;
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }
}
