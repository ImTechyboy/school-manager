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
        Until(() => GalleryCheck.Elements(section.Shown!).OfType<MessageBar>().Any(bar => bar.Text.Length > 0));

        if (!GalleryCheck.Elements(section.Shown!).OfType<MessageBar>().Any(bar => bar.Text == AttendanceRules.NoShift || bar.Text == AttendanceRules.NotConfirmed))
        {
            yield return "Saving a staff shift with no confirmed shift does not say why";
        }

        window.Close();
    }

    private static (ShellWindow Window, MachinesSection Section) Open(ThemeService themes, Hub hub, bool dark)
    {
        var user = new CurrentUser(2, "Test user", Role.Principal);
        var section = new MachinesSection(hub, hub, user);
        var window = ShellCheck.Open(themes, Role.Principal, 1366, 720, dark, at => at == PageId.Settings ? new Holder(section) : null);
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

    private sealed class Holder : UserControl, IPageFooter
    {
        public Holder(MachinesSection section) => Content = section;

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
        private readonly StaffCheck.Office _staff = new();
        private readonly Setup _setup = new();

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

    /// <summary>Only the leave choice, set to Principal only.</summary>
    internal sealed class LeaveSettings : ISettings
    {
        public T Get<T>(Setting<T> setting) =>
            setting.Key == Settings.StaffLeaveBy.Key && setting.TryRead("PRINCIPAL", out var value) ? value : throw new NotSupportedException();

        public Result Set<T>(Setting<T> setting, T value, CurrentUser user) => throw new NotSupportedException();
    }

    private sealed class Setup : IAttendanceSetup
    {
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
            [new(1, new MachineDetails("Gate machine", "192.168.1.50", 5005), "FILE_ONLY", true, null, 1)];

        public long AddMachine(MachineDetails details, long by, DateTimeOffset at) => throw new NotSupportedException();

        public void ChangeMachine(long id, MachineDetails details, long by, DateTimeOffset at) => throw new NotSupportedException();

        public void SetMachineActive(long id, bool active, long by, DateTimeOffset at) => throw new NotSupportedException();

        public IReadOnlyList<MachineUserRow> MachineUsers() => [new(1, 1, "7", 1, 1)];

        public long AddMachineUser(long machineId, string machineUserId, long staffId, long by, DateTimeOffset at) => throw new NotSupportedException();

        public void ChangeMachineUser(long id, long staffId, long by, DateTimeOffset at) => throw new NotSupportedException();

        public void RemoveMachineUser(long id) => throw new NotSupportedException();

        public IReadOnlyList<UnmatchedId> UnmatchedIds() => [];

        public IReadOnlyList<LeaveRow> Leaves(long? staffId) => [];

        public long AddLeave(long staffId, DateOnly from, DateOnly to, bool paid, string reason, long by, DateTimeOffset at) => throw new NotSupportedException();

        public void CancelLeave(long id, DateTimeOffset at) => throw new NotSupportedException();

        public LeaveRow? LeaveOverlapping(long staffId, DateOnly from, DateOnly to) => null;

        private static ShiftRow Shift(long id, string name) => new(
            id, new ShiftDetails(name, new TimeOnly(8, 0), new TimeOnly(14, 0), 10, 240, 2, [7]), true, false, 1);
    }
}
