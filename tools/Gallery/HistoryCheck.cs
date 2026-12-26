using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI44_History;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>UI-44 on made-up rows. What an admin gets is checked in HistoryTests.</summary>
internal static partial class StudentsCheck
{
    private static IEnumerable<string> History(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        problems.AddRange(HistoryLook(themes, AppTheme.Light, 1366, 720, folder));
        problems.AddRange(HistoryLook(themes, AppTheme.Dark, 1366, 720, folder));
        problems.AddRange(HistoryLook(themes, AppTheme.Light, 1080, 560, folder));
        problems.AddRange(HistoryHidden(themes, folder));
        problems.AddRange(HistoryPages(themes));
        problems.AddRange(HistoryStates(themes));
        return problems;
    }

    // 3 pictures of the list and 3 of the drawer.
    private static IEnumerable<string> HistoryLook(ThemeService themes, AppTheme theme, int width, int height, string folder)
    {
        var (window, view) = OpenHistory(themes, new Records(), Role.Principal, width, height, theme == AppTheme.Dark);
        var name = $"history-{theme}-{width}";
        var problems = new List<string>();
        Picture("list");
        OpenRow(view, "Student's details changed");
        Settle(window);
        Picture("drawer");
        var words = SettingsCheck.Words(view);

        foreach (var expected in new[] { "Before", "After", "Father's phone", "9876500000", "9876500001", "Typed wrongly" })
        {
            if (!words.Contains(expected))
            {
                problems.Add($"{name}: the drawer does not show \"{expected}\"");
            }
        }

        if (!IsOn(window, Named<StackPanel>(view, "Details")))
        {
            problems.Add($"{name}: the drawer cannot be scrolled with the keyboard");
        }

        problems.AddRange(HistoryOutlineInView(Named<StackPanel>(view, "Details")).Select(problem => $"{name}: {problem}"));

        if (Named<StackPanel>(view, "Details").FocusVisualStyle != window.FindResource("FocusOutline"))
        {
            problems.Add($"{name}: the text of the drawer has no clear outline");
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

    // The outline of the text is drawn 3 outside it. Taking the focus must not scroll the text, or the top of the
    // outline is cut (DEC-106, PR 86).
    private static IEnumerable<string> HistoryOutlineInView(FrameworkElement details)
    {
        var scroll = Ancestors(details).OfType<ScrollViewer>().FirstOrDefault();

        if (scroll is null)
        {
            yield return "the drawer text has no scroll area to check";
            yield break;
        }

        if (scroll.VerticalOffset > 0.5)
        {
            yield return "the drawer text is scrolled when it takes the focus";
        }

        var box = details.TransformToAncestor(scroll).TransformBounds(new Rect(details.RenderSize));
        const double Outline = 3;

        if (box.Top - Outline < -0.5 || box.Left - Outline < -0.5 || box.Right + Outline > scroll.ViewportWidth + 0.5)
        {
            yield return "the outline of the drawer text is not all inside the visible part";
        }
    }

    private static IEnumerable<DependencyObject> Ancestors(DependencyObject child)
    {
        for (var parent = System.Windows.Media.VisualTreeHelper.GetParent(child); parent is not null;
            parent = System.Windows.Media.VisualTreeHelper.GetParent(parent))
        {
            yield return parent;
        }
    }

    // 1 picture.
    private static IEnumerable<string> HistoryHidden(ThemeService themes, string folder)
    {
        var (window, view) = OpenHistory(themes, new Records(), Role.Admin);
        OpenRow(view, "Receipt saved");
        Settle(window);
        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "history-admin-hidden.png"));
        var words = SettingsCheck.Words(view.Side);

        if (!words.Contains(HistoryDrawer.OnlyPrincipal) || words.Contains("Before"))
        {
            yield return $"An admin who opens a receipt reads: {string.Join(" / ", words)}";
        }

        window.Close();
    }

    private static IEnumerable<string> HistoryPages(ThemeService themes)
    {
        var records = new Records();
        var (window, view) = OpenHistory(themes, records, Role.Principal);

        if (!SettingsCheck.Words(view).Contains("1 to 50 of 1,20,000"))
        {
            yield return $"The history of 1,20,000 rows says: {string.Join(" / ", SettingsCheck.Words(view).TakeLast(8))}";
        }

        ShellCheck.Click(Button("Next"));
        Until(() => view.IsReady);
        Settle(window);

        if (records.Asked.Page != 2 || !SettingsCheck.Words(view).Contains("51 to 100 of 1,20,000"))
        {
            yield return $"Next asks for page {records.Asked.Page}";
        }

        // A slow page hides Next while it loads (BUG-136).
        records.Wait = TimeSpan.FromSeconds(1);
        var next = Button("Next");
        next.Focus();
        ShellCheck.Click(next);
        Until(() => SettingsCheck.Words(view).Contains("Loading the history..."));
        Until(() => view.IsReady);
        Settle(window);

        if (records.Asked.Page != 3 || !IsOn(window, Button("Next")))
        {
            yield return $"After a slow page {records.Asked.Page} the keyboard is on {FocusManager.GetFocusedElement(window)}";
        }

        // On the last page Next is off. The user may also have gone elsewhere meanwhile.
        GalleryCheck.Elements(view).OfType<ListTable>().Single().Source!.Page = 2400;
        Until(() => view.IsReady);
        Settle(window);

        if (!GalleryCheck.Elements(Named<DatePicker>(view, "From")).Any(part => IsOn(window, (part as IInputElement)!))
            && !IsOn(window, Named<DatePicker>(view, "From")))
        {
            yield return $"After the last page the keyboard is on {FocusManager.GetFocusedElement(window)}";
        }

        ShellCheck.Click(Button("Previous"));
        Until(() => SettingsCheck.Words(view).Contains("Loading the history..."));
        Named<ComboBox>(view, "TypeFilter").Focus();
        Until(() => view.IsReady);
        Settle(window);

        if (!IsOn(window, Named<ComboBox>(view, "TypeFilter")))
        {
            yield return "A slow page takes the keyboard from the filter the user went to";
        }

        records.Wait = TimeSpan.Zero;

        // One after the other, because the reads run in the background and an older one can end last (BUG-144).
        Pick(Named<ComboBox>(view, "TypeFilter"), "Fees and receipts");
        Until(() => view.IsReady);
        Pick(Named<ComboBox>(view, "UserFilter"), "Ravi");
        Until(() => view.IsReady);
        Named<DatePicker>(view, "From").SelectedDate = new DateTime(2026, 12, 1);
        Until(() => view.IsReady);
        Named<DatePicker>(view, "To").SelectedDate = new DateTime(2026, 12, 24);
        Until(() => view.IsReady);

        if (records.Asked != (1, new HistoryFilter(new(2026, 12, 1), new(2026, 12, 24), 71, HistoryKind.Fees)))
        {
            yield return $"The filters ask for {records.Asked}";
        }

        var table = GalleryCheck.Elements(view).OfType<ListTable>().Single();
        table.Source!.Sort(nameof(HistoryListLine.When), descending: false);
        Until(() => view.IsReady);

        if (!records.Asked.Filter.OldestFirst || table.Columns.Count(column => column.CanUserSort) != 1)
        {
            yield return "The time cannot be sorted, or another column can";
        }

        Named<DatePicker>(view, "To").SelectedDate = new DateTime(2026, 11, 1);
        Until(() => view.IsReady);
        Settle(window);

        if (!SettingsCheck.Words(view).Contains(ReadHistoryAction.WrongDates) || records.Asked.Filter.To != new DateOnly(2026, 12, 24))
        {
            yield return "A last date before the first is not refused";
        }

        ShellCheck.Click(Button("Clear filters"));
        Until(() => view.IsReady);

        if (records.Asked != (1, new HistoryFilter(OldestFirst: true)))
        {
            yield return $"Clear filters asks for {records.Asked}";
        }

        window.Close();

        Button Button(string text) => GalleryCheck.Elements(view).OfType<Button>().First(button => Equals(button.Content, text));
    }

    private static IEnumerable<string> HistoryStates(ThemeService themes)
    {
        var records = new Records { Fails = true };
        var (window, view) = OpenHistory(themes, records, Role.Admin, wait: "Try again");
        records.Fails = false;
        ShellCheck.Click(GalleryCheck.Elements(view).OfType<Button>().First(button => Equals(button.Content, "Try again")));
        Until(() => view.IsReady);
        Settle(window);

        if (!SettingsCheck.Words(view).Contains("Receipt saved") || Named<ComboBox>(view, "UserFilter").Items.Count != 4)
        {
            yield return "Try again does not load the history and its users";
        }

        window.Close();
    }

    private static (ShellWindow Window, HistoryView View) OpenHistory(
        ThemeService themes, Records records, Role role, int width = 1366, int height = 720, bool dark = false,
        string wait = "Receipt saved")
    {
        var view = new HistoryView(records, User(role));
        var window = ShellCheck.Open(themes, role, width, height, dark, at => at == PageId.Settings ? view : null);
        window.Go(PageId.Settings);
        Until(() => view.IsReady && SettingsCheck.Words(view).Contains(wait));
        Settle(window);
        return (window, view);
    }

    // With Enter on the row, as a user without a mouse does.
    private static void OpenRow(HistoryView view, string what)
    {
        var table = GalleryCheck.Elements(view).OfType<ListTable>().Single();
        var line = table.Items.Cast<HistoryListLine>().First(one => one.What == what);
        table.SelectedItem = line;
        table.ScrollIntoView(line);
        table.UpdateLayout();
        ShellCheck.Press((UIElement)table.ItemContainerGenerator.ContainerFromItem(line), Key.Enter);
    }

    internal sealed class Records : IHistoryRecords
    {
        public bool Fails { get; set; }

        public TimeSpan Wait { get; set; }

        public (int Page, HistoryFilter Filter) Asked { get; private set; }

        public Result<HistoryPage> Read(HistoryFilter filter, int page, HistoryAccess access)
        {
            Asked = (page, filter);
            Thread.Sleep(Wait);
            return Fails
                ? Result.Failure<HistoryPage>(new AppError(AppErrorKind.Outside, "The data is busy."))
                : Result.Success(new HistoryPage([.. Enumerable.Range(0, 50).Select(at => Line(at, access))], 120_000, page, true));
        }

        public Result<IReadOnlyList<HistoryUser>> Users() => Fails
            ? Result.Failure<IReadOnlyList<HistoryUser>>(new AppError(AppErrorKind.Outside, "The data is busy."))
            : Result.Success<IReadOnlyList<HistoryUser>>([new(72, "Asha Principal"), new(71, "Ravi"), new(1, "System")]);

        public Result<long?> FirstBadRow() => throw new NotSupportedException();

        private static HistoryLine Line(int at, HistoryAccess access)
        {
            var when = new DateTimeOffset(2026, 12, 24, 11, 0, 0, TimeSpan.Zero).AddMinutes(-7 * at);
            var hidden = !access.Everything;

            return (at % 5) switch
            {
                0 => new(at, when, "Ravi", "Receipt saved", hidden ? null : "2026-27/0412, Asha Rao", null, hidden, hidden ? [] :
                    [new("Student", null, "Asha Rao"), new("Receipt number", null, "2026-27/0412"), new("Total", null, "₹5,400")]),
                1 => new(at, when, "Asha Principal", "Student's details changed", "Venkatanarasimha Rajuvaripeta", "Typed wrongly", false,
                    [new("Father's phone", "9876500000", "9876500001"), new("Address", "12 Station Road, Near the old water tank, Pune", "14 Station Road, Near the old water tank, Pune"), new("Email", null, "mohan@example.com"), new("Category", "General", "General")]),
                2 => new(at, when, "Asha Principal", "Setting changed", hidden ? null : "Late fine amount", null, hidden,
                    hidden ? [] : [new("Late fine amount", "₹50", "₹100")]),
                3 => new(at, when, "Ravi", "Logged in", "Ravi", null, false, []),
                _ => new(at, when, "System", "Backup made", null, null, false, [new("Kind", null, "Daily"), new("It worked", null, "Yes")]),
            };
        }
    }
}
