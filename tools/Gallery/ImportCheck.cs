using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Desktop.Screens.UI13_Import;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>UI-13, on files that are made up here. Real files are read and saved in ImportTests.</summary>
internal static partial class StudentsCheck
{
    private static IEnumerable<string> Imports(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        problems.AddRange(ImportLook(themes, AppTheme.Light, 1366, 720, folder));
        problems.AddRange(ImportLook(themes, AppTheme.Dark, 1366, 720, folder));
        problems.AddRange(ImportLook(themes, AppTheme.Light, 1080, 560, folder));
        problems.AddRange(ImportHalfWidth(themes, folder));
        problems.AddRange(ImportFile(themes));
        problems.AddRange(ImportFamilies(themes));
        problems.AddRange(ImportRefused(themes));
        problems.AddRange(LeaveImport(themes));
        problems.AddRange(WhoImports(themes));
        return problems;
    }

    // Each state of the page, with nothing cut off and Import always in the footer.
    private static IEnumerable<string> ImportLook(ThemeService themes, AppTheme theme, int width, int height, string folder)
    {
        var (window, page, view) = OpenImport(themes, new School(), Role.AdmissionClerk, width, height, theme == AppTheme.Dark);
        var name = $"import-{theme}-{width}";
        var problems = new List<string>();

        void Picture(string part)
        {
            Settle(window);
            problems.AddRange(GalleryCheck.Cut(page).Select(problem => $"{name} {part}: {problem}"));

            if (((ScrollViewer)window.FindName("PageScroll")).ScrollableHeight > 0.5)
            {
                problems.Add($"{name} {part}: the whole page scrolls");
            }

            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}-{part}.png"));
        }

        Picture("steps");
        CheckFile(page, view, "mixed.xlsx");
        Picture("check");
        var tabs = Named<SegmentedChoice>(page, "ImportTabs");
        tabs.SelectedIndex = 1;
        Picture("groups");

        if (Below(page).OfType<ListTable>().Single().ActualHeight < 100)
        {
            problems.Add($"{name}: there is no room for a group in the table");
        }

        tabs.SelectedIndex = 0;
        Settle(window);

        if (page.MainButton is not { IsVisible: true, IsEnabled: true, Content: "Import 212 students" } main || !IsOn(window, main))
        {
            problems.Add($"{name}: the footer does not offer to import the 212 good rows");
        }

        ShellCheck.Click(page.MainButton!);
        Until(() => view.Done is not null);
        Picture("done");
        window.Close();
        return problems;
    }

    // Issue 253: the import page fits a window of half a screen in each of its states: the two steps, the checked file with its rows to fix, the
    // brothers and sisters, and the end. No sideways scroll, nothing past the right edge, no cut; the row number and the name of a row to fix stay.
    private static IEnumerable<string> ImportHalfWidth(ThemeService themes, string folder)
    {
        foreach (var (width, height) in HalfWidthProbe.Sizes)
        {
            var (window, page, view) = OpenImport(themes, new School(), Role.AdmissionClerk, width, height);
            var problems = new List<string>();

            void Look(string part)
            {
                Settle(window);
                problems.AddRange(HalfWidthProbe.Problems(window, view, $"import {part} {width}"));
                problems.AddRange(GalleryCheck.Cut(page).Select(problem => $"import {part} {width}: {problem}"));
            }

            Look("steps");
            CheckFile(page, view, "mixed.xlsx");
            Look("rows to fix");

            foreach (var heading in new[] { "Row", "Name", "What to fix" })
            {
                if (!Below(page).OfType<ListTable>().Single().Columns.Any(column => Equals(column.Header, heading) && column.Visibility == Visibility.Visible))
                {
                    problems.Add($"import rows to fix {width}: the {heading} column is not shown");
                }
            }

            if (width == 546)
            {
                GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "import-half-546.png"));
            }

            Named<SegmentedChoice>(page, "ImportTabs").SelectedIndex = 1;
            Look("brothers and sisters");
            Named<SegmentedChoice>(page, "ImportTabs").SelectedIndex = 0;
            Settle(window);
            ShellCheck.Click(page.MainButton!);
            Until(() => view.Done is not null);
            Look("done");

            foreach (var problem in problems)
            {
                yield return problem;
            }

            window.Close();
        }
    }

    private static IEnumerable<string> ImportFile(ThemeService themes)
    {
        var school = new School();
        var (window, page, view) = OpenImport(themes, school, Role.Admin);

        if (page.MainButton is not { Content: "Import students", IsEnabled: false } || !IsOn(window, Named<Button>(page, "SaveSheet")))
        {
            yield return "The import does not start with Import off and the keyboard on the first step";
        }

        view.ChooseWhere = name => name;
        ShellCheck.Click(Named<Button>(page, "SaveSheet"));
        Until(() => school.Written is not null && !view.IsBusy);
        Settle(window);

        if (school.Written is not { Path: "Students.xlsx", Rows.Count: 0 } || !IsOn(window, Named<Button>(page, "SaveSheet"))
            || !Bar(page).StartsWith("The sheet is saved.", StringComparison.Ordinal))
        {
            yield return "The empty sheet is not saved, or it is not said";
        }

        CheckFile(page, view, "mixed.xlsx");
        var words = SettingsCheck.Words(page);

        if (!words.Contains("212 ready, 6 need fixing, 3 may be duplicates") 
            || !words.Contains("File: mixed.xlsx  ·  New students will get numbers from 5213.")
            || !words.Contains("Rows to fix (9)") || !words.Contains("Brothers and sisters (4)")
            || !words.Contains("Enter the student's name.") || Bar(page).Length > 0
            || !words.Any(word => word.EndsWith("does not know them: Caste.", StringComparison.Ordinal)))
        {
            yield return $"The check page does not say what was found: {string.Join(" / ", words)}";
        }

        foreach (var problem in GalleryCheck.TableSpeedProblems(Below(page).OfType<ListTable>().Single(), "Import, rows to fix"))
        {
            yield return problem;
        }

        var rows = Names<ProblemLine>(page);

        if (rows.Count != 9 || rows[0].Row != "3" || !rows.Any(row => row.Reason.StartsWith("May be in the app already: Asha Rao", StringComparison.Ordinal)))
        {
            yield return $"The table has {rows.Count} problem rows instead of 9";
        }

        ShellCheck.Click(Named<Button>(page, "SaveProblems"));
        Until(() => school.Written!.Rows.Count > 0 && !view.IsBusy);
        Settle(window);

        if (school.Written is not { Path: "Students to fix.xlsx", Rows.Count: 9 } || !IsOn(window, Named<Button>(page, "SaveProblems")))
        {
            yield return "The problem rows are not saved to Excel";
        }

        // Staff decide about possible duplicates.
        var also = Named<CheckBox>(page, "WithPossible");
        also.IsChecked = true;
        also.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Settle(window);

        if (page.MainButton is not { Content: "Import 215 students" } || Names<ProblemLine>(page).Count != 6
            || !SettingsCheck.Words(page).Contains("215 ready, 6 need fixing") || !IsOn(window, Named<CheckBox>(page, "WithPossible")))
        {
            yield return "Ticking the possible duplicates does not add them";
        }

        ShellCheck.Click(page.MainButton!);
        Until(() => view.Done is not null);
        Settle(window);
        words = SettingsCheck.Words(page);

        if (school.Imported != 215 || !words.Contains("215 students were imported") || page.MainButton is not null
            || !words.Contains("5213") || !IsOn(window, Named<Button>(page, "ShowStudents")))
        {
            yield return $"The page does not say what was imported: {string.Join(" / ", words)}";
        }

        ShellCheck.Click(Named<Button>(page, "ImportAnother"));
        Settle(window);

        if (page.MainButton is not { Content: "Import students", IsEnabled: false } || !IsOn(window, Named<Button>(page, "ChooseFile")))
        {
            yield return "Import another file does not start again";
        }

        CheckFile(page, view, "good.xlsx");

        if (page.MainButton is not { Content: "Import 1 student", IsEnabled: true } || Below(page).OfType<ListTable>().Any())
        {
            yield return "A file with only good rows shows a table of problems";
        }

        ShellCheck.Click(Named<Button>(page, "ToList"));
        Until(() => Names(page).Contains("Pupil 2"));

        if (!Names(page).Contains("Pupil 2") || page.MainButton is not { Content: "New admission" })
        {
            yield return "The imported students are not in the list";
        }

        window.Close();
    }

    // DEC-75, the part on the screen.
    private static IEnumerable<string> ImportFamilies(ThemeService themes)
    {
        var school = new School();
        var (window, page, view) = OpenImport(themes, school, Role.AdmissionClerk);
        CheckFile(page, view, "mixed.xlsx");
        Named<SegmentedChoice>(page, "ImportTabs").SelectedIndex = 1;
        Settle(window);
        foreach (var problem in GalleryCheck.TableSpeedProblems(Below(page).OfType<ListTable>().Single(), "Import, brothers and sisters"))
        {
            yield return problem;
        }

        var lines = Names<GroupLine>(page);

        if (!lines.Select(line => line.Group.Count).SequenceEqual([2, 6, 7, 12]) || lines.Exists(line => line.IsLinked)
            || Named<CheckBox>(page, "TickAll").IsChecked != false
            || !lines[1].Students.Contains("Asha Rao, already in the school, no. 2026/1", StringComparison.Ordinal)
            || lines[1].Students.Contains("Old Student", StringComparison.Ordinal)
            || !lines[3].Students.EndsWith("and 5 more", StringComparison.Ordinal))
        {
            yield return $"The groups with the same phone are not shown right: {string.Join(" / ", lines.Select(line => line.Students))}";
        }

        // TEST-254: Tick all leaves out the large groups, and says so.
        const string LeftOut = "Groups of more than 6 students are not ticked. Check their phone number first.";
        var saysAtFirst = SettingsCheck.Words(page).Contains(LeftOut);
        TickAll(true);

        if (saysAtFirst || !lines.Select(line => line.IsLinked).SequenceEqual([true, true, false, false])
            || Named<CheckBox>(page, "TickAll").IsChecked != true || !SettingsCheck.Words(page).Contains(LeftOut))
        {
            yield return "Tick all does not tick the groups of 6 or fewer only, or does not say so";
        }

        TickAll(false);

        if (lines.Exists(line => line.IsLinked) || SettingsCheck.Words(page).Contains(LeftOut))
        {
            yield return "Tick all cannot be taken back";
        }

        // One by its box, one by Enter on its row, and a large one by hand.
        var table = Below(page).OfType<ListTable>().Single();
        Below(table).OfType<CheckBox>().First().IsChecked = true;
        table.SelectedItem = lines[1];
        table.UpdateLayout();
        var row = (DataGridRow)table.ItemContainerGenerator.ContainerFromItem(lines[1]);
        row.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(row)!, 0, Key.Enter)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });
        lines[2].IsLinked = true;
        Settle(window);

        if (!lines.Select(line => line.IsLinked).SequenceEqual([true, true, true, false]))
        {
            yield return "A group cannot be ticked by its box or by its row";
        }

        lines[1].IsLinked = false;

        if (Named<CheckBox>(page, "TickAll").IsChecked != false)
        {
            yield return "Tick all stays ticked when a group is not";
        }

        lines[1].IsLinked = true;

        // The ticks are kept while the rows to fix are looked at, and when the possible duplicates are added.
        Named<SegmentedChoice>(page, "ImportTabs").SelectedIndex = 0;
        Settle(window);
        var also = Named<CheckBox>(page, "WithPossible");
        also.IsChecked = true;
        also.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Settle(window);
        ShellCheck.Click(page.MainButton!);
        Until(() => view.Done is not null);
        Settle(window);

        if (school.Linked is not [{ Rows.Count: 2, StudentIds.Count: 0 }, { Rows.Count: 3, StudentIds: [1, 2, 3] },
                { Rows.Count: 7, StudentIds.Count: 0 }]
            || !SettingsCheck.Words(page).Contains(
                "3 groups of brothers and sisters are linked. You can link more on the Details tab of a student."))
        {
            yield return $"The ticked groups are not linked, or it is not said: {string.Join(" / ", SettingsCheck.Words(page))}";
        }

        // A file with nothing to fix shows its groups at once, with nothing ticked.
        ShellCheck.Click(Named<Button>(page, "ImportAnother"));
        Settle(window);
        CheckFile(page, view, "family.xlsx");
        lines = Names<GroupLine>(page);

        if (lines.Count != 1 || lines[0].IsLinked || Below(page).OfType<SegmentedChoice>().Any()
            || Below(page).OfType<Button>().Any(button => button.Name == "SaveProblems"))
        {
            yield return "A file with only good rows does not show its brothers and sisters";
        }

        window.Close();

        void TickAll(bool tick)
        {
            var all = Named<CheckBox>(page, "TickAll");
            all.IsChecked = tick;
            all.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Settle(window);
        }
    }

    // What the last step of setup opens. The list is read only when somebody goes back to it.
    private static IEnumerable<string> FromSetup(ThemeService themes)
    {
        foreach (var part in new[] { StudentsPart.Import, StudentsPart.Admission })
        {
            var page = new StudentsPage(Parts(new School()), User(Role.Principal));
            page.Open(part);
            var window = ShellCheck.Open(themes, Role.Principal, 1366, 720, false, at => at == PageId.Students ? page : null);
            window.Go(PageId.Students);
            Settle(window);

            if ((part == StudentsPart.Import ? page.Import : (object?)page.Admission) is null || page.MainButton is not { IsVisible: true })
            {
                yield return $"Setup does not open {part}";
            }

            ShellCheck.Click(Named<Button>(page, "ToList"));
            Until(() => Names(page).Contains("Asha Rao"));

            if (!Names(page).Contains("Asha Rao"))
            {
                yield return $"Back from {part} after setup, the list is empty";
            }

            window.Close();
        }
    }

    private static IEnumerable<string> ImportRefused(ThemeService themes)
    {
        var school = new School();
        var (window, page, view) = OpenImport(themes, school, Role.Principal, 1080, 560);
        view.ChooseFile = () => null;
        ShellCheck.Click(Named<Button>(page, "ChooseFile"));
        Settle(window);

        if (view.Check is not null || Bar(page).Length > 0)
        {
            yield return "Choosing no file does something";
        }

        CheckFile(page, view, "bad.xlsx");

        if (page.MainButton is not { Content: "Import students", IsEnabled: false } || !IsOn(window, Named<Button>(page, "SaveProblems"))
            || !SettingsCheck.Words(page).Contains("0 ready, 6 need fixing"))
        {
            yield return "Import is not off when nothing is ready";
        }

        // A file that cannot be read takes the earlier check away.
        CheckFile(page, view, "good.xlsx");
        CheckFile(page, view, "locked.xlsx");

        if (Bar(page) != "This file cannot be opened." || view.Check is not null || page.MainButton!.IsEnabled
            || !IsOn(window, Named<Button>(page, "ChooseFile")))
        {
            yield return "A file that cannot be read is not told, or the earlier one can still be imported";
        }

        CheckFile(page, view, "good.xlsx");
        school.NoSetup = true;
        ShellCheck.Click(page.MainButton!);
        Until(() => Bar(page).Length > 0 && !view.IsBusy);
        Settle(window);

        if (Bar(page) != "Finish setup first." || view.Done is not null || !page.MainButton!.IsEnabled || !IsOn(window, page.MainButton))
        {
            yield return "A refused import is not told, or loses the keyboard";
        }

        window.Close();
    }

    private static IEnumerable<string> LeaveImport(ThemeService themes)
    {
        var school = new School { Hold = new ManualResetEventSlim() };
        var (window, page, view) = OpenImport(themes, school, Role.Principal);
        CheckFile(page, view, "mixed.xlsx");
        var asked = 0;
        window.AskToLeave = () => ++asked > 1;
        ShellCheck.Click(page.MainButton!);
        Until(() => SettingsCheck.Words(page).Contains("Saving 50 of 212..."));

        if (!SettingsCheck.Words(page).Contains("Saving 50 of 212...") || !page.HasUnsavedWork || page.MainButton!.IsEnabled
            || Named<Button>(page, "ToList").IsEnabled || window.Go(PageId.Home) || asked != 1)
        {
            yield return "While the app saves, the page does not say so or can be left without a question";
        }

        // The second answer is Leave. Then nothing is saved.
        window.Go(PageId.Home);
        Settle(window);
        school.Hold.Set();
        Until(() => !view.IsBusy);

        if (school.Imported != 0 || view.Done is not null)
        {
            yield return "Leaving while the app saves still saves the students";
        }

        window.Close();
        school.Hold.Dispose();
    }

    private static IEnumerable<string> WhoImports(ThemeService themes)
    {
        foreach (var role in new[] { Role.Accountant, Role.Receptionist, Role.Teacher })
        {
            var (window, page) = Open(themes, new School(), role);

            if (Below(page).OfType<Button>().Any(button => button.Name == "Import"))
            {
                yield return $"{role} can import students";
            }

            window.Close();
        }

        var (empty, students) = Open(themes, new School { IsEmpty = true }, Role.AdmissionClerk, wait: "No students yet");
        ShellCheck.Click(Button(students, "Import from Excel"));
        Settle(empty);

        if (students.Import is null)
        {
            yield return "Import from Excel does not open the import";
        }

        empty.Close();
    }

    private static (ShellWindow Window, StudentsPage Page, ImportView View) OpenImport(
        ThemeService themes, School school, Role role, int width = 1366, int height = 720, bool dark = false)
    {
        var (window, page) = Open(themes, school, role, width, height, dark);
        ShellCheck.Click(Named<Button>(page, "Import"));
        Settle(window);
        return (window, page, page.Import!);
    }

    private static void CheckFile(StudentsPage page, ImportView view, string name)
    {
        view.ChooseFile = () => name;
        ShellCheck.Click(Below(page).OfType<Button>().First(button => button.Name is "ChooseFile" or "AnotherFile"));
        Until(() => !view.IsBusy);
        Settle(Window.GetWindow(page)!);
    }

    private static string Bar(StudentsPage page) => Below(page).OfType<MessageBar>().First().Text;

    private static List<T> Names<T>(StudentsPage page) => Below(page).OfType<ListTable>().Single().Items.Cast<T>().ToList();

    private sealed partial class School : IImportStore, IStudentSheets
    {
        /// <summary>The last sheet that was saved.</summary>
        public Sheet? Written { get; private set; }

        public int Imported { get; private set; }

        public IReadOnlyList<ImportFamily> Linked { get; private set; } = [];

        /// <summary>Keeps an import waiting after the first 50 students.</summary>
        public ManualResetEventSlim? Hold { get; init; }

        public Result<ImportFacts> ReadFacts() => Ready(() => new ImportFacts(
            Places, new DateOnly(2027, 3, 31),
            Students.Select(one => new KnownStudent(
                one.AdmissionNo, one.Student.FullName, one.Student.NameHindi, one.Student.DateOfBirth!.Value, null,
                one.Parents.Select(parent => parent.Phone).OfType<string>().ToList(), one.Id, null, one.Status == StudentStatus.Active)).ToList(),
            16, 4));

        public Result<SheetChoices> ReadChoices() => Ready(() => new SheetChoices([("Class 1", ["A", "B"])], new DateOnly(2026, 4, 1)));

        public Result<int> Import(
            StudentFile file, Func<ImportFacts, Result<ImportPlan>> choose, CurrentUser user, IProgress<int>? saved,
            CancellationToken stop)
        {
            if (NoSetup)
            {
                return Result.Failure<int>(new AppError(AppErrorKind.Rule, "Finish setup first."));
            }

            var chosen = choose(ReadFacts().Value);

            if (!chosen.IsSuccess)
            {
                return Result.Failure<int>(chosen.Error!);
            }

            saved?.Report(50);
            Hold?.Wait(TimeSpan.FromSeconds(20), CancellationToken.None);
            stop.ThrowIfCancellationRequested();
            Imported = chosen.Value.Students.Count;
            Linked = chosen.Value.Families;

            foreach (var one in chosen.Value.Students.Take(5))
            {
                Students.Add(Person(
                    Students.Count + 1, one.AdmissionNo, one.Admission.Student.FullName, null, (int)one.Admission.ClassSectionId!, null));
            }

            return Result.Success(Imported);
        }

        public Result Write(string path, SheetChoices choices, IReadOnlyList<ProblemRow> rows)
        {
            Written = new Sheet(path, rows);
            return Result.Success();
        }

        // 221 rows: 212 good ones, 6 with mistakes and 3 who may be the same as another student.
        public Result<StudentFile> Read(string path)
        {
            if (path == "locked.xlsx")
            {
                return Result.Failure<StudentFile>(new AppError(AppErrorKind.Outside, "This file cannot be opened."));
            }

            var rows = Enumerable.Range(2, path == "good.xlsx" ? 1 : 221).Select(Row).ToList();

            if (path == "good.xlsx")
            {
                rows[0].Cells[StudentColumn.AdmissionNo] = new("9001");
                rows[0].Cells[StudentColumn.FullName] = new("Another Pupil");
                return Result.Success(new StudentFile(path, "", rows.Select(Whole).ToList(), []));
            }

            // Groups with the same phone, of 2, 6, 7 and 12. The 6 are three rows and three who are in the school.
            string[] names = ["Anil", "Bela", "Chetan", "Divya", "Esha", "Farhan", "Gita", "Hari", "Indu", "Jai", "Kamal", "Leela"];

            void SamePhone(int first, int count, string phone, string surname)
            {
                for (var i = 0; i < count; i++)
                {
                    rows[first + i].Cells[StudentColumn.FullName] = new($"{names[i]} {surname}");
                    rows[first + i].Cells[StudentColumn.FatherPhone] = new(phone);
                }
            }

            SamePhone(10, 2, "9811111111", "Kale");

            if (path == "family.xlsx")
            {
                return Result.Success(new StudentFile(path, "", rows.Skip(10).Take(2).Select(Whole).ToList(), []));
            }

            SamePhone(50, 3, "9876543210", "Rao");
            SamePhone(110, 7, "9833333333", "Sen");
            SamePhone(130, 12, "9822222222", "Bose");
            rows[1].Cells[StudentColumn.FullName] = new("");
            rows[8].Cells[StudentColumn.FatherPhone] = new("9.8E+09");
            rows[20].Cells[StudentColumn.BirthDate] = new("12/25/2016");
            rows[20].Cells[StudentColumn.Gender] = new("Boy");
            rows[20].Cells[StudentColumn.Section] = new("Z");
            rows[40].Cells[StudentColumn.AdmissionNo] = new("2026/1");
            rows[60].Cells[StudentColumn.Class] = new("Std 1");
            rows[80].Cells[StudentColumn.PreviousDues] = new("nil");
            rows[100].Cells[StudentColumn.FullName] = new("Asha Rao");
            rows[100].Cells[StudentColumn.BirthDate] = new("01/05/2016");
            rows[120].Cells[StudentColumn.FullName] = rows[121].Cells[StudentColumn.FullName] = new("Twin Pupil");
            rows[121].Cells[StudentColumn.BirthDate] = rows[120].Cells[StudentColumn.BirthDate];
            var kept = path == "bad.xlsx" ? rows.Where((_, i) => i is 1 or 8 or 20 or 40 or 60 or 80) : rows;
            return Result.Success(new StudentFile(path, "", kept.Select(Whole).ToList(), ["Caste"]));
        }

        private static SheetRow Whole((int Number, Dictionary<StudentColumn, SheetCell> Cells) row) => new(row.Number, row.Cells);

        private static (int Number, Dictionary<StudentColumn, SheetCell> Cells) Row(int number) => (number, new()
        {
            [StudentColumn.AdmissionNo] = new($"{4990 + number}"),
            [StudentColumn.FullName] = new($"Pupil {number}"),
            [StudentColumn.BirthDate] = new(new DateOnly(2018, 1, 1).AddDays(number).ToString("d'/'M'/'yyyy", System.Globalization.CultureInfo.InvariantCulture)),
            [StudentColumn.Gender] = new("Male"),
            [StudentColumn.Class] = new("Class 1"),
            [StudentColumn.Section] = new("A"),
            [StudentColumn.AdmissionDate] = new("01/04/2024"),
            [StudentColumn.FatherName] = new("Mohan"),
            [StudentColumn.FatherPhone] = new($"{9000000000 + number}"),
        });
    }

    private sealed record Sheet(string Path, IReadOnlyList<ProblemRow> Rows);
}
