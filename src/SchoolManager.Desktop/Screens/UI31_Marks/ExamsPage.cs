using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI30_ExamSetup;
using SchoolManager.Desktop.Screens.UI32_Results;
using SchoolManager.Desktop.Screens.UI33_ReportCards;

namespace SchoolManager.Desktop.Screens.UI31_Marks;

/// <summary>
/// The Exams page: "Enter marks" (UI-31) for everyone who may, and "Exam setup" (UI-30) for the principal and an admin. A
/// teacher sees the marks and the report cards of their own classes. "Results" (UI-32) is for the principal and an admin. A tab is not left with typed work
/// without a question.
/// </summary>
public sealed class ExamsPage : UserControl, IUnsavedWork, IPageFooter, IFitsNarrow
{
    private readonly SegmentedChoice _choice = new() { Name = "ExamTabs", IsTabStrip = true, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly List<UserControl> _tabs = [];
    private int _shown = -1;

    public ExamsPage(IMarksStore marks, IExamStore exams, IClock clock, CurrentUser user, IResultsStore? results = null, long? wantedSection = null, ReportCardsPage? reportCards = null)
    {
        ArgumentNullException.ThrowIfNull(marks);
        ArgumentNullException.ThrowIfNull(exams);
        ArgumentNullException.ThrowIfNull(user);
        Focusable = false;
        var names = new List<string>();

        if (RolePermissions.For(user.Role, ReadMarkChoicesAction.Permission) != Grant.No)
        {
            Marks = new MarksPage(marks, clock, user) { WantedSection = wantedSection };
            _tabs.Add(Marks);
            names.Add("Marks");
        }

        if (RolePermissions.For(user.Role, ReadExamSetupAction.Permission) != Grant.No)
        {
            Setup = new ExamSetupPage(exams, user);
            _tabs.Add(Setup);
            names.Add("Exam setup");
        }

        if (results is not null && RolePermissions.For(user.Role, ReadResultsAction.Permission) != Grant.No)
        {
            Results = new ResultsPage(results, user);
            _tabs.Add(Results);
            names.Add("Results");
            Results.MainButtonChanged += (_, _) => MainButtonChanged?.Invoke(this, EventArgs.Empty);
        }

        if (reportCards is not null && RolePermissions.For(user.Role, ReadMarkChoicesAction.Permission) != Grant.No)
        {
            ReportCards = reportCards;
            _tabs.Add(reportCards);
            names.Add("Report cards");
            reportCards.MainButtonChanged += (_, _) => MainButtonChanged?.Invoke(this, EventArgs.Empty);
        }

        foreach (var name in names)
        {
            _choice.Items.Add(name);
        }

        _choice.SelectionChanged += (_, _) => Choose(_choice.SelectedIndex);
        var page = new StackPanel();

        if (_tabs.Count > 1)
        {
            page.Children.Add(_choice);
        }

        page.Children.Add(_body);
        Content = page;
        _choice.SelectedIndex = 0;

        if (_tabs.Count == 1)
        {
            Choose(0);
        }

        if (Marks is not null)
        {
            Marks.MainButtonChanged += (_, _) => MainButtonChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? MainButtonChanged;

    public MarksPage? Marks { get; }

    public ExamSetupPage? Setup { get; }

    public SegmentedChoice Tabs => _choice;

    public ResultsPage? Results { get; }

    public ReportCardsPage? ReportCards { get; }

    public Button? MainButton => _body.Content == Results && Results is not null ? Results.MainButton
        : _body.Content == ReportCards && ReportCards is not null ? ReportCards.MainButton : null;

    /// <summary>
    /// A tab that fits a window down to 540 says so (Issue 253); the others keep the least width of 992 and scroll sideways. The window
    /// asks again when the tab changes.
    /// </summary>
    public bool FitsNarrow => (_body.Content as IFitsNarrow)?.FitsNarrow == true;

    public string Status => _body.Content == Marks && Marks is not null ? Marks.Status
        : _body.Content == Results && Results is not null ? Results.Status
        : _body.Content == ReportCards && ReportCards is not null ? ReportCards.Status : string.Empty;

    /// <summary>Asks "Leave without saving?" before a tab is left with typed work. False if the user stays. Set by the checks.</summary>
    public Func<bool>? AskToLeave { get; set; }

    public bool HasUnsavedWork => (_body.Content as IUnsavedWork)?.HasUnsavedWork == true;

    private void Choose(int tab)
    {
        if (tab < 0 || tab == _shown)
        {
            return;
        }

        if (_body.Content is IUnsavedWork { HasUnsavedWork: true }
            && !(AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))())
        {
            _choice.SelectedIndex = _shown;
            return;
        }

        _shown = tab;
        _body.Content = _tabs[tab];
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }
}
