using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Gallery;

/// <summary>UI-09 and the keys of UI_GUIDE.md section 8, on made-up answers. The search itself is checked in SearchTests.</summary>
internal static class SearchCheck
{
    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        problems.AddRange(Look(themes, AppTheme.Light, 1366, 720, folder));
        problems.AddRange(Look(themes, AppTheme.Dark, 1366, 720, folder));
        problems.AddRange(Look(themes, AppTheme.Light, 1080, 560, folder));
        problems.AddRange(Choosing(themes));
        problems.AddRange(Roles(themes));
        problems.AddRange(Waiting(themes));
        problems.AddRange(Keys(themes));
        return problems;
    }

    private static IEnumerable<string> Look(ThemeService themes, AppTheme theme, int width, int height, string folder)
    {
        var window = Open(themes, Role.Accountant, new Shelf(), width, height, theme == AppTheme.Dark);
        var name = $"search-{theme}-{width}";
        Type(window, "re");
        ShellCheck.Pump();
        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}.png"));

        foreach (var problem in GalleryCheck.Cut(Finder(window)))
        {
            yield return $"{name}: {problem}";
        }

        // The last line can be reached, also in the smallest window.
        Press(window, Key.Up);
        window.UpdateLayout();
        var scroll = (ScrollViewer)Finder(window).FindName("Scroll");
        var last = Lines(window)[^1];
        var bottom = last.TranslatePoint(new Point(0, last.ActualHeight), scroll).Y;

        if (bottom > scroll.ActualHeight + 0.5 || bottom < 0)
        {
            yield return $"{name}: the last line is not scrolled into view";
        }

        window.Close();
    }

    private static IEnumerable<string> Choosing(ThemeService themes)
    {
        var window = Open(themes, Role.Accountant, new Shelf());
        SearchHit? hit = null;
        window.SearchChosen += (_, chosen) => hit = chosen;
        var before = (Button)window.FindName("SearchButton");
        before.Focus();
        ShellCheck.Click(before);

        if (!window.IsSearchOpen || FocusManager.GetFocusedElement(window) != Box(window)
            || !SettingsCheck.Words(Finder(window)).Contains("Type a name, admission number, phone or receipt number."))
        {
            yield return "The search does not open with the cursor in its box and a hint";
        }

        window.Shortcut(Key.Escape, ModifierKeys.None);

        if (window.IsSearchOpen || FocusManager.GetFocusedElement(window) != before)
        {
            yield return "Esc does not close the search and give the cursor back";
        }

        // BUG-191: the buttons of the top bar close it too.
        foreach (var name in new[] { "AboutButton", "MenuButton" })
        {
            Type(window, "re");
            ShellCheck.Click((Button)ShellCheck.Part<TopBar>(window, "Bar").FindName(name));

            if (window.IsSearchOpen)
            {
                yield return $"The search stays open over the page after {name}";
            }
        }

        if (window.Current != PageId.About)
        {
            yield return "About does not open from the search";
        }

        window.Go(PageId.Home);
        Type(window, "re");

        if (!SettingsCheck.Words(Finder(window)).Contains("And 1,204 more. Type more to find them."))
        {
            yield return "The search does not say how many more there are";
        }

        Press(window, Key.Enter);

        if (hit is not StudentHit { Student.Id: 1 } || window.IsSearchOpen)
        {
            yield return "Enter does not open the first student";
        }

        Type(window, "re");
        Wait(Finder(window).TakeAsync(collect: true));

        if (hit is not CollectHit { Student.Id: 1 })
        {
            yield return "Ctrl+Enter does not collect a fee from the first student";
        }

        Type(window, "re");
        Press(window, Key.Down);
        Press(window, Key.Down);
        Press(window, Key.Enter);

        if (hit is not ReceiptHit { Receipt.Number: "2026-27/0012" })
        {
            yield return "Down and Enter do not open the receipt";
        }

        Type(window, "re");
        Press(window, Key.Up);
        Press(window, Key.Enter);

        if (hit is not PlaceHit { Place: { Title: Navigation.Receipts, IsPart: true, Page: PageId.Fees } })
        {
            yield return $"Up and Enter do not open the last screen, but {hit}";
        }

        Type(window, "zzz");
        hit = null;
        Press(window, Key.Enter);

        if (hit is not null || !window.IsSearchOpen || !SettingsCheck.Words(Finder(window)).Contains(QuickSearch.NothingFound))
        {
            yield return "A search without an answer does not say so";
        }

        Type(window, "bad");

        if (!SettingsCheck.Words(Finder(window)).Contains("The data is busy."))
        {
            yield return "A search that failed does not say why";
        }

        window.Close();
    }

    private static IEnumerable<string> Roles(ThemeService themes)
    {
        var window = Open(themes, Role.Teacher, new Shelf());
        SearchHit? hit = null;
        window.SearchChosen += (_, chosen) => hit = chosen;
        window.Shortcut(Key.K, ModifierKeys.Control);

        if (!SettingsCheck.Words(Finder(window)).Contains("Type a name, admission number or phone."))
        {
            yield return "A teacher is told to type a receipt number";
        }

        Type(window, "re");
        Wait(Finder(window).TakeAsync(collect: true));

        if (hit is not null)
        {
            yield return "A teacher can open Collect fee with Ctrl+Enter";
        }

        foreach (var (role, text, titles) in new (Role, string, string[])[]
        {
            (Role.Teacher, "fee", []),
            (Role.Teacher, "new", []),
            (Role.AdmissionClerk, "new adm", ["New admission"]),
            (Role.Accountant, "FEE", ["Fees", "Collect fee", "Unpaid fees"]),
            (Role.Accountant, "chequ", ["Cheques"]),
            (Role.Teacher, "chequ", []),
            (Role.Accountant, "admission", []),
            (Role.Receptionist, "abo", ["About and problem report"]),
            (Role.Principal, "%", []),
        })
        {
            var found = Navigation.Find(role, text).Select(place => place.Title).ToList();

            if (!found.SequenceEqual(titles))
            {
                yield return $"The {role} finds the screens {string.Join(", ", found)} for {text}";
            }
        }

        window.Close();
    }

    // Only the answer to the last letters is shown, and Enter waits for it.
    private static IEnumerable<string> Waiting(ThemeService themes)
    {
        var shelf = new Shelf();
        var window = Open(themes, Role.Accountant, shelf);
        SearchHit? hit = null;
        window.SearchChosen += (_, chosen) => hit = chosen;
        window.Shortcut(Key.K, ModifierKeys.Control);
        Box(window).Text = "slow";
        SettingsCheck.Until(() => shelf.Asked.Contains("slow"));
        Box(window).Text = "asha";
        ShellCheck.Press(Box(window), Key.Enter);
        SettingsCheck.Until(() => hit is not null);

        if (hit is not StudentHit { Student.Name: "Asha Rao" })
        {
            yield return $"Enter right after typing opens {hit}";
        }

        shelf.Slow.Set();
        window.Shortcut(Key.K, ModifierKeys.Control);
        Box(window).Text = "a";
        Box(window).Text = "as";
        SettingsCheck.Until(() => Finder(window).IsReady);

        if (shelf.Asked.Contains("a") || Box(window).Text != "as")
        {
            yield return "The search does not wait until the user stops typing";
        }

        window.Close();
    }

    private static IEnumerable<string> Keys(ThemeService themes)
    {
        var page = new Paper();
        var window = ShellCheck.Open(themes, Role.Accountant, 1366, 720, pages: _ => page);
        window.Shortcut(Key.S, ModifierKeys.Control);
        window.Shortcut(Key.N, ModifierKeys.Control);
        window.Shortcut(Key.P, ModifierKeys.Control);
        window.Shortcut(Key.K, ModifierKeys.Control);

        // The page waits while the search lies over it.
        if (window.Shortcut(Key.S, ModifierKeys.Control) || window.Shortcut(Key.P, ModifierKeys.Control)
            || page.Pressed != "Save New Print ")
        {
            yield return $"Ctrl+S, Ctrl+N and Ctrl+P press {page.Pressed}";
        }

        var locked = false;
        window.LockAsked += (_, _) => locked = true;
        window.Shortcut(Key.L, ModifierKeys.Control);

        if (!locked || window.IsSearchOpen)
        {
            yield return "Ctrl+L does not close the search and lock";
        }

        window.Shortcut(Key.K, ModifierKeys.Control);
        window.Shortcut(Key.F, ModifierKeys.Alt);

        if (window.Current != PageId.Fees || window.IsSearchOpen)
        {
            yield return "Alt+F in the search does not go to Collect fee";
        }

        window.HoldStill(true);
        window.Shortcut(Key.K, ModifierKeys.Control);

        if (window.IsSearchOpen)
        {
            yield return "The search opens while a restore replaces the data";
        }

        window.HoldStill(false);
        window.Close();
    }

    private static ShellWindow Open(
        ThemeService themes, Role role, Shelf shelf, int width = 1366, int height = 720, bool dark = false) =>
        ShellCheck.Open(themes, role, width, height, dark, search: shelf);

    private static QuickSearch Finder(ShellWindow window) => ShellCheck.Part<QuickSearch>(window, "Finder");

    private static TextBox Box(ShellWindow window) => (TextBox)Finder(window).FindName("Box");

    private static List<FrameworkElement> Lines(ShellWindow window) =>
        ((StackPanel)Finder(window).FindName("Lines")).Children.OfType<Border>().Cast<FrameworkElement>().ToList();

    private static void Type(ShellWindow window, string text)
    {
        window.Shortcut(Key.K, ModifierKeys.Control);
        Box(window).Text = text;
        SettingsCheck.Until(() => Finder(window).IsReady);
        window.UpdateLayout();
    }

    private static void Press(ShellWindow window, Key key)
    {
        ShellCheck.Press(Box(window), key);
        ShellCheck.Pump();
    }

    private static void Wait(Task work) => SettingsCheck.Until(() => work.IsCompleted);

    /// <summary>A page that notes which of its buttons was pressed.</summary>
    private sealed class Paper : UserControl, IPageFooter
    {
        public Paper()
        {
            MainButton = Make("Save");
            NewButton = Make("New");
            PrintButton = Make("Print");
            Content = new StackPanel { Children = { NewButton, PrintButton } };
        }

        event EventHandler? IPageFooter.MainButtonChanged
        {
            add { }
            remove { }
        }

        public string Pressed { get; private set; } = string.Empty;

        public Button? MainButton { get; }

        public Button? NewButton { get; }

        public Button? PrintButton { get; }

        private Button Make(string name)
        {
            var button = new Button { Content = name };
            button.Click += (_, _) => Pressed += $"{name} ";
            return button;
        }
    }

    /// <summary>Made-up answers.</summary>
    internal sealed class Shelf : ISearchQueries
    {
        public List<string> Asked { get; } = [];

        /// <summary>The answer to "slow" comes only after this.</summary>
        public ManualResetEventSlim Slow { get; } = new();

        public Result<SearchResult> Find(SearchQuestion question)
        {
            lock (Asked)
            {
                Asked.Add(question.Text);
            }

            if (question.Text == "slow")
            {
                Slow.Wait(TimeSpan.FromSeconds(20));
                return Result.Success(new SearchResult(new([Person(9, "Slow Person")], 0), SearchGroup<ReceiptRow>.None));
            }

            return question.Text switch
            {
                "bad" => Result.Failure<SearchResult>(new AppError(AppErrorKind.Outside, "The data is busy.")),
                "zzz" => Result.Success(new SearchResult(SearchGroup<StudentRow>.None, SearchGroup<ReceiptRow>.None)),
                _ => Result.Success(new SearchResult(
                    new(
                        [
                            Person(1, "Asha Rao") with { NameHindi = "आशा राव" },
                            Person(2, "Venkatanarasimharajuvaripeta Subrahmanyam") with
                            {
                                NameHindi = "वेंकटनरसिंहराजुवारिपेटा", ClassName = "Class 11 Commerce with Maths B",
                                Status = StudentStatus.Left,
                            },
                        ],
                        1204),
                    question.Receipts ? new([Receipt("2026-27/0012", ReceiptStatus.Valid), Receipt("2025-26/0012", ReceiptStatus.Cancelled)], 0) : SearchGroup<ReceiptRow>.None)),
            };
        }

        private static StudentRow Person(long id, string name) =>
            new(id, $"S-{id:0000}", name, null, "Class 8 A", 0, 1, "Mohan Rao", "9876500000", StudentStatus.Active);

        private static ReceiptRow Receipt(string number, ReceiptStatus status) =>
            new(12, number, new DateOnly(2026, 12, 24), "Asha Rao", "Class 8 A", Money.FromRupees(12500), PaymentMode.Cash, status, "Ravi", Money.Zero);
    }
}
