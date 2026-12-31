using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI05_HomeAccountant;
using SchoolManager.Desktop.Screens.UI06_HomePrincipal;
using SchoolManager.Desktop.Screens.UI08_HomeOffice;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Attendance;

namespace SchoolManager.Gallery;

/// <summary>UI-05, UI-06 and UI-08 on made-up numbers. The numbers themselves are checked in ReportTests.</summary>
internal static class HomeCheck
{
    private static readonly DateOnly Today = new(2026, 12, 24);

    internal static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            var dark = theme == AppTheme.Dark;
            problems.AddRange(Look(themes, Role.Accountant, Accountant(Ok(Money())), dark, folder, $"home-accountant-{theme}"));
            problems.AddRange(Look(themes, Role.Principal, Principal(Ok(Money()), old: true), dark, folder, $"home-principal-{theme}"));
            problems.AddRange(Look(themes, Role.AdmissionClerk, Office(), dark, folder, $"home-clerk-{theme}"));
            problems.AddRange(Look(themes, Role.Admin, Admin(), dark, folder, $"home-admin-{theme}"));
        }

        problems.AddRange(Narrow(themes));
        problems.AddRange(AdminHome(themes));
        problems.AddRange(HalfWidthHomes(themes, folder));
        problems.AddRange(AdminHalfWidth(themes));
        problems.AddRange(Asks(themes));
        problems.AddRange(LatePunches(themes));
        problems.AddRange(StaffTodayCards(themes));
        return problems;
    }

    private static IEnumerable<string> Look(ThemeService themes, Role role, HomeView view, bool dark, string folder, string name)
    {
        view.OfferPractice();
        var window = Open(themes, role, view, dark);
        var problems = GalleryCheck.Cut(view).Select(problem => $"{name}: {problem}").ToList();
        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}.png"));
        window.Close();
        return problems;
    }

    // Long names wrap, so that nothing is pushed off the smallest window (UI_GUIDE section 12).
    private static IEnumerable<string> Narrow(ThemeService themes)
    {
        const string Long = "Venkatanarasimharajuvaripeta Subrahmanyeswara";
        const string Hindi = "श्रीकृष्ण प्रियंका द्विवेदी";
        var money = Money();
        var views = new (Role Role, HomeView View)[]
        {
            (Role.Accountant, Accountant(Ok(money with
            {
                Receipts = [money.Receipts[0] with { Student = Hindi, Class = "Class 11 Science A" }, money.Receipts[1] with { Student = Long }],
            }))),
            (Role.Admin, Admin(Long)),
            (Role.AdmissionClerk, new OfficeHomeView("Cara", new Morning(), () => Task.FromResult(
                Result.Success<IReadOnlyList<StudentMove>>(
                    [new StudentMove(Today, "2026-27/A-101", Long, null, "Class 11 Science A", Hindi, "98765 43210", false, null)])))),
        };

        foreach (var (role, view) in views)
        {
            var window = ShellCheck.Open(themes, role, 1080, 560, dark: false, at => at == PageId.Home ? view : null);
            SettingsCheck.Until(() => view.IsReady);
            window.UpdateLayout();
            ShellCheck.Pump();

            foreach (var problem in GalleryCheck.Cut(view))
            {
                yield return $"{role} at 1080 x 560: {problem}";
            }

            window.Close();
        }
    }

    // Issue 253 (DEC-155): every home fits a window of half a screen and the smallest one without a sideways scroll bar. The buttons and
    // cards wrap, the small tables hide their spare columns, and nothing runs past the right edge.
    private static IEnumerable<string> HalfWidthHomes(ThemeService themes, string folder)
    {
        var homes = new (string Name, Role Role, Func<HomeView> Make)[]
        {
            ("accountant", Role.Accountant, () => Accountant(Ok(Money()))),
            ("principal", Role.Principal, () => Principal(Ok(Money()), old: true)),
            ("clerk", Role.AdmissionClerk, Office),
            ("receptionist", Role.Receptionist, Receptionist),
        };

        foreach (var (name, role, make) in homes)
        {
            foreach (var problem in HalfWidth(themes, role, make, name, folder))
            {
                yield return problem;
            }
        }

        // BUG-774: a wide window looks as before. The bars of the last 14 days take about 610 wide.
        var wide = Principal(Ok(Money()), old: true);
        var big = Open(themes, Role.Principal, wide, dark: false);
        var bars = GalleryCheck.Elements(wide).OfType<FrameworkElement>().FirstOrDefault(part => part.Name == "Bars");

        if (bars is null || bars.ActualWidth < 600)
        {
            yield return $"The bars of the last 14 days are {bars?.ActualWidth:0} wide at 1366, not about 610";
        }

        big.Close();
    }

    // Also used by the teacher's Home (TeacherCheck). A picture of the smallest window is saved for the ones that name a folder.
    internal static IEnumerable<string> HalfWidth(ThemeService themes, Role role, Func<HomeView> make, string name, string? folder, bool dark = false)
    {
        foreach (var (width, height) in new[] { (683, 720), (546, 576), (540, 560) })
        {
            var size = $"{name} home at {width}";
            var view = make();
            view.OfferPractice();
            var window = ShellCheck.Open(themes, role, width, height, dark, at => at == PageId.Home ? view : null);
            SettingsCheck.Until(() => view.IsReady);
            window.UpdateLayout();
            ShellCheck.Pump();
            var scroll = (ScrollViewer)window.FindName("PageScroll");

            if (scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible || scroll.ScrollableWidth > 0.5)
            {
                yield return $"{size}: the page scrolls sideways";
            }

            // Nothing runs past the right edge of the page. The first few are named, with how far.
            var past = GalleryCheck.Elements(view).OfType<FrameworkElement>()
                .Where(part => part.IsVisible && part.ActualWidth > 0 && part is TextBlock or Button or Border or TextBox or ComboBox)
                .Select(part => (Part: part, Edge: part.TranslatePoint(new Point(part.ActualWidth, 0), scroll).X))
                .Where(one => one.Edge > scroll.ViewportWidth + 0.5)
                .Take(5)
                .Select(one => $"{one.Part.GetType().Name} {(one.Part is TextBlock text ? $"\"{text.Text}\"" : one.Part.Name)} ends at {one.Edge:0} of {scroll.ViewportWidth:0}");

            foreach (var line in past)
            {
                yield return $"{size}: {line}";
            }

            // BUG-772: a long name wraps and the others stay. The class is what tells two students of one name apart.
            if (name == "receptionist" && !SettingsCheck.Words(view).Contains("Class"))
            {
                yield return $"{size}: the class of the absent students is hidden, so two of one name cannot be told apart";
            }

            if (name == "clerk" && !SettingsCheck.Words(view).Contains("Phone"))
            {
                yield return $"{size}: the phone of the last admissions is hidden";
            }

            foreach (var problem in GalleryCheck.Cut(view))
            {
                yield return $"{size}: {problem}";
            }

            if (folder is not null && width == 546)
            {
                GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"home-half-{name}-546.png"));
            }

            window.Close();
        }
    }

    // Issue 256 (DEC-157): the admin's Home has no money, a button only for the pages of the admin's menu, the backups and the last 10 changes.
    private static IEnumerable<string> AdminHome(ThemeService themes)
    {
        var view = Admin();
        var window = Open(themes, Role.Admin, view, dark: false);
        var asked = new List<HomeAsk>();
        view.Asked += (_, what) => asked.Add(what);
        var menu = Navigation.For(Role.Admin).Select(item => item.Page).ToList();
        var buttons = GalleryCheck.Elements(view).OfType<Button>().Where(one => one.Name.StartsWith("Home", StringComparison.Ordinal)).ToList();

        foreach (var button in buttons)
        {
            ShellCheck.Click(button);
        }

        ShellCheck.Pump();

        // Every button leads to a page that the menu shows, and none to a page with money.
        var opens = new Dictionary<HomeAsk, PageId>
        {
            [HomeAsk.OpenStudents] = PageId.Students, [HomeAsk.OpenStaff] = PageId.Staff, [HomeAsk.OpenCertificates] = PageId.Certificates,
            [HomeAsk.OpenExams] = PageId.Exams, [HomeAsk.OpenSettings] = PageId.Settings, [HomeAsk.Backup] = PageId.Backup,
        };

        if (asked.Count < 5 || asked.Any(what => !opens.TryGetValue(what, out var page) || !menu.Contains(page)))
        {
            yield return $"The admin's Home asks for {string.Join(' ', asked)}, which the menu does not show";
        }

        var words = Words(view);

        if (words.Any(word => word.Contains('₹', StringComparison.Ordinal)) || words.Any(word => word is "Fees" or "Daily book" or "Reports"))
        {
            yield return $"The admin's Home shows money or a money page: {string.Join(" | ", words.Where(word => word.Contains('₹', StringComparison.Ordinal)))}";
        }

        if (!words.Any(word => word.StartsWith("The last backup was made", StringComparison.Ordinal)))
        {
            yield return "The admin's Home does not say when the last backup was made";
        }

        // 12 changes were given, 10 are shown, with user, time and kind of change.
        var table = GalleryCheck.Elements(view).OfType<Grid>().FirstOrDefault(one => one.RowDefinitions.Count > 1);

        if (table is null || table.RowDefinitions.Count != AdminHomeView.Shown + 1 || !words.Contains("Student admitted"))
        {
            yield return $"The admin's Home lists {(table?.RowDefinitions.Count ?? 0) - 1} changes instead of {AdminHomeView.Shown}";
        }

        window.Close();

        // No right to the history: the block is left out. A menu with fewer pages: fewer buttons. Practice: the same words as the Backup page.
        var small = new AdminHomeView(
            "Ann", new Morning(), [PageId.Home, PageId.Students], practice: true, null, null);
        window = Open(themes, Role.Admin, small, dark: false);
        words = Words(small);
        var names = GalleryCheck.Elements(small).OfType<Button>().Select(one => one.Name).Where(name => name.StartsWith("Home", StringComparison.Ordinal)).ToList();

        if (words.Contains("Last changes") || words.Contains("Backups") || names.Any(name => name is not ("HomeOpenStudents" or "HomePractice")))
        {
            yield return $"The admin's Home shows more than the menu and the rights allow: {string.Join(' ', names)}";
        }

        window.Close();
        var practice = new AdminHomeView("Ann", new Morning(), [PageId.Home, PageId.Backup], practice: true, null, () => Task.FromResult(
            Result.Failure<HistoryPage>(new AppError(AppErrorKind.Outside, "The data is busy."))));
        window = Open(themes, Role.Admin, practice, dark: false);
        words = Words(practice);

        if (!words.Contains(AdminHomeView.PracticeBackup) || !words.Contains(AdminHomeView.ChangesUnread))
        {
            yield return "In Practice mode or with an unread history, the admin's Home does not say so";
        }

        window.Close();
    }

    // Each button and number asks for its own list.
    // TASK-086 (BUG-455): days that wait for the Principal are counted on Home, and the button opens staff attendance on that day.
    private static IEnumerable<string> LatePunches(ThemeService themes)
    {
        var waiting = Result.Success<IReadOnlyList<LatePunchLine>>(
        [
            new(1, "S0001", "Sunita Verma", Today.AddDays(-1), "Late punch needs approval: first punch 11:42"),
            new(2, "S0003", "Meena Rao", Today, "Late punch needs approval: first punch 10:30"),
        ]);
        var view = new PrincipalHomeView(
            "Meera", new Morning(), () => Task.FromResult(Ok(Money())),
            () => Task.FromResult<BackupStatus?>(new BackupStatus(true, null, false, false, false)),
            latePunches: () => Task.FromResult(waiting));
        var window = Open(themes, Role.Principal, view, dark: false);
        var asked = new List<HomeAsk>();
        view.Asked += (_, what) => asked.Add(what);

        if (!GalleryCheck.Elements(view).OfType<TextBlock>().Any(text => text.Text == "Late punches to approve (2)"))
        {
            yield return "The Principal's Home does not count the late punches";
        }

        ShellCheck.Click(Part<Button>(view, "HomeLatePunches"));
        ShellCheck.Pump();

        if (string.Join(' ', asked) != "StaffAttendance" || view.AskedDay != Today.AddDays(-1))
        {
            yield return $"The late punches button asks for {string.Join(' ', asked)} on {view.AskedDay}";
        }

        window.Close();

        var none = new PrincipalHomeView(
            "Meera", new Morning(), () => Task.FromResult(Ok(Money())),
            () => Task.FromResult<BackupStatus?>(new BackupStatus(true, null, false, false, false)),
            latePunches: () => Task.FromResult(Result.Success<IReadOnlyList<LatePunchLine>>([])));
        window = Open(themes, Role.Principal, none, dark: false);

        if (GalleryCheck.Elements(none).OfType<Button>().Any(button => button.Name == "HomeLatePunches"))
        {
            yield return "The Principal's Home offers late punches when none wait";
        }

        window.Close();
    }

    private static IEnumerable<string> Asks(ThemeService themes)
    {
        var view = Accountant(Ok(Money()));
        view.OfferPractice();
        var window = Open(themes, Role.Accountant, view, dark: false);
        var asked = new List<HomeAsk>();
        view.Asked += (_, what) => asked.Add(what);

        foreach (var button in new[]
        {
            "HomeCollectFee", "HomeUnpaidFees", "HomeAddExpense", "HomeCountCash", "NumberCollectedToday",
            "NumberCashInHand", "NumberChequesWaiting", "NumberUnpaidFees", "CashDay20261223", "HomeReceipts", "HomePractice",
        })
        {
            ShellCheck.Click(Part<Button>(view, button));
        }

        ShellCheck.Pump();

        if (string.Join(' ', asked) != "CollectFee UnpaidFees AddExpense CountCash CollectedToday CashInHand ChequesWaiting UnpaidFees CashDay Receipts Practice"
            || view.AskedDay != Today.AddDays(-1))
        {
            yield return $"The accountant's Home asks for {string.Join(' ', asked)}";
        }

        window.Close();

        // A slow "Try again" does not take the keyboard from someone who moved on (BUG-200).
        var slow = new TaskCompletionSource<Result<MoneyHome>>();
        var tries = 0;
        var waiting = new AccountantHomeView(
            "Anita", new Morning(),
            () => tries++ == 0
                ? Task.FromResult(Result.Failure<MoneyHome>(new AppError(AppErrorKind.Outside, "The data is busy.")))
                : slow.Task);
        window = Open(themes, Role.Accountant, waiting, dark: false);
        var retry = Part<Button>(waiting, "TryAgain");
        retry.Focus();
        ShellCheck.Click(retry);
        var elsewhere = Part<Button>(waiting, "HomeCollectFee");
        elsewhere.Focus();
        slow.SetResult(Ok(Money()));
        SettingsCheck.Until(() => waiting.IsReady);
        ShellCheck.Pump();

        if (FocusManager.GetFocusedElement(window) != elsewhere)
        {
            yield return $"A slow Try again took the keyboard: {FocusManager.GetFocusedElement(window)}";
        }

        window.Close();

        // A screen that Home opens gets the keyboard (BUG-198).
        var box = new TextBox();
        var screen = new UserControl { Focusable = false, Content = box };
        KeyboardPlace.GiveFirst(screen);
        var other = new Window { Content = screen, Width = 300, Height = 200, ShowInTaskbar = false };
        other.Show();
        ShellCheck.Pump();

        if (!box.IsKeyboardFocused && FocusManager.GetFocusedElement(other) != box)
        {
            yield return "A screen that Home opens does not get the keyboard";
        }

        other.Close();

        // A read that failed can be tried again, and the keyboard stays on the page (BUG-194).
        var busy = Result.Failure<MoneyHome>(new AppError(AppErrorKind.Outside, "The data is busy."));

        foreach (var (second, expected) in new[] { (Ok(Money()), "NumberCollectedToday"), (busy, "TryAgain") })
        {
            var reads = 0;
            var tried = new AccountantHomeView("Anita", new Morning(), () => Task.FromResult(reads++ == 0 ? busy : second));
            window = Open(themes, Role.Accountant, tried, dark: false);
            var again = Part<Button>(tried, "TryAgain");
            again.Focus();
            ShellCheck.Click(again);
            SettingsCheck.Until(() => tried.IsReady && reads == 2);
            window.UpdateLayout();
            ShellCheck.Pump();

            if (FocusManager.GetFocusedElement(window) is not Button { Name: var name } || name != expected)
            {
                yield return $"After Try again the keyboard is not on {expected}: {FocusManager.GetFocusedElement(window)}";
            }

            window.Close();
        }
    }

    // The sample of the approved pictures (docs/approved/task-085): 12 staff, put with the problems first as the setting says.
    private static StaffToday SampleToday(bool fresh, bool machine = true)
    {
        var now = new DateTime(2026, 12, 24, 10, 16, 0);
        var last = new DateTime(2026, 12, 24, fresh ? 10 : 9, fresh ? 14 : 10, 0);
        StaffTodayRow Row(long id, string name, string shift, TodayStatus status, int hour = 0, int minute = 0, string? note = null) =>
            new(id, name, shift, hour == 0 ? null : new TimeOnly(hour, minute), null, status, note);

        const string Morning = "8:00 AM - 2:00 PM";
        const string Late = "10:00 AM - 4:00 PM";
        IReadOnlyList<StaffTodayRow> rows =
        [
            Row(1, "Mahesh Pawar", "7:00 AM - 10:00 AM", TodayStatus.Absent), Row(2, "Farhan Sheikh", Morning, TodayStatus.Late, 8, 34),
            Row(3, "Divya Joshi", Morning, TodayStatus.Late, 9, 12), Row(4, "Rohit Bhatt", Late, TodayStatus.NotArrivedYet),
            Row(5, "Lata Iyer", Late, TodayStatus.NotArrivedYet), Row(6, "Anita Deshmukh", Morning, TodayStatus.OnLeave),
            Row(7, "Kavita Rao", Morning, TodayStatus.Present, 7, 48), Row(8, "Suresh Patil", Morning, TodayStatus.Present, 7, 41),
            Row(9, "Imran Qureshi", Morning, TodayStatus.Present, 7, 55), Row(10, "Neha Kulkarni", Morning, TodayStatus.Present, 7, 58),
            Row(11, "Arjun Menon", Morning, TodayStatus.Present, 8, 2), Row(12, "Pooja Nair", Morning, TodayStatus.Present, 8, 5),
        ];
        var shown = machine && !fresh;

        return new StaffToday(
            now, rows, 6, 2, 1, shown ? null : 2, shown ? null : 1, machine ? new TodayMachine(true, fresh, last) : new TodayMachine(false, true, null),
            StaffTodayOrder.ProblemsFirst);
    }

    private static List<string> Words(FrameworkElement root) => [.. GalleryCheck.Elements(root).OfType<TextBlock>().Select(text => text.Text)];

    // TASK-085: the Staff today card on Home, its filters, "See all staff", a machine that was not read, and a school with no machine.
    private static IEnumerable<string> StaffTodayCards(ThemeService themes)
    {
        var view = new PrincipalHomeView(
            "Meera", new Morning(), () => Task.FromResult(Ok(Money())), () => Task.FromResult<BackupStatus?>(null),
            staffToday: () => Task.FromResult(Result.Success(SampleToday(fresh: true))));
        var window = Open(themes, Role.Principal, view, dark: false);
        var card = GalleryCheck.Elements(view).OfType<StaffTodayCard>().Single();
        SettingsCheck.Until(() => card.IsReady && card.Shown.Count == 3);
        var words = Words(card);

        foreach (var wanted in new[] { "Staff today", "Thursday, 24 Dec 2026 · 10:16 AM", "✓ Machine connected. Last read 10:14 AM", "Showing 3 of 12", "Mahesh Pawar" })
        {
            if (!words.Contains(wanted))
            {
                yield return $"The Staff today card does not say \"{wanted}\"";
            }
        }

        foreach (var (status, count) in new[] { (TodayStatus.Present, "6"), (TodayStatus.Late, "2"), (TodayStatus.OnLeave, "1"), (TodayStatus.NotArrivedYet, "2"), (TodayStatus.Absent, "1") })
        {
            if (!Words(Part<Button>(card, $"TodayFilter{status}")).Contains(count))
            {
                yield return $"The {status} box of Staff today does not show {count}";
            }
        }

        var asked = new List<HomeAsk>();
        view.Asked += (_, what) => asked.Add(what);
        ShellCheck.Click(Part<Button>(card, "TodayFilterLate"));
        ShellCheck.Pump();

        if (!Words(card).Contains("Showing 2 of 2") || card.Filter != TodayStatus.Late || card.Shown.Any(row => row.Status != TodayStatus.Late))
        {
            yield return "Late does not limit the Staff today list to the two who are late";
        }

        ShellCheck.Click(Part<Button>(card, "StaffTodaySeeAll"));
        ShellCheck.Pump();

        if (string.Join(' ', asked) != "StaffToday" || view.AskedTodayFilter != TodayStatus.Late)
        {
            yield return $"See all staff asks for {string.Join(' ', asked)} with {view.AskedTodayFilter}";
        }

        ShellCheck.Click(Part<Button>(card, "TodayFilterLate"));
        ShellCheck.Pump();

        if (!Words(card).Contains("Showing 3 of 12") || card.Filter is not null)
        {
            yield return "Choosing Late again does not show everybody";
        }

        foreach (var problem in GalleryCheck.Cut(view))
        {
            yield return $"Staff today: {problem}";
        }

        window.Close();

        // A machine that was not read in time: the counts of Absent and Not arrived yet are not shown, and the line says why.
        var stale = new PrincipalHomeView(
            "Meera", new Morning(), () => Task.FromResult(Ok(Money())), () => Task.FromResult<BackupStatus?>(null),
            staffToday: () => Task.FromResult(Result.Success(SampleToday(fresh: false))));
        window = Open(themes, Role.Principal, stale, dark: true);
        var old = GalleryCheck.Elements(stale).OfType<StaffTodayCard>().Single();
        SettingsCheck.Until(() => old.IsReady && old.Shown.Count == 3);

        if (!Words(old).Contains("! Machine last read 9:10 AM. Absent numbers are not shown until it is read again."))
        {
            yield return "A machine that was not read in time does not say so on Staff today";
        }

        if (!Words(Part<Button>(old, "TodayFilterAbsent")).Contains("-") || !Words(Part<Button>(old, "TodayFilterNotArrivedYet")).Contains("-"))
        {
            yield return "A machine that was not read in time still shows the Absent and Not arrived yet counts";
        }

        window.Close();

        // No machine: no line about it.
        var none = new OfficeHomeView(
            "Rita", new Morning(), null, staffToday: () => Task.FromResult(Result.Success(SampleToday(fresh: true, machine: false))));
        window = Open(themes, Role.Receptionist, none, dark: false);
        var plain = GalleryCheck.Elements(none).OfType<StaffTodayCard>().Single();
        SettingsCheck.Until(() => plain.IsReady && plain.Shown.Count == 3);

        // The line is collapsed, so a check that walks the visible parts may not find it at all.
        if (GalleryCheck.Elements(plain).OfType<TextBlock>().Any(text => text.Name == "StaffTodayMachine" && text.Visibility == Visibility.Visible))
        {
            yield return "A school with no machine sees a line about the machine on Staff today";
        }

        window.Close();
    }

    // BUG-753: half a screen and the smallest window. The page scrolls down only, and the last button and the changes are in view.
    private static IEnumerable<string> AdminHalfWidth(ThemeService themes)
    {
        foreach (var (width, height) in new[] { (683, 720), (546, 576), (540, 560) })
        {
            var view = Admin();
            var window = ShellCheck.Open(themes, Role.Admin, width, height, false, at => at == PageId.Home ? view : null);
            SettingsCheck.Until(() => view.IsReady);
            window.UpdateLayout();
            ShellCheck.Pump();
            var scroll = (ScrollViewer)window.FindName("PageScroll");

            if (scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible || scroll.ScrollableWidth > 0.5)
            {
                yield return $"The admin's Home at {width} wide scrolls sideways";
            }

            var parts = GalleryCheck.Elements(view).OfType<FrameworkElement>()
                .Where(part => part.IsVisible && part.ActualWidth > 0 && part is TextBlock or Button);

            foreach (var part in parts.Where(part => part.TranslatePoint(new Point(part.ActualWidth, 0), scroll).X > scroll.ViewportWidth + 0.5).Take(5))
            {
                yield return $"The admin's Home at {width} wide: {(part is TextBlock text ? text.Text : part.Name)} ends past the right edge";
            }

            foreach (var problem in GalleryCheck.Cut(view))
            {
                yield return $"The admin's Home at {width} wide: {problem}";
            }

            window.Close();
        }

        // BUG-755 and BUG-757: the date is on the page, and a failed backup says when the last good one was made.
        var failed = new AdminHomeView(
            "Ann", new Morning(), Navigation.For(Role.Admin).Select(item => item.Page).ToList(), practice: false,
            () => Task.FromResult<BackupStatus?>(new BackupStatus(true, new Morning().UtcNow.AddDays(-3), true, false, true)), null);
        var open = Open(themes, Role.Admin, failed, dark: false);
        var words = Words(failed);

        if (!words.Contains(IndianFormat.Date(Today)))
        {
            yield return $"The admin's Home does not show today's date ({IndianFormat.Date(Today)})";
        }

        if (!words.Any(word => word.StartsWith(AdminHomeView.FailedBackup, StringComparison.Ordinal) && word.Contains("last good one", StringComparison.Ordinal)))
        {
            yield return "After a failed backup the admin's Home does not say when the last good one was made";
        }

        open.Close();
    }

    private static ShellWindow Open(ThemeService themes, Role role, HomeView view, bool dark)
    {
        var window = ShellCheck.Open(themes, role, 1366, 720, dark, at => at == PageId.Home ? view : null);
        SettingsCheck.Until(() => view.IsReady);
        window.UpdateLayout();
        ShellCheck.Pump();
        return window;
    }

    private static T Part<T>(FrameworkElement root, string name)
        where T : FrameworkElement => GalleryCheck.Elements(root).OfType<T>().First(part => part.Name == name);

    private static Result<MoneyHome> Ok(MoneyHome home) => Result.Success(home);

    private static AccountantHomeView Accountant(Result<MoneyHome> read) => new("Anita", new Morning(), () => Task.FromResult(read));

    private static PrincipalHomeView Principal(Result<MoneyHome> read, bool old) => new(
        "Meera", new Morning(), () => Task.FromResult(read),
        () => Task.FromResult<BackupStatus?>(new BackupStatus(true, null, old, false, false)),
        staffToday: () => Task.FromResult(Result.Success(SampleToday(fresh: true))));

    private static OfficeHomeView Receptionist() => new(
        "Rita", new Morning(), null,
        () => Task.FromResult(Result.Success<IReadOnlyList<AbsentStudent>>(
        [
            new AbsentStudent("Asha Rao", "Class 1 A", "Meena Rao", "98765 43210"),
            new AbsentStudent("Venkatanarasimharajuvaripeta Subrahmanyeswara", "Class 11 Science A", "श्रीकृष्ण प्रियंका द्विवेदी", "98765 43211"),
        ])),
        () => Task.FromResult(Result.Success(SampleToday(fresh: true))));
    private static AdminHomeView Admin(string who = "Ann") => new(
        who, new Morning(), Navigation.For(Role.Admin).Select(item => item.Page).ToList(), practice: false,
        () => Task.FromResult<BackupStatus?>(new BackupStatus(true, new Morning().UtcNow.AddHours(-20), false, false, false)),
        () => Task.FromResult(Result.Success(new HistoryPage(
            [
                .. Enumerable.Range(1, 12).Select(at => new HistoryLine(
                    at, new Morning().UtcNow.AddMinutes(-at * 45), at % 3 == 0 ? "Ann" : "Meera", at % 2 == 0 ? "Student admitted" : "Details changed", "Asha Rao",
                    null, false, [new HistoryValue("Fee", "₹1,500", "₹1,600")])),
            ],
            12, 1, true))));

    private static OfficeHomeView Office() => new("Cara", new Morning(), () => Task.FromResult(
        Result.Success<IReadOnlyList<StudentMove>>(
        [
            .. Enumerable.Range(1, ReadAdmissionsHomeAction.Shown).Select(at => new StudentMove(
                Today.AddDays(-at), $"A-{100 + at}", $"Student {at}", null, at == 2 ? "Class 11 Science A" : "Class 1 A", "Parent", "98765 43210", false, null)),
        ])));

    private static MoneyHome Money()
    {
        var rupees = Domain.Amounts.Money.FromRupees;
        return new(
            Today, rupees(48_250), rupees(9_86_400),
            [.. Enumerable.Range(0, ReadMoneyHomeAction.DaysShown).Select(at => new DayMoney(Today.AddDays(at - 13), rupees((at * 7919) % 50_000)))],
            3, rupees(12_600), rupees(2_16_400),
            [
                new(1, "2026-27/0042", Today, "Asha Rao", "Class 1 A", rupees(1_500), PaymentMode.Cash, ReceiptStatus.Valid, "Anita", Domain.Amounts.Money.Zero, MadeAt: new Morning().UtcNow),
                new(2, "2026-27/0041", Today, "Ravi Kumar", "Class 11 Science A", rupees(12_600), PaymentMode.Cheque, ReceiptStatus.Pending, "Anita", Domain.Amounts.Money.Zero, MadeAt: new Morning().UtcNow),
            ],
            rupees(31_400),
            [new CashDayFlag(Today.AddDays(-1), null), new CashDayFlag(Today.AddDays(-2), rupees(-50))]);
    }

    private sealed class Morning : IClock
    {
        public DateTimeOffset UtcNow => new(new DateTime(2026, 12, 24, 9, 0, 0, DateTimeKind.Local));

        public DateOnly Today => HomeCheck.Today;
    }
}
