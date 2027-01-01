using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI42_Settings;
using SchoolManager.Desktop.Screens.UI46_About;
using SchoolManager.Desktop.Screens.UI47_Problem;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>
/// The checks of TASK-021 part 2: the School, Calendar, Security and Printing sections, rename and
/// remove, and BUG-111, 113 and 117, on made-up data. It saves no pictures.
/// </summary>
internal static class SectionsCheck
{
    public static IEnumerable<string> Run(ThemeService themes)
    {
        var problems = new List<string>();
        problems.AddRange(Fit(themes));
        problems.AddRange(Sections(themes));
        problems.AddRange(Corrections(themes));
        problems.AddRange(ClassBoxes(themes));
        problems.AddRange(SavedButNotRead(themes));
        problems.AddRange(ReportKeyboard(themes));
        problems.AddRange(HolidayNotAdded(themes));
        return problems;
    }

    // BUG-096: Save must not say "Saved." over a holiday that was typed and never added.
    private static IEnumerable<string> HolidayNotAdded(ThemeService themes)
    {
        var office = new Office();
        var (window, page) = SettingsCheck.Open(themes, new SettingsCheck.School(), 1366, 720, office: office);
        var tabs = GalleryCheck.Elements(page).OfType<SegmentedChoice>().Single();
        var calendar = Choose<CalendarSection>(window, page, tabs, 3);
        Named<TextBox>(calendar, "HolidayName").Text = "Diwali";
        Named<DatePicker>(calendar, "From").SelectedDate = new DateTime(2026, 11, 8);
        Wait(calendar.SaveAsync());

        if (office.Holidays.Count == 0 && (calendar.Message == SettingsSection.Saved || !calendar.HasUnsavedWork))
        {
            yield return "Save said a holiday was saved that was never added";
        }

        // Emptied and saved, or closing the window would ask about unsaved work.
        Named<TextBox>(calendar, "HolidayName").Text = string.Empty;
        Named<DatePicker>(calendar, "From").SelectedDate = null;
        Wait(calendar.SaveAsync());
        window.Close();
    }

    // Every section at the two sizes, in both themes.
    private static IEnumerable<string> Fit(ThemeService themes)
    {
        foreach (var (theme, width, height) in new[] { (AppTheme.Light, 1080, 560), (AppTheme.Dark, 1366, 720) })
        {
            themes.Apply(theme);
            var (window, page) = SettingsCheck.Open(themes, new SettingsCheck.School(), width, height);
            var tabs = GalleryCheck.Elements(page).OfType<SegmentedChoice>().Single();

            foreach (var tab in new[] { 0, 1, 2, 3, 4, 5, 6 })
            {
                tabs.SelectedIndex = tab;
                window.UpdateLayout();
                SettingsCheck.Until(() => page.MainButton is { IsEnabled: true });
                window.UpdateLayout();

                foreach (var problem in GalleryCheck.Cut(page))
                {
                    yield return $"{tabs.Items[tab]} {theme} {width}: {problem}";
                }

                if (page.MainButton is not { } save || !GalleryCheck.Elements(window).Contains(save))
                {
                    yield return $"{tabs.Items[tab]}: Save is not in the window's footer";
                }
            }

            window.Close();
        }

        themes.Apply(AppTheme.Light);
    }

    private static IEnumerable<string> Sections(ThemeService themes)
    {
        var office = new Office();
        var (window, page) = SettingsCheck.Open(themes, new SettingsCheck.School(), 1366, 720, office: office);
        var tabs = GalleryCheck.Elements(page).OfType<SegmentedChoice>().Single();

        // School: the licence key warning can be turned back from.
        var school = Choose<SchoolSection>(window, page, tabs, 0);
        var name = Named<TextBox>(school, "SchoolName");
        name.Text = "Moonrise School";
        var warned = 0;
        var open = true;
        school.ConfirmName = _ =>
        {
            warned++;
            open = name.IsEnabled;
            return false;
        };
        office.WarnName = true;
        name.Focus();
        Wait(school.SaveAsync());

        // BUG-098: nothing can be typed while the page is being saved.
        if (open || !name.IsEnabled || FocusManager.GetFocusedElement(window) != name)
        {
            yield return "The boxes were not off during Save, or the keyboard did not come back to its box";
        }

        if (warned != 1 || office.School.Name != "Sunrise School" || !school.HasUnsavedWork)
        {
            yield return "Keeping the old name did not stop the save";
        }

        school.ConfirmName = _ => true;
        school.SaveButton.Focus();
        Wait(school.SaveAsync());

        if (office.School.Name != "Moonrise School" || school.HasUnsavedWork || school.Message != SettingsSection.Saved)
        {
            yield return "The school's details were not saved";
        }

        if (FocusManager.GetFocusedElement(window) != school.SaveButton)
        {
            yield return "After Save the keyboard is not on Save again (DEC-48), it is on "
                + (FocusManager.GetFocusedElement(window)?.ToString() ?? "nothing");
        }

        // A file that is not a picture.
        var bad = Path.GetTempFileName();
        File.WriteAllText(bad, "not a picture");
        school.ChooseFile = () => bad;
        ShellCheck.Click(Named<Button>(school, "ChooseLogo"));

        if (school.Problem != SaveSchoolAction.LogoRefused || school.HasUnsavedWork)
        {
            yield return "A file that is not a picture was not refused as a logo";
        }

        File.Delete(bad);

        // A large picture is made small before it is saved.
        var large = Path.GetTempFileName();
        var drawn = BitmapSource.Create(2000, 1000, 96, 96, PixelFormats.Gray8, null, new byte[2000 * 1000], 2000);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(drawn));

        using (var file = File.Create(large))
        {
            encoder.Save(file);
        }

        school.ChooseFile = () => large;
        ShellCheck.Click(Named<Button>(school, "ChooseLogo"));
        Wait(school.SaveAsync());
        File.Delete(large);

        if (office.Logo is not { } kept || Size(kept.Content) != (600, 300))
        {
            yield return "A large logo was not made small and saved";
        }

        // The box that asks for a new name.
        var box = new RenameBox("Rename Physics", "Physics", "भौतिकी", askHindi: true);
        box.Show();
        box.UpdateLayout();

        foreach (var problem in GalleryCheck.Cut((FrameworkElement)box.Content))
        {
            yield return $"Rename box: {problem}";
        }

        box.Close();

        // Security: a bad number is refused and stays typed.
        var security = Choose<SecuritySection>(window, page, tabs, 5);
        var minutes = Named<TextBox>(security, "Minutes");
        minutes.Text = "90";
        Wait(security.SaveAsync());

        if (security.Problem != "Auto lock minutes must be from 1 to 60." || minutes.Text != "90" || !security.HasUnsavedWork)
        {
            yield return "A wrong number of minutes was not refused";
        }

        minutes.Text = "15";
        Wait(security.SaveAsync());

        if (office.Values["security.auto_lock_minutes"] != "15" || security.HasUnsavedWork)
        {
            yield return "The security settings were not saved";
        }

        // Calendar: marked days are asked about first.
        var calendar = Choose<CalendarSection>(window, page, tabs, 3);
        Named<TextBox>(calendar, "HolidayName").Text = "Diwali";
        Named<DatePicker>(calendar, "From").SelectedDate = new DateTime(2026, 11, 8);
        office.Marked = true;
        var holiday = Named<TextBox>(calendar, "HolidayName");
        var first = Named<DatePicker>(calendar, "From");
        var on = false;
        calendar.Confirm = _ =>
        {
            on |= holiday.IsEnabled || first.IsEnabled;
            return false;
        };
        var add = Named<Button>(calendar, "AddHoliday");
        holiday.Focus();
        ShellCheck.Click(add);
        SettingsCheck.Until(() => add.IsEnabled);

        // DEC-52: nothing can be typed while the holiday is saved, and the keyboard comes back.
        if (on || !holiday.IsEnabled || FocusManager.GetFocusedElement(window) != holiday)
        {
            yield return "The holiday boxes were not off during Add holiday, or the keyboard did not come back";
        }

        add.Focus();

        if (office.Holidays.Count != 0 || !calendar.HasUnsavedWork)
        {
            yield return "A holiday over marked days was added without a yes";
        }

        calendar.Confirm = _ =>
        {
            on |= holiday.IsEnabled || first.IsEnabled;
            return true;
        };
        ShellCheck.Click(add);
        SettingsCheck.Until(() => office.Holidays.Count == 1 && add.IsEnabled && !calendar.HasUnsavedWork);
        window.UpdateLayout();

        // The name box, ready for the next holiday.
        if (on || FocusManager.GetFocusedElement(window) != holiday)
        {
            yield return "The holiday boxes were on while a holiday was added, or Add holiday lost the keyboard";
        }

        if (!SettingsCheck.Words(calendar).Contains("Diwali  ·  08/11/2026  ·  Students and staff"))
        {
            yield return "The new holiday is not on the list";
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"Calendar with a holiday: {problem}";
        }

        // A holiday can be corrected.
        ShellCheck.Click(Buttons(calendar, "Edit")[0]);
        Named<TextBox>(calendar, "HolidayName").Text = "Deepavali";
        on = false;
        ShellCheck.Click(add);
        SettingsCheck.Until(() => office.Holidays[0].Name == "Deepavali" && add.IsEnabled && !calendar.HasUnsavedWork);
        window.UpdateLayout();

        if (on || office.Holidays is not [{ Name: "Deepavali" }] || add.Content as string != "Add holiday")
        {
            yield return "A holiday was not corrected";
        }

        // Printing: a printer that has gone is asked for again.
        office.Here = new PcSettings("Old printer", ReceiptLayout.Thermal);
        var printing = Choose<PrintingSection>(window, page, tabs, 6);
        var printers = Named<ComboBox>(printing, "Printer");

        if (printing.Problem != PrintingSection.ChooseAgain || printers.SelectedItem is not null)
        {
            yield return "A printer that is not there was not asked for again";
        }

        printers.SelectedIndex = 0;
        var test = Named<Button>(printing, "Test");
        test.Focus();
        ShellCheck.Click(test);
        SettingsCheck.Until(() => office.Tested is not null && test.IsEnabled);

        if (office.Tested != (ReceiptLayout.Thermal, "Counter") || FocusManager.GetFocusedElement(window) != test)
        {
            yield return "Print a test page did not use what is on the screen, or lost the keyboard";
        }

        Wait(printing.SaveAsync());

        if (office.Here != new PcSettings("Counter", ReceiptLayout.Thermal) || printing.HasUnsavedWork)
        {
            yield return "The printer and layout were not saved for this PC";
        }

        window.Close();
    }

    private static IEnumerable<string> Corrections(ThemeService themes)
    {
        var school = new SettingsCheck.School();
        var (window, page) = SettingsCheck.Open(themes, school, 1366, 720);
        var classes = SettingsCheck.Shown<ClassesSection>(page);
        SettingsCheck.Until(() => classes.SaveButton.IsEnabled);
        window.UpdateLayout();
        classes.AskName = _ => "Rose";
        ShellCheck.Click(Buttons(classes, "Rename")[0]);
        SettingsCheck.Until(() => SettingsCheck.Words(classes).Contains("Renamed."));

        if (school.Renamed != (11L, "Rose"))
        {
            yield return "Rename did not correct the section";
        }

        window.UpdateLayout();
        classes.ConfirmRemove = _ => true;
        ShellCheck.Click(Buttons(classes, "Remove")[0]);
        const string Refused = "Section A of Class 11 cannot be removed: a student is or was in it.";
        SettingsCheck.Until(() => SettingsCheck.Words(classes).Contains(Refused));
        window.UpdateLayout();

        if (!SettingsCheck.Words(classes).Contains(Refused))
        {
            yield return "A refused removal does not say why";
        }

        var tabs = GalleryCheck.Elements(page).OfType<SegmentedChoice>().Single();
        var subjects = Choose<SubjectsSection>(window, page, tabs, 2);
        window.UpdateLayout();
        subjects.ConfirmRemove = _ => true;
        ShellCheck.Click(Buttons(subjects, "Remove")[1]);
        SettingsCheck.Until(() => school.RemovedSubject is not null && SettingsCheck.Words(subjects).Contains("Removed."));
        window.UpdateLayout();
        subjects.AskName = _ => ("Physical science", null);
        ShellCheck.Click(Buttons(subjects, "Rename")[0]);
        SettingsCheck.Until(() => school.Renamed == (1L, "Physical science") && SettingsCheck.Words(subjects).Contains("Renamed."));

        if (school.RemovedSubject != 2 || school.Renamed != (1L, "Physical science"))
        {
            yield return "A subject was not removed or renamed";
        }

        window.Close();
    }

    // BUG-111: going back to the first class while the second is still being read.
    private static IEnumerable<string> ClassBoxes(ThemeService themes)
    {
        var school = new SettingsCheck.School();
        var (window, page) = SettingsCheck.Open(themes, school, 1366, 720);
        var tabs = GalleryCheck.Elements(page).OfType<SegmentedChoice>().Single();
        var section = Choose<SubjectsSection>(window, page, tabs, 2);
        var level = (ComboBox)section.FindName("Level");
        ((TextBox)section.FindName("NewName")).Text = "Yoga";
        ShellCheck.Click((Button)section.FindName("Add"));
        var keep = true;
        section.AskToLeave = () => !keep;
        level.SelectedIndex = 1;
        ShellCheck.Pump();
        keep = false;
        school.SubjectsDelay = 300;
        level.SelectedIndex = 1;
        level.SelectedIndex = 0;
        var until = DateTime.UtcNow.AddSeconds(2);
        SettingsCheck.Until(() => DateTime.UtcNow > until);
        school.SubjectsDelay = 0;
        ShellCheck.Click(section.SaveButton);
        SettingsCheck.Until(() => school.SavedSubjects is not null && !section.HasUnsavedWork);

        if (level.SelectedIndex != 0 || school.SavedSubjects is not { ClassId: 1 })
        {
            yield return "The class box and the class that was saved differ (BUG-111)";
        }

        window.Close();
    }

    // BUG-113: the save worked, but the list could not be read again.
    private static IEnumerable<string> SavedButNotRead(ThemeService themes)
    {
        var school = new SettingsCheck.School();
        var (window, page) = SettingsCheck.Open(themes, school, 1366, 720);
        var section = SettingsCheck.Shown<ClassesSection>(page);
        SettingsCheck.Until(() => section.SaveButton.IsEnabled);
        ((ComboBox)section.FindName("Level")).SelectedIndex = 13;
        ((TextBox)section.FindName("SectionName")).Text = "C";
        school.FailClasses = true;
        ShellCheck.Click(section.SaveButton);
        SettingsCheck.Until(() => school.SavedClasses is not null && section.SaveButton.IsEnabled && !school.FailClasses);

        if (section.HasUnsavedWork)
        {
            yield return "Saved sections still count as not saved (BUG-113)";
        }

        ShellCheck.Click(section.SaveButton);
        SettingsCheck.Until(() => school.SavedClasses is { NewSections.Count: 0 } && section.SaveButton.IsEnabled);
        window.UpdateLayout();

        if (school.SavedClasses is not { NewSections.Count: 0 }
            || SettingsCheck.Words(section).Any(text => text.StartsWith("There is already", StringComparison.Ordinal)))
        {
            yield return "A second Save sent the saved section again (BUG-113)";
        }

        window.Close();
    }

    // BUG-117: the keyboard after a problem report is made.
    private static IEnumerable<string> ReportKeyboard(ThemeService themes)
    {
        foreach (var refused in new[] { false, true })
        {
            var logs = Directory.CreateTempSubdirectory("report-check-").FullName;
            var report = new ProblemReport(
                new ReportFacts(refused), logs, "1.0.0",
                () => new PcFacts("Windows", 8L << 30, "1366 x 768", []), new SystemClock());

            foreach (var view in new FrameworkElement[] { new AboutView(report), new ProblemView("1", () => { }, () => { }, report) })
            {
                var window = new Window { Content = view, Width = 900, Height = 700, ShowInTaskbar = false };
                view.Width = 860;
                view.Height = 640;
                window.Show();
                window.UpdateLayout();
                var asked = (Button)view.FindName("Report");
                asked.Focus();
                ShellCheck.Click(asked);
                SettingsCheck.Until(() => asked.IsEnabled && GalleryCheck.Elements(view).OfType<ReportPanel>().Any());
                window.UpdateLayout();
                var panel = GalleryCheck.Elements(view).OfType<ReportPanel>().Single();
                var wanted = refused ? asked : (Button)panel.FindName("Save");

                if (FocusManager.GetFocusedElement(window) != wanted)
                {
                    yield return $"{view.GetType().Name}: the keyboard was lost after making a report (BUG-117)";
                }

                window.Close();
            }

            Directory.Delete(logs, recursive: true);
        }
    }

    private static T Choose<T>(ShellWindow window, SettingsPage page, SegmentedChoice tabs, int tab)
        where T : FrameworkElement, ISettingsSection
    {
        tabs.SelectedIndex = tab;
        window.UpdateLayout();
        SettingsCheck.Until(() => page.MainButton is { IsEnabled: true });
        window.UpdateLayout();
        return SettingsCheck.Shown<T>(page);
    }

    private static T Named<T>(FrameworkElement root, string name)
        where T : FrameworkElement =>
        GalleryCheck.Elements(root).OfType<T>().First(element => element.Name == name);

    private static List<Button> Buttons(FrameworkElement root, string text) =>
        GalleryCheck.Elements(root).OfType<Button>().Where(b => b.IsVisible && b.Content as string == text).ToList();

    private static (int Width, int Height) Size(byte[] picture)
    {
        using var bytes = new MemoryStream(picture);
        var frame = BitmapDecoder.Create(bytes, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        return (frame.PixelWidth, frame.PixelHeight);
    }

    private static void Wait(Task task)
    {
        SettingsCheck.Until(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    private sealed class ReportFacts(bool refused) : IReportData
    {
        public Result<ReportData> Read() => refused
            ? Result.Failure<ReportData>(new AppError(AppErrorKind.Outside, "The data is busy. Please try again."))
            : Result.Success(new ReportData([new TableCount("student", 1)], [], [], [], [], null, null));
    }

    /// <summary>Everything the four sections read and save, kept in memory.</summary>
    internal sealed class Office : ISchoolStore, IHolidayStore, IUnitOfWorkFactory, IUnitOfWork, ISettings, IHistory,
        IPcSettings, IReceiptPrinter, ILicenceStore
    {
        public SchoolManager.Application.Payroll.ISalaries Salaries => throw new NotSupportedException();

        public Dictionary<string, string> Values { get; } = new()
        {
            ["security.auto_lock_minutes"] = "10",
            ["security.teacher_logins"] = "OFF",
            ["security.attendance_edit_days"] = "7",
            ["staff.leave_by"] = "PRINCIPAL",
            ["attendance.first_punch_cutoff_minutes"] = string.Empty,
            ["home.staff_today_order"] = "PROBLEMS_FIRST",
            ["calendar.weekly_off_days"] = "7",
            ["print.receipt_hindi"] = "OFF",
            ["fees.split_mode"] = "A",
            ["fees.split_others_percent"] = "10",
            ["fees.fine_type"] = "NONE",
            ["fees.fine_amount_paise"] = "0",
            ["fees.fine_grace_days"] = "0",
            ["fees.fine_max_paise"] = "0",
            ["fees.mid_year_joiner"] = "FROM_JOINING_MONTH",
            ["fees.accountant_limit_paise"] = "0",
            ["fees.bounce_charge_paise"] = "0",
        };

        public SchoolProfile School { get; private set; } =
            new("Sunrise School", null, "12 Station Road", null, "0141-000000", null, null, null, null, null, null);

        /// <summary>True makes the licence key one that a new name would stop.</summary>
        public bool WarnName { get; set; }

        public bool Marked { get; set; }

        public List<Holiday> Holidays { get; } = [];

        public LogoImage? Logo { get; private set; }

        public PcSettings Here { get; set; } = new(null, ReceiptLayout.A4);

        public (ReceiptLayout, string)? Tested { get; private set; }

        public ISettings Settings => this;

        public IHistory History => this;

        public INumberSeries Numbers => throw new NotSupportedException();

        public IUsers Users { get; } = new UsersCheck.People();

        public SchoolManager.Application.Payroll.IStaff Staff { get; } = new EmptyStaffSetup();

        public SchoolManager.Application.Attendance.IAttendanceSetup Attendance { get; } = new EmptyStaffSetup();

        Result<SchoolPage> ISchoolStore.Read() => Result.Success(new SchoolPage(School, 1, null));

        // The check's own key pair is not the app's, so the warning is raised from the store instead.
        public Result<string?> ReadLicenceKey() => WarnName
            ? Result.Failure<string?>(new AppError(AppErrorKind.Rule, SaveSchoolAction.NameWarning))
            : Result.Success<string?>(null);

        public Result<(string SchoolName, string? Key)> ReadLicence() => Result.Success((School.Name, (string?)null));

        public Result SaveLicence(string schoolName, string licenceKey, CurrentUser user) => throw new NotSupportedException();

        public Result Save(SchoolProfile profile, long version, LogoChange? logo, CurrentUser user)
        {
            School = profile;
            Logo = logo?.New ?? Logo;
            return Result.Success();
        }

        Result<IReadOnlyList<Holiday>> IHolidayStore.Read() => Result.Success<IReadOnlyList<Holiday>>(Holidays.ToList());

        public Result Add(NewHoliday holiday, bool marksConfirmed, CurrentUser user)
        {
            if (Marked && !marksConfirmed)
            {
                return Result.Failure(new AppError(AppErrorKind.Rule, AddHolidayAction.MarksThere));
            }

            Holidays.Add(new Holiday(1, holiday.Name, holiday.From, holiday.To, holiday.AppliesTo, 1));
            return Result.Success();
        }

        public Result Change(long id, long version, NewHoliday holiday, bool marksConfirmed, CurrentUser user)
        {
            if (Marked && !marksConfirmed)
            {
                return Result.Failure(new AppError(AppErrorKind.Rule, AddHolidayAction.MarksThere));
            }

            Holidays[0] = Holidays[0] with { Name = holiday.Name, From = holiday.From, To = holiday.To, AppliesTo = holiday.AppliesTo };
            return Result.Success();
        }

        public Result Remove(long id, long version, CurrentUser user)
        {
            Holidays.RemoveAll(h => h.Id == id);
            return Result.Success();
        }

        public Result<T> Run<T>(Func<IUnitOfWork, Result<T>> work) => work(this);

        public void Commit()
        {
        }

        public void Dispose()
        {
        }

        public T Get<T>(Setting<T> setting) => setting.TryRead(Values[setting.Key], out var value)
            ? value
            : throw new InvalidOperationException(setting.Key);

        public Result Set<T>(Setting<T> setting, T value, CurrentUser user)
        {
            Values[setting.Key] = setting.Write(value);
            return Result.Success();
        }

        public long Add(CurrentUser user, HistoryEntry entry) => 1;

        PcSettings IPcSettings.Read() => Here;

        public Result Save(PcSettings settings)
        {
            Here = settings;
            return Result.Success();
        }

        public IReadOnlyList<string> Printers() => ["Counter", "Office"];

        public TestPrint PrintTestPage(ReceiptLayout layout, string printer)
        {
            Tested = (layout, printer);
            return new(true, "Sent to the printer.");
        }
    }
}
