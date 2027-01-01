using System.IO;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI29_Machines;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-056: UI-29, Machines and shifts, on made-up shifts. Writes 4 pictures.</summary>
internal static class MachinesCheck
{
    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            problems.AddRange(Look(themes, theme, folder));
        }

        problems.AddRange(UnconfirmedShift(themes));
        problems.AddRange(LeaveAnswers(themes));
        problems.AddRange(TypedWork(themes));
        problems.AddRange(ClockButtons(themes));
        problems.AddRange(HalfWidth(themes));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    // The starter shifts say "Check these times", and nothing is cut off.
    private static IEnumerable<string> Look(ThemeService themes, AppTheme theme, string folder)
    {
        var (window, section) = Open(themes, new Hub(), theme == AppTheme.Dark);
        var name = $"machines-{theme}";
        Choose(window, section, 1);

        foreach (var word in new[] { "Teachers", "Office", "Drivers", "Check these times" })
        {
            if (!Words(section).Contains(word))
            {
                yield return $"{name}: the shifts do not show {word}";
            }
        }

        var scroll = (ScrollViewer)window.FindName("PageScroll");

        if (scroll.ScrollableHeight > 0.5 && theme == AppTheme.Light)
        {
            // The three tabs are longer than a small window. Only the tab bar must stay in view.
            if (section.Tabs.TranslatePoint(default, scroll).Y < 0)
            {
                yield return $"{name}: the tabs scroll out of view";
            }
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}-shifts.png"));

        foreach (var tab in new[] { 0, 1, 2 })
        {
            Choose(window, section, tab);

            foreach (var problem in GalleryCheck.Cut(section))
            {
                yield return $"{name} tab {tab}: {problem}";
            }
        }

        Choose(window, section, 3);
        var leave = (LeaveSetupTab)section.Shown!;
        Until(() => leave.StaffBox.Items.Count > 0 && leave.StaffBox.SelectedIndex >= 0);
        Settle(window);

        if (leave.ByBox.SelectedIndex != 0 || !leave.ByBox.IsEnabled)
        {
            yield return $"{name}: the leave choice does not show Principal only, or the Principal cannot change it";
        }

        if (!Words(leave).Contains("Who records staff leave") || !Words(leave).Contains("Add leave") && !GalleryCheck.Elements(leave).OfType<Button>().Any(button => Equals(button.Content, "Add leave") && button.IsVisible))
        {
            yield return $"{name}: the Leave tab does not show the choice and Add leave";
        }

        if (!leave.CutoffBox.IsEnabled || !GalleryCheck.Elements(leave).OfType<Button>().Any(button => Equals(button.Content, "Save") && button.IsVisible))
        {
            yield return $"{name}: the Principal cannot change the late first punch cutoff";
        }

        // TASK-085: how the staff are put on Home.
        if (!leave.OrderBox.IsEnabled || !leave.SaveOrderButton.IsEnabled || !Equals(leave.OrderBox.SelectedItem, "Problems first"))
        {
            yield return $"{name}: the Principal cannot choose how the staff are put on Home, or it does not start on Problems first";
        }

        foreach (var problem in GalleryCheck.Cut(section))
        {
            yield return $"{name} leave tab: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}-leave.png"));
        window.Close();
    }

    // DEC-30: nobody is put on a shift that the school has not saved once.
    private static IEnumerable<string> UnconfirmedShift(ThemeService themes)
    {
        var (window, section) = Open(themes, new Hub(), dark: false);
        Choose(window, section, 2);
        var boxes = GalleryCheck.Elements(section.Shown!).OfType<ComboBox>().ToList();

        if (boxes.Count != 2 || boxes[1].Items.Count != 0)
        {
            yield return "A shift that is not confirmed is offered for staff";
        }

        boxes[0].SelectedIndex = 0;
        var save = GalleryCheck.Elements(section.Shown!).OfType<Button>().Single(button => Equals(button.Content, "Save"));
        ShellCheck.Click(save);
        Until(() => GalleryCheck.Elements(section.Shown!).OfType<FieldLabel>().Any(field => field.Error.Length > 0));

        // The mistake stands under the shift box (UI_GUIDE section 6).
        if (!GalleryCheck.Elements(section.Shown!).OfType<FieldLabel>().Any(
            field => field.Label == "Shift" && (field.Error == AttendanceRules.NoShift || field.Error == AttendanceRules.NotConfirmed)))
        {
            yield return "Saving a staff shift with no confirmed shift does not say why under the shift box";
        }

        window.Close();
    }

    // BUG-242: every answer to a leave is on the screen. BUG-254: cancelling asks first.
    private static IEnumerable<string> LeaveAnswers(ThemeService themes)
    {
        var (window, section) = Open(themes, new Hub(), dark: false);
        Choose(window, section, 3);
        var tab = (LeaveSetupTab)section.Shown!;
        Until(() => tab.StaffBox.Items.Count > 0 && tab.StaffBox.SelectedIndex >= 0);
        var leave = tab.Leave;
        Until(() => leave.AddButton.IsVisible);
        Settle(window);

        ShellCheck.Click(leave.AddButton);
        // The words come before the list is read again: wait for the row too, then look.
        Until(() => (leave.Done.Text.Length > 0 && leave.Table.Items.Count > 0) || leave.Problem.Text.Length > 0);

        if (leave.Done.Text != "The leave was recorded." || leave.Table.Items.Count != 1)
        {
            yield return $"A leave that was recorded says '{leave.Done.Text}{leave.Problem.Text}' and the list has {leave.Table.Items.Count} rows";
        }

        // BUG-274: a leave that is saved is not "unsaved work".
        if (tab.HasUnsavedWork)
        {
            yield return "After a leave was recorded the page still has unsaved work";
        }

        ShellCheck.Click(leave.AddButton);
        Until(() => leave.Done.Text.Length == 0 && Errors(leave).Count > 0);

        if (leave.Table.Items.Count != 1 || !Errors(leave).Any(error => error.StartsWith("This staff member already has leave on", StringComparison.Ordinal)))
        {
            yield return $"The same leave twice does not say why under the day ({string.Join("; ", Errors(leave))})";
        }

        leave.ToBox.SelectedDate = leave.FromBox.SelectedDate!.Value.AddDays(-3);
        ShellCheck.Click(leave.AddButton);
        Until(() => Errors(leave).Contains(AttendanceRules.LeaveBackwards));

        // Cancelling asks first, and says what happens when nothing is chosen.
        ShellCheck.Click(leave.CancelButton);
        Until(() => leave.Problem.Text.Length > 0);

        if (leave.Problem.Text != "Choose the leave to cancel.")
        {
            yield return "Cancel with no leave chosen says nothing";
        }

        leave.Table.SelectedItem = leave.Table.Items[0];
        leave.AskToCancel = () => false;
        ShellCheck.Click(leave.CancelButton);
        Settle(window);

        if (leave.Done.Text.Length > 0 || leave.Table.Items.Count != 1)
        {
            yield return "A leave was cancelled although the question was answered Keep it";
        }

        leave.AskToCancel = () => true;
        ShellCheck.Click(leave.CancelButton);
        Until(() => leave.Done.Text == "The leave was cancelled.");
        window.Close();
    }

    private static List<string> Errors(FrameworkElement root) =>
        GalleryCheck.Elements(root).OfType<FieldLabel>().Where(field => field.Error.Length > 0).Select(field => field.Error).ToList();

    // BUG-246: typed work is not lost without a question.
    private static IEnumerable<string> TypedWork(ThemeService themes)
    {
        var (window, section) = Open(themes, new Hub(), dark: false);
        var asked = 0;
        var leave = false;
        section.AskToLeave = () =>
        {
            asked++;
            return leave;
        };

        Until(() => section.Shown is SetupTab { ListTable.Items.Count: > 0 });
        Settle(window);
        var name = GalleryCheck.Elements(section.Shown!).OfType<TextBox>().First();
        name.Text = "Back gate";
        Settle(window);
        section.Tabs.SelectedIndex = 1;
        Settle(window);

        if (asked != 1 || section.Tabs.SelectedIndex != 0 || name.Text != "Back gate")
        {
            yield return "Going to another tab with a typed machine name did not ask and stay";
        }

        leave = true;
        section.Tabs.SelectedIndex = 1;
        Settle(window);

        if (asked != 2 || section.Tabs.SelectedIndex != 1)
        {
            yield return "Leave did not change the tab";
        }

        window.Close();
    }

    // BUG-552: Test connection and Fix clock (and Switch link on, which has the same test) work when nothing is typed, and wait when a name is typed and not saved.
    private static IEnumerable<string> ClockButtons(ThemeService themes)
    {
        var link = new FakeLink();
        var (window, section) = Open(themes, new Hub(lan: true), dark: false, new MachineLinkServices(link, new MachineReadGate()));
        var tab = (MachinesTab)section.Shown!;
        Until(() => tab.ListTable.Items.Count > 0);
        tab.ListTable.SelectedIndex = 0;
        tab.ListTable.UpdateLayout();
        ShellCheck.Press((UIElement)tab.ListTable.ItemContainerGenerator.ContainerFromIndex(0), System.Windows.Input.Key.Enter);
        Settle(window);
        var asked = new List<string>();
        tab.AskToFix = words =>
        {
            asked.Add(words);
            return true;
        };
        Button Named(string content) => GalleryCheck.Elements(tab).OfType<Button>().First(button => Equals(button.Content, content) && button.IsVisible);

        ShellCheck.Click(Named("Test connection"));
        Until(() => tab.ProblemBar.Text.Length > 0 || link.Tests > 0 && Messages(tab).Any(text => text.Contains("The machine shows", StringComparison.Ordinal)));
        Settle(window);

        if (link.Tests != 1 || Messages(tab).Any(text => text.Contains("Save the machine first", StringComparison.Ordinal)))
        {
            yield return $"Test connection does not reach the machine with nothing typed ({link.Tests}): {string.Join(" | ", Messages(tab))}";
        }

        if (!Messages(tab).Any(text => text.Contains("one day behind", StringComparison.Ordinal) || text.Contains("1 day behind", StringComparison.Ordinal)))
        {
            yield return $"Test connection does not say that the machine is a day behind, with the date: {string.Join(" | ", Messages(tab))}";
        }

        ShellCheck.Click(Named("Fix clock"));
        // The machine was asked, but the page is busy until the answer is shown: a button pressed before that does nothing.
        Until(() => link.Fixes > 0 && !tab.HasUnsavedWork);
        Settle(window);

        if (asked.Count != 1 || !asked[0].Contains(DateTime.Now.ToString("dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            || !asked[0].Contains(DateTime.Now.AddDays(-1).ToString("dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal))
        {
            yield return $"Fix clock does not ask with both dates: {string.Join(" | ", asked)}";
        }

        // A name that is typed and not saved still holds the buttons back.
        GalleryCheck.Elements(tab).OfType<TextBox>().First().Text = "Back gate";
        Settle(window);
        ShellCheck.Click(Named("Fix clock"));
        Until(() => tab.ProblemBar.Text.Contains("Save the machine first", StringComparison.Ordinal));

        if (link.Fixes != 1)
        {
            yield return "Fix clock reached the machine while a name was typed and not saved";
        }

        window.Close();
    }

    private static List<string> Messages(FrameworkElement root) =>
        GalleryCheck.Elements(root).OfType<MessageBar>().Select(bar => bar.Text).Where(text => text.Length > 0).ToList();

    private sealed class FakeLink : IMachineLink
    {
        public int Tests { get; private set; }

        public int Fixes { get; private set; }

        public Task<LinkRead> ReadAsync(MachineRow machine, CancellationToken cancellationToken) => Task.FromResult(new LinkRead(true, [], string.Empty));

        // The machine is one day behind this PC.
        public Task<LinkTest> TestAsync(MachineRow machine, CancellationToken cancellationToken)
        {
            Tests++;
            return Task.FromResult(new LinkTest(true, "The machine answered.", DateTime.Now.AddDays(-1)));
        }

        public Task<LinkClockFix> FixClockAsync(MachineRow machine, Func<DateTime> pcNow, CancellationToken cancellationToken)
        {
            Fixes++;
            var now = pcNow();
            return Task.FromResult(new LinkClockFix(true, now, now, true, string.Empty));
        }
    }

    // Issue 253 (DEC-155): every tab of Staff attendance in a window of half a screen and in the smallest one. No sideways scroll bar, nothing
    // past the right edge, nothing cut, no text ending in dots, and no word broken over two lines.
    private static IEnumerable<string> HalfWidth(ThemeService themes)
    {
        foreach (var (width, height) in HalfWidthProbe.Sizes)
        {
            var (window, section) = Open(themes, new Hub(), false, width: width, height: height, fits: true);

            for (var tab = 0; tab < section.Tabs.Items.Count; tab++)
            {
                Choose(window, section, tab);
                var where = $"Staff attendance, {section.Tabs.Items[tab]}, at {width} wide";

                foreach (var problem in HalfWidthProbe.Problems(window, section, where))
                {
                    yield return problem;
                }

                // What only the table tells must stay in it at every width (BUG-785): the warning on the starter shifts, and the next shift.
                var must = tab == 1 ? "Check these times" : tab == 2 ? "Next" : null;

                if (must is not null && !Words(section).Contains(must) &&
                    !GalleryCheck.Elements(section).OfType<System.Windows.Controls.Primitives.DataGridColumnHeader>().Any(head => head.IsVisible && Equals(head.Content, must)))
                {
                    yield return $"{where}: \"{must}\" is hidden, and nothing else shows it";
                }

                // A word with no space in it that stands on two lines is broken in the middle: the column is too narrow for it.
                foreach (var text in GalleryCheck.Elements(section).OfType<TextBlock>()
                    .Where(one => one.IsVisible && one.ActualWidth > 0 && one.TextWrapping != TextWrapping.NoWrap && one.Text.Length > 0 && !one.Text.Any(char.IsWhiteSpace))
                    .Take(400))
                {
                    var shown = text.ActualWidth;
                    text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

                    if (text.DesiredSize.Width > shown + 0.5)
                    {
                        yield return $"{where}: the word \"{text.Text}\" is broken over two lines ({text.DesiredSize.Width:0} needed, {shown:0} shown)";
                    }
                }
            }

            window.Close();
        }
    }

    private static (ShellWindow Window, MachinesSection Section) Open(
        ThemeService themes, Hub hub, bool dark, MachineLinkServices? services = null, int width = 1366, int height = 720, bool fits = false)
    {
        var user = new CurrentUser(2, "Test user", Role.Principal);
        var section = new MachinesSection(hub, hub, user, services);
        var window = ShellCheck.Open(themes, Role.Principal, width, height, dark, at => at == PageId.Settings ? new Holder(section, fits) : null);
        window.AskToLeave = () => true;
        window.Go(PageId.Settings);
        Until(() => section.Shown is not null);
        Settle(window);
        return (window, section);
    }

    private static void Choose(Window window, MachinesSection section, int tab)
    {
        section.Tabs.SelectedIndex = tab;
        Settle(window);
        Thread.Sleep(300);
        Settle(window);
    }

    private static void Settle(Window window)
    {
        ShellCheck.Pump();
        window.UpdateLayout();
        ShellCheck.Pump();
    }

    private static void Until(
        Func<bool> done, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(done))] string what = "",
        [System.Runtime.CompilerServices.CallerFilePath] string file = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0) =>
        SettingsCheck.Until(done, what, file, line);

    private static List<string> Words(FrameworkElement root) =>
        GalleryCheck.Elements(root).OfType<TextBlock>().Select(text => text.Text).ToList();

    private sealed class Holder : UserControl, IPageFooter, IFitsNarrow
    {
        private readonly bool _fits;

        public Holder(MachinesSection section, bool fits = false)
        {
            _fits = fits;
            Content = section;
        }

        public bool FitsNarrow => _fits;

        public Button? MainButton => null;

        public event EventHandler? MainButtonChanged
        {
            add { }
            remove { }
        }
    }

    /// <summary>The staff, three starter shifts that are not confirmed, and one machine, in memory.</summary>
    private sealed class Hub : IUnitOfWorkFactory, IUnitOfWork, IClock
    {
        public SchoolManager.Application.Payroll.ISalaries Salaries => throw new NotSupportedException();

        private readonly StaffCheck.Office _staff = new();
        private readonly Setup _setup;

        public Hub(bool lan = false) => _setup = new Setup(lan);

        public INumberSeries Numbers => throw new NotSupportedException();

        public ISettings Settings { get; } = new LeaveSettings();

        public IUsers Users => _staff.Users;

        public SchoolManager.Application.Payroll.IStaff Staff => _staff;

        public IAttendanceSetup Attendance => _setup;

        public IHistory History => _staff;

        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

        public DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

        public Result<T> Run<T>(Func<IUnitOfWork, Result<T>> work) => work(this);

        public void Commit()
        {
        }

        public void Dispose()
        {
        }
    }

    /// <summary>The leave choice (Principal only), Sunday as the weekly day off, no late-punch cutoff, and the first valid day.</summary>
    internal sealed class LeaveSettings : ISettings
    {
        public T Get<T>(Setting<T> setting) =>
            setting.Key == Settings.StaffLeaveBy.Key && setting.TryRead("PRINCIPAL", out var value) ? value
            : setting.Key == Settings.WeeklyOffDays.Key && setting.TryRead("7", out var off) ? off
            : setting.Key == Settings.FirstPunchCutoffMinutes.Key && setting.TryRead(string.Empty, out var cutoff) ? cutoff
            : setting.Key == Settings.FirstValidDate.Key && setting.TryRead("2020-01-01", out var first) ? first
            : setting.Key == Settings.HomeStaffTodayOrder.Key && setting.TryRead("PROBLEMS_FIRST", out var order) ? order
            : throw new NotSupportedException();

        public Result Set<T>(Setting<T> setting, T value, CurrentUser user) => throw new NotSupportedException();
    }

    private sealed class Setup(bool lan = false) : IAttendanceSetup
    {
        private readonly List<LeaveRow> _leaves = [];

        private readonly List<ShiftRow> _shifts =
        [
            Shift(1, "Teachers"), Shift(2, "Office"), Shift(3, "Drivers"),
        ];

        public IReadOnlyList<ShiftRow> Shifts() => _shifts.ToList();

        public long SaveShift(long? id, ShiftDetails details, long by, DateTimeOffset at) => throw new NotSupportedException();

        public void SetShiftActive(long id, bool active, long by, DateTimeOffset at) => throw new NotSupportedException();

        public IReadOnlyList<StaffShiftRow> StaffShifts() => [];

        public void AssignShift(long staffId, long shiftId, DateOnly from, long by, DateTimeOffset at) => throw new NotSupportedException();

        public ShiftRow? ShiftOn(long staffId, DateOnly day) => null;

        public IReadOnlyList<MachineRow> Machines() =>
            [new(1, new MachineDetails("Gate machine", "192.168.1.50", 5005), lan ? GetFromMachineAction.LanCodeText : "FILE_ONLY", true, null, 1)];

        public long AddMachine(MachineDetails details, long by, DateTimeOffset at) => throw new NotSupportedException();

        public void ChangeMachine(long id, MachineDetails details, long by, DateTimeOffset at) => throw new NotSupportedException();

        public void SetMachineActive(long id, bool active, long by, DateTimeOffset at) => throw new NotSupportedException();

        public IReadOnlyList<MachineUserRow> MachineUsers() => [new(1, 1, "7", 1, 1)];

        public long AddMachineUser(long machineId, string machineUserId, long staffId, long by, DateTimeOffset at) => throw new NotSupportedException();

        public void ChangeMachineUser(long id, long staffId, long by, DateTimeOffset at) => throw new NotSupportedException();

        public void RemoveMachineUser(long id) => throw new NotSupportedException();

        public IReadOnlyList<UnmatchedId> UnmatchedIds() => [];

        public IReadOnlyList<LeaveRow> Leaves(long? staffId) => _leaves.Where(leave => staffId is null || leave.StaffId == staffId).ToList();

        public long AddLeave(long staffId, DateOnly from, DateOnly to, bool paid, string reason, long by, DateTimeOffset at)
        {
            _leaves.Add(new LeaveRow(_leaves.Count + 1, staffId, from, to, paid, reason, "Test user", false));
            return _leaves.Count;
        }

        public void CancelLeave(long id, DateTimeOffset at) => _leaves[_leaves.FindIndex(leave => leave.Id == id)] = _leaves.First(leave => leave.Id == id) with { IsCancelled = true };

        public LeaveRow? LeaveOverlapping(long staffId, DateOnly from, DateOnly to) =>
            _leaves.FirstOrDefault(leave => leave.StaffId == staffId && !leave.IsCancelled && leave.From <= to && leave.To >= from);

        public IReadOnlyList<StaffDayRow> StaffDays(DateOnly from, DateOnly to) => [];

        public IReadOnlyList<StaffPunch> StaffPunches(DateOnly from, DateOnly to) => [];

        public IReadOnlySet<DateOnly> StaffHolidays(DateOnly from, DateOnly to) => new HashSet<DateOnly>();

        public void SaveStaffDay(StaffDayRow day, long by, DateTimeOffset at)
        {
        }

        public void FinaliseStaffDay(long id, SchoolManager.Domain.Attendance.DayStatus status, SchoolManager.Domain.Attendance.DaySource source, long by, DateTimeOffset at) => throw new NotSupportedException();

        public IReadOnlyList<(DateOnly From, DateOnly To)> AwayRanges(long staffId) => [];

        public void RemoveOpenStaffDay(long staffId, DateOnly day)
        {
        }

        public void RemoveOpenStaffDays(long staffId, DateOnly after)
        {
        }

        public void NoteStaffDayReview(long staffId, DateOnly day, string? reason)
        {
        }

        public void MarkStaffDay(long staffId, DateOnly day, SchoolManager.Domain.Attendance.DayStatus status, long by, DateTimeOffset at) => throw new NotSupportedException();

        public bool PayrollIsFinal(DateOnly day) => false;

        public string? ColumnMapJson(long machineId) => null;

        public void SaveColumnMap(long machineId, string json, long by, DateTimeOffset at) => throw new NotSupportedException();

        public IReadOnlySet<(string MachineUserId, DateTime At)> StoredPunches(long machineId, DateTime from, DateTime to) => new HashSet<(string, DateTime)>();

        public PunchesAdded AddPunches(long machineId, string fileName, string sha256, IReadOnlyList<FilePunch> punches, long by, DateTimeOffset at, string source = "FILE") => throw new NotSupportedException();

        public int? LastRecordCount(long machineId) => null;

        public void NoteMachineRead(long machineId, bool succeeded, string? error, int? recordCount, DateTimeOffset at, string? warning = null)
        {
        }

        public IReadOnlyList<MachineLinkRow> MachineLinks() => [];

        public void ChangeMachineLink(long id, string adapterCode, int machineNumber, int checkMinutes, long by, DateTimeOffset at)
        {
        }

        public void SetMachineLinkOn(long id, bool on, long by, DateTimeOffset at)
        {
        }

        public IReadOnlyList<BadPunch> BadPunches(DateOnly firstValid, DateTime latest, int limit) => [];

        public bool WasImported(string sha256) => false;

        private static ShiftRow Shift(long id, string name) => new(
            id, new ShiftDetails(name, new TimeOnly(8, 0), new TimeOnly(14, 0), 10, 240, 2, [7]), true, false, 1);
    }
}
