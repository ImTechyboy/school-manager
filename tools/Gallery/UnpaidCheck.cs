using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens;
using SchoolManager.Desktop.Screens.UI15_Unpaid;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Gallery;

/// <summary>UI-15 on made-up dues. The amounts themselves are checked in UnpaidFeesTests.</summary>
internal static partial class StudentsCheck
{
    private static IEnumerable<string> UnpaidFees(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        problems.AddRange(UnpaidLook(themes, AppTheme.Light, 1366, 720, folder));
        problems.AddRange(UnpaidLook(themes, AppTheme.Dark, 1366, 720, folder));
        problems.AddRange(UnpaidLook(themes, AppTheme.Light, 1080, 560, folder));
        problems.AddRange(FeesTabs(themes));
        problems.AddRange(UnpaidFilters(themes));
        problems.AddRange(UnpaidTicks(themes));
        problems.AddRange(UnpaidSlips(themes));
        problems.AddRange(UnpaidStates(themes));
        return problems;
    }

    // 3 pictures of the list and 3 of the drawer.
    private static IEnumerable<string> UnpaidLook(ThemeService themes, AppTheme theme, int width, int height, string folder)
    {
        var (window, view) = OpenUnpaid(themes, new Owing(), Role.Accountant, width, height, theme == AppTheme.Dark);
        var name = $"unpaid-{theme}-{width}";
        var problems = new List<string>();
        Tick(view, "Asha Rao");
        Picture("list");
        ShellCheck.Click(Named<Button>(view, "PrintSlips"));
        Until(() => view.IsReady);
        Picture("print");

        if (!InView(window, Named<Button>(view, "PrintNow")) || !IsOn(window, Named<ComboBox>(view, "Printer")))
        {
            problems.Add($"{name}: Print is out of view, or the printers do not have the keyboard");
        }

        window.Close();
        return problems;

        void Picture(string part)
        {
            Settle(window);
            problems.AddRange(GalleryCheck.Cut(view).Select(problem => $"{name} {part}: {problem}"));

            if (((ScrollViewer)window.FindName("PageScroll")).ScrollableHeight > 0.5)
            {
                problems.Add($"{name} {part}: the whole page scrolls");
            }

            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}-{part}.png"));
        }
    }

    // DEC-79: Collect fee is first, the tabs are in the line of the title, and they go when the page does.
    private static IEnumerable<string> FeesTabs(ThemeService themes)
    {
        var made = 0;
        var page = new FeesPage(
        [
            new FeesTab("Collect fee", () =>
            {
                made++;
                return new UserControl { Content = "Collect" };
            }),
            new FeesTab("Unpaid fees", () => NewUnpaid(new Owing(), Role.Accountant)),
        ]);
        var window = ShellCheck.Open(themes, Role.Accountant, 1080, 560, false, at => at == PageId.Fees ? page : null);
        var title = (ContentControl)window.FindName("TitlePart");
        window.Go(PageId.Fees);
        Settle(window);

        if (page.Screen.Content is not "Collect" || !ReferenceEquals(title.Content, page.TitlePart))
        {
            yield return "The Fees page does not start with Collect fee, or its tabs are not beside the title";
        }

        page.Open("Unpaid fees");
        Until(() => SettingsCheck.Words(page).Contains("Asha Rao"));

        if (page.Screen is not UnpaidView)
        {
            yield return "The tab Unpaid fees does not open the unpaid list";
        }

        page.Open("Collect fee");

        if (page.Screen.Content is not "Collect" || made != 2)
        {
            yield return "Going back to Collect fee does not make a new page";
        }

        window.Go(PageId.Home);

        if (title.Content is not null)
        {
            yield return "The tabs of Fees stay beside the title of another page";
        }

        window.Close();
    }

    private static IEnumerable<string> UnpaidFilters(ThemeService themes)
    {
        var (window, view) = OpenUnpaid(themes, new Owing(), Role.Accountant);
        var (classes, late) = (Named<ComboBox>(view, "Class"), Named<ComboBox>(view, "DaysLate"));
        var smallest = Named<MoneyBox>(view, "Smallest");

        if (Rows(view).Count != 50 || !SettingsCheck.Words(view).Contains("₹1,55,580")
            || string.Join(", ", classes.Items.Cast<object>()) != "All classes, Class 1, Class 2")
        {
            yield return $"The unpaid list starts wrongly: {string.Join(" / ", SettingsCheck.Words(view).Take(30))}";
        }

        Pick(classes, "Class 2");
        Pick(late, "30 days or more");
        Settle(window);

        if (Rows(view) is not ["Dev Shah"])
        {
            yield return $"Class 2 and 30 days late shows {string.Join(", ", Rows(view))}";
        }

        smallest.Text = "80000";
        Until(() => SettingsCheck.Words(view).Contains("Nothing matches these filters"));

        if (!SettingsCheck.Words(view).Contains("Nothing matches these filters") || Named<Button>(view, "PhoneList").IsEnabled)
        {
            yield return "Filters that match nobody do not say so, or the phone list can still be saved";
        }

        ShellCheck.Click(Button(view, "Clear filters"));
        Settle(window);

        if (Rows(view).Count != 50 || smallest.Text.Length > 0)
        {
            yield return "Clear filters does not bring everybody back";
        }

        window.Close();
    }

    // No tick means everybody. A tick hidden by a filter does not count.
    private static IEnumerable<string> UnpaidTicks(ThemeService themes)
    {
        var desk = new Owing();
        var (window, view) = OpenUnpaid(themes, desk, Role.Principal);
        long? collect = null;
        view.CollectAsked += (_, id) => collect = id;
        view.ChooseWhere = (name, _) => name;
        Save();

        if (desk.Saved is not { Name: "Unpaid fees 2026-12-24.xlsx", Count: 62 }
            || !SettingsCheck.Words(view).Contains("The phone list of 62 students is saved."))
        {
            yield return $"With no ticks the phone list has {desk.Saved?.Count} students";
        }

        Tick(view, "Asha Rao");
        Tick(view, "Dev Shah");
        Save();

        if (desk.Saved is not { Count: 2 } || Named<CheckBox>(view, "TickAll").IsChecked == true
            || Note(view) != "The slips and the phone list are for the 2 students ticked.")
        {
            yield return $"With two ticks the phone list has {desk.Saved?.Count} students, and the page says: {Note(view)}";
        }

        Pick(Named<ComboBox>(view, "Class"), "Class 2");
        Settle(window);
        Save();

        if (desk.Saved is not { Count: 1 } || Note(view) != "The slips and the phone list are for the 1 student ticked.")
        {
            yield return "A tick that a filter hides still counts";
        }

        var all = Named<CheckBox>(view, "TickAll");
        all.IsChecked = true;
        ShellCheck.Click(all);
        Save();

        if (desk.Saved is not { Count: 2 })
        {
            yield return $"Tick all in Class 2 gives {desk.Saved?.Count} students";
        }

        ShellCheck.Click(Button(view, "Collect"));

        if (collect != 60 || Lines(view).Count(line => line.IsTicked) != 2)
        {
            yield return $"Collect asks for student {collect}, or changes a tick";
        }

        window.Close();

        void Save()
        {
            ShellCheck.Click(Named<Button>(view, "PhoneList"));
            Until(() => view.IsReady);
            Settle(window);
        }
    }

    private static IEnumerable<string> UnpaidSlips(ThemeService themes)
    {
        var desk = new Owing { Message = "The printer is off." };
        var (window, view) = OpenUnpaid(themes, desk, Role.Accountant);
        view.ChooseWhere = (name, _) => name;
        Tick(view, "Asha Rao");
        Press("PrintSlips");
        var words = SettingsCheck.Words(view);

        if (Named<ComboBox>(view, "Printer").SelectedItem as string != "Office" || !words.Contains("1 student, 3 on a page: 1 A4 page."))
        {
            yield return "The print drawer does not offer the A4 printer, or does not say how many pages";
        }

        Press("PrintNow");

        if (!SettingsCheck.Words(view).Contains("The printer is off.") || !Named<Drawer>(view, "PrintSide").IsOpen)
        {
            yield return "A printer that is off is not said in the drawer";
        }

        desk.Message = null;
        Press("PrintNow");

        if (Named<Drawer>(view, "PrintSide").IsOpen || desk.Printed is not ("Office", 1)
            || !SettingsCheck.Words(view).Contains("The slips of 1 student were sent to the printer."))
        {
            yield return "Slips that printed do not close the drawer and say so";
        }

        Press("PrintSlips");
        Press("SavePdf");

        if (desk.Saved is not { Name: "Fee reminders 2026-12-24.pdf", Count: 1 } || Named<Drawer>(view, "PrintSide").IsOpen)
        {
            yield return "The slips are not saved as a PDF";
        }

        window.Close();

        // A PC without a printer can still save them.
        var (second, bare) = OpenUnpaid(themes, new Owing { HasPrinters = false }, Role.Accountant);
        ShellCheck.Click(Named<Button>(bare, "PrintSlips"));
        Until(() => bare.IsReady);
        Settle(second);

        if (Named<Button>(bare, "PrintNow").IsEnabled || !IsOn(second, Named<Button>(bare, "SavePdf")))
        {
            yield return "Without a printer the drawer does not lead to the PDF";
        }

        second.Close();

        void Press(string button)
        {
            ShellCheck.Click(Named<Button>(view, button));
            Until(() => view.IsReady);
            Settle(window);
        }
    }

    private static IEnumerable<string> UnpaidStates(ThemeService themes)
    {
        var (window, view) = OpenUnpaid(themes, new Owing { Nobody = true }, Role.Accountant, wait: "Nobody owes fees. Well done!");

        if (Named<Button>(view, "PrintSlips").IsEnabled || Named<CheckBox>(view, "TickAll").IsVisible)
        {
            yield return "Slips can be printed when nobody owes fees";
        }

        window.Close();
        const string Failed = "The list could not be loaded. Your data is safe. Try again.";
        var desk = new Owing { Fails = true };
        (window, view) = OpenUnpaid(themes, desk, Role.Accountant, wait: Failed);
        desk.Fails = false;
        ShellCheck.Click(Button(view, "Try again"));
        Until(() => view.IsReady);
        Settle(window);

        if (Rows(view).Count != 50)
        {
            yield return "Try again does not load the unpaid list";
        }

        window.Close();
    }

    private static (ShellWindow Window, UnpaidView View) OpenUnpaid(
        ThemeService themes, Owing desk, Role role, int width = 1366, int height = 720, bool dark = false, string wait = "Asha Rao")
    {
        var view = NewUnpaid(desk, role);
        var page = new FeesPage([new FeesTab("Collect fee", () => new UserControl()), new FeesTab("Unpaid fees", () => view)]);
        var window = ShellCheck.Open(themes, role, width, height, dark, at => at == PageId.Fees ? page : null);
        window.Go(PageId.Fees);
        page.Open("Unpaid fees");
        Until(() => SettingsCheck.Words(view).Contains(wait));
        Settle(window);
        return (window, view);
    }

    private static UnpaidView NewUnpaid(Owing desk, Role role) =>
        new(new UnpaidParts(desk, desk, desk, desk), User(role));

    private static List<UnpaidLine> Lines(UnpaidView view) =>
        [.. Named<ListTable>(view, "Unpaid").Items.Cast<UnpaidLine>()];

    private static List<string> Rows(UnpaidView view) => [.. Lines(view).Select(line => line.Name)];

    private static string Note(UnpaidView view) => Named<TextBlock>(view, "Note").Text;

    private static Button Button(UnpaidView view, string text) =>
        GalleryCheck.Elements(view).OfType<Button>().First(button => Equals(button.Content, text));

    // With Enter on the row, as a user without a mouse does.
    private static void Tick(UnpaidView view, string name)
    {
        var table = Named<ListTable>(view, "Unpaid");

        if (Lines(view).SingleOrDefault(line => line.Name == name) is not { } line)
        {
            table.Source!.Page = 2;
            table.UpdateLayout();
            line = Lines(view).Single(one => one.Name == name);
        }

        table.SelectedItem = line;
        table.UpdateLayout();
        table.ScrollIntoView(line);
        table.UpdateLayout();
        ShellCheck.Press((UIElement)table.ItemContainerGenerator.ContainerFromItem(line), Key.Enter);
    }

    /// <summary>62 students who owe: 60 in Class 1 and 2 in Class 2.</summary>
    private sealed class Owing : IUnpaidFees, IReminderPaper, IPhoneListFile, IPcSettings
    {
        public bool Nobody { get; init; }

        public bool Fails { get; set; }

        public bool HasPrinters { get; init; } = true;

        /// <summary>What a printer that does not print says.</summary>
        public string? Message { get; set; }

        public (string Name, int Count)? Saved { get; private set; }

        public (string Printer, int Count)? Printed { get; private set; }

        public Result<UnpaidList> ReadUnpaid() => Fails
            ? Result.Failure<UnpaidList>(new AppError(AppErrorKind.Outside, "The data is busy."))
            : Result.Success(new UnpaidList(
                Today, new SchoolSnapshot("Test School", null, "12 Station Road", null, "020 1234567", null, null, null, "Accountant"),
                false, Nobody ? [] : People()));

        public IReadOnlyList<string> Printers() => HasPrinters ? ["Counter", "Office"] : [];

        public TestPrint Print(UnpaidChoice students, string printer)
        {
            Printed = Message is null ? (printer, students.Rows.Count) : null;
            return new TestPrint(Message is null, Message ?? "Sent to the printer.");
        }

        public Result SavePdf(UnpaidChoice students, string path) => Save(students, path);

        public Result Save(UnpaidChoice students, string path)
        {
            Saved = (path, students.Rows.Count);
            return Result.Success();
        }

        // Receipts print on 80mm paper here, so the slips need the other printer.
        public PcSettings Read() => new("Counter", ReceiptLayout.Thermal);

        public Result Save(PcSettings settings) => throw new NotSupportedException();

        private static UnpaidStudent[] People() =>
        [
            Person(1, "Asha Rao", 1, "A", 14, 1590) with { NameHindi = "आशा राव" },
            Person(2, "Binu Shah", 1, "A", 14, 990) with { Phone = null },
            .. Enumerable.Range(3, 57).Select(id => Person(id, $"Student {id}", 1, "B", 14, 1000)),
            Person(61, "Chand Kumar", 1, "B", 268, 25000) with { HasLeft = true },
            Person(60, "Esha Rao", 2, "A", 0, 1000),
            Person(62, "Dev Shah", 2, "A", 44, 70000),
        ];

        private static UnpaidStudent Person(int id, string name, int level, string section, int late, long rupees) => new(
            id, $"{id:0000}", name, null, $"Class {level} {section}", level, $"Class {level}", (level * 2) + (section == "B" ? 1 : 0),
            false, "Mohan", "9876500000", Today.AddDays(-late), late, Money.FromRupees(rupees));
    }
}
