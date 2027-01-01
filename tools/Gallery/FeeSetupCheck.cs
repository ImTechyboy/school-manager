using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI20_FeeSetup;
using SchoolManager.Desktop.Screens.UI42_Settings;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-022: UI-20 inside Settings, on made-up data. It saves 6 pictures.</summary>
internal static class FeeSetupCheck
{
    private const int FeesTab = 4;

    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        problems.AddRange(Looks(themes, folder));
        problems.AddRange(Types(themes));
        problems.AddRange(Amounts(themes));
        problems.AddRange(Rules(themes));
        problems.AddRange(Accountant(themes));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    private static IEnumerable<string> Looks(ThemeService themes, string folder)
    {
        string[] names = ["types", "amounts", "sibling", "fine", "rules"];

        foreach (var (theme, width, height) in new[] { (AppTheme.Light, 1366, 720), (AppTheme.Dark, 1080, 560) })
        {
            var (window, page, view) = Open(themes, new Plans(), width, height);

            // After opening: a new window puts its own user's theme on.
            themes.Apply(theme);

            for (var tab = 0; tab < names.Length; tab++)
            {
                Choose(window, page, view, tab);

                if (theme == AppTheme.Light || tab == 1)
                {
                    GalleryCheck.Save(
                        (FrameworkElement)window.Content, 1, Path.Combine(folder, $"fees-{names[tab]}-{theme}-{width}.png"));
                }

                foreach (var problem in GalleryCheck.Cut(page))
                {
                    yield return $"Fee setup, {names[tab]} {theme} {width}: {problem}";
                }

                if (page.MainButton is not { } save || !GalleryCheck.Elements(window).Contains(save))
                {
                    yield return $"Fee setup, {names[tab]}: Save is not in the window's footer";
                }
            }

            window.Close();
        }

        var box = new CopyBox("Nursery", ["Nursery", "Class 1", "Class 12 Commerce"], 0);
        box.Show();
        box.UpdateLayout();

        foreach (var problem in GalleryCheck.Cut((FrameworkElement)box.Content))
        {
            yield return $"Copy box: {problem}";
        }

        var ticks = GalleryCheck.Elements(box).OfType<CheckBox>().ToList();
        ticks[0].IsChecked = true;
        ShellCheck.Click(ticks[0]);

        if (!box.Chosen.SequenceEqual([1, 2]))
        {
            yield return "Copy box: All classes did not tick the others";
        }

        box.Close();
    }

    private static IEnumerable<string> Types(ThemeService themes)
    {
        var plans = new Plans();
        var (window, page, view) = Open(themes, plans, 1366, 720);
        var form = Choose<FeeTypesForm>(window, page, view, 0);

        // The arrow keeps the keyboard with its line, also when the line has reached the top.
        var up = Labelled<Button>(form, "Move Transport up");
        up.Focus();
        ShellCheck.Click(up);

        if (!form.Order.SequenceEqual(["Transport", "Tuition", "Exam", "Computer"]) || !form.HasUnsavedWork || up.IsEnabled
            || FocusManager.GetFocusedElement(window) != Labelled<Button>(form, "Move Transport down"))
        {
            yield return "The up arrow did not move the fee type, or lost the keyboard";
        }

        // Tab follows the reading order of a line: the arrows first, then Name (BUG-777).
        var tuitionUp = Labelled<Button>(form, "Move Tuition up");
        tuitionUp.Focus();
        tuitionUp.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));

        if (FocusManager.GetFocusedElement(window) != Labelled<Button>(form, "Move Tuition down"))
        {
            yield return "In Fee types Tab does not go from the up arrow to the down arrow of a fee";
        }

        Labelled<Button>(form, "Move Tuition down").MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));

        if (FocusManager.GetFocusedElement(window) is not TextBox { Text: "Tuition" } nextBox || Label(nextBox) != "Name")
        {
            yield return "In Fee types Tab does not go from the down arrow to the Name of the same fee";
        }

        form.Move(3, 1);
        ShellCheck.Click(Named<Button>(form, "AddFeeType"));
        window.UpdateLayout();
        var names = GalleryCheck.Elements(form).OfType<TextBox>().Where(box => Label(box) == "Name").ToList();
        Wait(form.SaveAsync());

        if (form.Problem != "Enter the fee type's name." || FocusManager.GetFocusedElement(window) != names[^1])
        {
            yield return "A fee type without a name was not refused, or its box did not get the cursor";
        }

        names[^1].Text = "Books";
        var percent = GalleryCheck.Elements(form).OfType<TextBox>().Where(box => Label(box) == "GST %").ToList();
        percent[^1].Text = "12,5";
        Wait(form.SaveAsync());

        if (!form.Problem.StartsWith("Books: Enter a percentage", StringComparison.Ordinal)
            || FocusManager.GetFocusedElement(window) != percent[^1])
        {
            yield return "A wrong GST rate was not refused, or its box did not get the cursor";
        }

        percent[^1].Text = "12.5";
        plans.Unbilled = 1240;
        string? asked = null;
        var open = true;
        form.Confirm = question =>
        {
            asked = question;
            open = names[0].IsEnabled;
            return false;
        };
        Wait(form.SaveAsync());

        if (asked != "This changes 1,240 unbilled fees. Billed fees stay the same." || plans.SavedTypes is not null
            || !form.HasUnsavedWork || open || !names[0].IsEnabled)
        {
            yield return $"Saying no to the unbilled fees did not stop the save, or the boxes were on: {asked}";
        }

        form.Confirm = _ => true;
        Wait(form.SaveAsync());

        if (plans.SavedTypes is not { } saved
            || !saved.Select(type => type.Name).SequenceEqual(["Transport", "Computer", "Tuition", "Exam", "Books"])
            || saved[^1] is not { Id: null, GstBasisPoints: 1250 } || form.HasUnsavedWork || form.Message != SettingsSection.Saved)
        {
            yield return "The fee types were not saved in their new order";
        }

        // BUG-110, from a box, and from the line that is new and gets "Used" instead of "Remove".
        foreach (var problem in AutoFillCheck.KeyboardStays(
            window, form, "Fee types",
            () => GalleryCheck.Elements(form).OfType<TextBox>().Where(box => Label(box) == "GST %").ElementAt(2), box => box.Text = "5"))
        {
            yield return problem;
        }

        ShellCheck.Click(Named<Button>(form, "AddFeeType"));
        window.UpdateLayout();

        foreach (var problem in AutoFillCheck.KeyboardStays(
            window, form, "A new fee type",
            () => GalleryCheck.Elements(form).OfType<TextBox>().Last(box => Label(box) == "Name"), box => box.Text = "Sports"))
        {
            yield return problem;
        }

        window.Close();
    }

    private static IEnumerable<string> Amounts(ThemeService themes)
    {
        var plans = new Plans();
        var (window, page, view) = Open(themes, plans, 1366, 720);
        var form = Choose<ClassAmountsForm>(window, page, view, 1);
        MoneyBox Cell(string name) => Labelled<MoneyBox>(form, name);

        // Zero is refused, and the box gets the cursor.
        Cell("Tuition of Class 1").Text = "0";
        Wait(form.SaveAsync());

        if (form.Problem != $"Class 1, Tuition: {SaveFeeAmountsAction.WrongAmount}"
            || FocusManager.GetFocusedElement(window) != Cell("Tuition of Class 1"))
        {
            yield return $"An amount of zero was not refused at its box: {form.Problem}";
        }

        Cell("Tuition of Class 1").Text = "1,500";
        Labelled<TextBox>(form, "Due day of Tuition").Text = "32";
        Wait(form.SaveAsync());

        if (form.Problem != $"Tuition: {SaveFeeAmountsAction.WrongDay}")
        {
            yield return "A due day of 32 was not refused";
        }

        Labelled<TextBox>(form, "Due day of Tuition").Text = "31";
        Labelled<ComboBox>(form, "How often Exam is charged").SelectedIndex = 1;
        Labelled<ComboBox>(form, "Who pays Exam").SelectedIndex = 1;
        Cell("Exam of Class 1").Text = "500";

        // Down goes to the class below.
        Cell("Exam of Nursery").Focus();
        ShellCheck.Press(Cell("Exam of Nursery"), Key.Down);

        if (FocusManager.GetFocusedElement(window) != Cell("Exam of Class 1"))
        {
            yield return "The Down key does not go to the next class";
        }

        form.AskCopy = _ => [2];
        ShellCheck.Click(Labelled<Button>(form, "Copy the amounts of Class 1 to other classes"));
        Wait(form.SaveAsync());
        var monthly = new FeeTiming(FeeFrequency.Monthly, 31);
        var terms = new FeeTiming(FeeFrequency.Term, 10, 2);

        if (plans.SavedAmounts is not { } saved || !saved.Plans.ToHashSet().SetEquals(
            [
                Plan(1, null, 2, monthly, false, 1000), Plan(4, null, 2, monthly, false, 1500), Plan(14, 1, 2, monthly, false, 1500),
                Plan(4, null, 4, terms, true, 500), Plan(14, 1, 4, terms, true, 500),
            ]) || saved.Read.Count != 1 || form.HasUnsavedWork)
        {
            yield return $"The class amounts were not saved as typed and copied: {form.Problem}";
        }

        // BUG-110.
        foreach (var problem in AutoFillCheck.KeyboardStays(
            window, form, "Class amounts", () => Cell("Tuition of Class 1"), box => box.Text = "1,600")
            .Concat(AutoFillCheck.KeyboardStays(
                window, form, "Class amounts, how often",
                () => Labelled<ComboBox>(form, "How often Tuition is charged"), box => box.SelectedIndex = 2)))
        {
            yield return problem;
        }

        // TEST-060 on the screen: last year's amounts come into the boxes, and wait for Save.
        plans.SavedAmounts = null;
        var last = Named<Button>(form, "CopyLastYear");
        last.Focus();
        ShellCheck.Click(last);
        SettingsCheck.Until(() => last.IsEnabled && form.Message.Length > 0);

        if (Cell("Computer of Nursery").Text != "₹250" || plans.SavedAmounts is not null || !form.HasUnsavedWork
            || FocusManager.GetFocusedElement(window) != last)
        {
            yield return "Copy from last year did not fill the boxes, saved by itself, or lost the keyboard";
        }

        // Another tab is not shown without asking.
        var asked = 0;
        view.AskToLeave = () =>
        {
            asked++;
            return false;
        };
        var tabs = Named<SegmentedChoice>(view, "FeeTabs");
        tabs.SelectedIndex = 2;
        ShellCheck.Pump();

        if (asked != 1 || tabs.SelectedIndex != 1 || !page.HasUnsavedInside() || SettingsCheck.Shown<ClassAmountsForm>(view) != form)
        {
            yield return "Unsaved amounts were left without staying after the question";
        }

        Wait(form.SaveAsync());
        window.Close();

        // No sections yet.
        (window, page, view) = Open(themes, new Plans { Empty = true }, 1366, 720);
        form = Choose<ClassAmountsForm>(window, page, view, 1);

        if (!SettingsCheck.Words(form).Contains("No class has a section yet. Add sections under Classes first."))
        {
            yield return "An empty grid does not say what to do";
        }

        window.Close();
    }

    private static IEnumerable<string> Rules(ThemeService themes)
    {
        var plans = new Plans();
        var office = new SectionsCheck.Office();
        var (window, page, view) = Open(themes, plans, 1366, 720, office: office);

        var sibling = Choose<SiblingForm>(window, page, view, 2);
        Named<TextBox>(sibling, "SecondChild").Text = "10";
        Named<TextBox>(sibling, "LaterChildren").Text = "101";
        Wait(sibling.SaveAsync());

        if (plans.SavedDiscount is not null || FocusManager.GetFocusedElement(window) != Named<TextBox>(sibling, "LaterChildren"))
        {
            yield return "A sibling discount above 100% was not refused at its box";
        }

        Named<TextBox>(sibling, "LaterChildren").Text = "12.5";
        Named<ComboBox>(sibling, "OlderChildLeaves").SelectedIndex = 1;
        Wait(sibling.SaveAsync());

        if (plans.SavedDiscount is not { SecondChild: 1000, LaterChildren: 1250, OlderChildLeaves: SiblingLeaves.StopNextMonth })
        {
            yield return "The sibling discount was not saved";
        }

        var fine = Choose<LateFineForm>(window, page, view, 3);
        var amount = Named<MoneyBox>(fine, "FineAmount");
        var before = amount.IsEnabled;
        Named<ComboBox>(fine, "FineType").SelectedIndex = 2;
        Wait(fine.SaveAsync());

        if (before || !amount.IsEnabled || fine.Problem != SaveLateFineAction.NoAmount)
        {
            yield return "A late fine without an amount was not refused, or its boxes were on for No fine";
        }

        amount.Text = "10";
        Named<TextBox>(fine, "GraceDays").Text = "5";
        Named<MoneyBox>(fine, "FineMaximum").Text = "200";
        Wait(fine.SaveAsync());

        if ((office.Values["fees.fine_type"], office.Values["fees.fine_amount_paise"], office.Values["fees.fine_grace_days"],
            office.Values["fees.fine_max_paise"]) != ("DAILY", "1000", "5", "20000") || fine.HasUnsavedWork)
        {
            yield return "The late fine was not saved";
        }

        var rules = Choose<OtherRulesForm>(window, page, view, 4);
        Named<ComboBox>(rules, "MidYearJoiner").SelectedIndex = 1;
        Named<MoneyBox>(rules, "AccountantLimit").Text = "2000.50";
        Wait(rules.SaveAsync());

        if (rules.Problem != IndianFormat.WholeRupeesMessage)
        {
            yield return "An accountant's limit with paise was not refused";
        }

        Named<MoneyBox>(rules, "AccountantLimit").Text = "2000";
        Named<MoneyBox>(rules, "BounceCharge").Text = "250";
        Wait(rules.SaveAsync());

        if ((office.Values["fees.mid_year_joiner"], office.Values["fees.accountant_limit_paise"],
            office.Values["fees.bounce_charge_paise"]) != ("FULL_YEAR", "200000", "25000") || rules.HasUnsavedWork)
        {
            yield return "The other rules were not saved";
        }

        window.Close();
    }

    // DEC-53: the accountant opens Settings, sees only Fees, and can change nothing.
    private static IEnumerable<string> Accountant(ThemeService themes)
    {
        var (window, page, view) = Open(themes, new Plans(), 1080, 560, Role.Accountant);
        var outer = GalleryCheck.Elements(page).OfType<SegmentedChoice>().First();

        if (!outer.Items.Cast<string>().SequenceEqual(["Fees"]))
        {
            yield return "The accountant sees more of Settings than Fees";
        }

        for (var tab = 0; tab < 5; tab++)
        {
            Named<SegmentedChoice>(view, "FeeTabs").SelectedIndex = tab;
            window.UpdateLayout();
            SettingsCheck.Until(() => SettingsCheck.Shown<FeeForm>(view).IsReady);
            window.UpdateLayout();
            var form = SettingsCheck.Shown<FeeForm>(view);
            var on = GalleryCheck.Elements(form).Where(part =>
                part is TextBox or ComboBox or Button or CheckBox && part.IsEnabled).ToList();

            if (page.MainButton is not null || on.Count > 0 || !form.IsReady)
            {
                yield return $"The accountant can change something on tab {tab + 1} of the fee setup: "
                    + string.Join(", ", on.Select(part => $"{part.GetType().Name} {Label(part)}"));
            }

            foreach (var problem in GalleryCheck.Cut(form))
            {
                yield return $"Fee setup for the accountant, tab {tab + 1}: {problem}";
            }
        }

        window.Close();
    }

    private static (ShellWindow Window, SettingsPage Page, FeeSetupView View) Open(
        ThemeService themes, Plans plans, int width, int height, Role role = Role.Principal, SectionsCheck.Office? office = null)
    {
        var (window, page) = SettingsCheck.Open(themes, new SettingsCheck.School(), width, height, role, office, plans);

        if (role == Role.Principal)
        {
            GalleryCheck.Elements(page).OfType<SegmentedChoice>().Single().SelectedIndex = FeesTab;
            window.UpdateLayout();
        }

        return (window, page, SettingsCheck.Shown<FeeSetupView>(page));
    }

    private static void Choose(ShellWindow window, SettingsPage page, FeeSetupView view, int tab)
    {
        Named<SegmentedChoice>(view, "FeeTabs").SelectedIndex = tab;
        window.UpdateLayout();
        SettingsCheck.Until(() => page.MainButton is { IsEnabled: true });
        window.UpdateLayout();
    }

    private static T Choose<T>(ShellWindow window, SettingsPage page, FeeSetupView view, int tab)
        where T : FeeForm
    {
        Choose(window, page, view, tab);
        return SettingsCheck.Shown<T>(view);
    }

    private static bool HasUnsavedInside(this SettingsPage page) => UnsavedWork.In(page);

    private static string Label(DependencyObject part) => System.Windows.Automation.AutomationProperties.GetName(part);

    private static T Labelled<T>(FrameworkElement root, string label)
        where T : FrameworkElement => GalleryCheck.Elements(root).OfType<T>().First(part => Label(part) == label);

    internal static T Named<T>(FrameworkElement root, string name)
        where T : FrameworkElement => GalleryCheck.Elements(root).OfType<T>().First(part => part.Name == name);

    private static void Wait(Task task)
    {
        SettingsCheck.Until(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    private static FeePlan Plan(long classId, long? stream, long type, FeeTiming timing, bool newOnly, long rupees) =>
        new(new FeePlanKey(classId, stream, type), timing, newOnly, Money.FromRupees(rupees));

    /// <summary>A made-up fee setup, kept in memory.</summary>
    internal sealed class Plans : IFeeSetupStore
    {
        private static readonly FeeTiming Tenth = new(FeeFrequency.Monthly, 10);

        private IReadOnlyList<FeeType> _types =
        [
            new(1, "Previous dues", null, FeeKind.PreviousDues, 0, false, true, 1),
            new(2, "Tuition", "शिक्षण शुल्क", FeeKind.Regular, 0, true, true, 1),
            new(3, "Transport", null, FeeKind.Transport, 0, true, true, 1),
            new(4, "Exam", null, FeeKind.Regular, 0, true, true, 1),
            new(5, "Computer", null, FeeKind.Regular, 1800, true, true, 1),
            new(6, "Late fine", null, FeeKind.LateFine, 0, false, true, 1),
            new(7, "Bounce charge", null, FeeKind.BounceCharge, 0, false, true, 1),
        ];

        private IReadOnlyList<FeePlan> _plans = [Plan(1, null, 2, Tenth, false, 1000)];
        private SiblingDiscount _discount = new(0, 0, SiblingLeaves.KeepToYearEnd, new Dictionary<int, long>());

        /// <summary>How many unbilled fees each change is said to affect.</summary>
        public long Unbilled { get; set; }

        public bool Empty { get; set; }

        public IReadOnlyList<FeeType>? SavedTypes { get; private set; }

        public FeeAmountChanges? SavedAmounts { get; set; }

        public SiblingDiscount? SavedDiscount { get; private set; }

        public Result<IReadOnlyList<FeeType>> ReadTypes() => Result.Success(_types);

        public Result<FeeSave> SaveTypes(IReadOnlyList<FeeType> types, long? agreedTo, CurrentUser user) => Save(agreedTo, () =>
        {
            SavedTypes = types;
            _types = [_types[0], .. types.Select((type, i) => type with { Id = type.Id ?? 100 + i }), .. _types.TakeLast(2)];
        });

        public Result<FeeAmounts> ReadAmounts() => Result.Success(new FeeAmounts(
            "2026-27",
            Empty ? [] : [new(1, null, "Nursery"), new(4, null, "Class 1"), new(14, 1, "Class 11 Science")],
            _types.Where(type => type is { Kind: FeeKind.Regular, Used: true }).ToList(),
            _plans));

        public Result<IReadOnlyList<FeePlan>> ReadLastYear() =>
            Result.Success<IReadOnlyList<FeePlan>>([Plan(1, null, 5, Tenth, false, 250)]);

        public Result<FeeSave> SaveAmounts(FeeAmountChanges changes, long? agreedTo, CurrentUser user) => Save(agreedTo, () =>
        {
            SavedAmounts = changes;
            _plans = changes.Plans;
        });

        public Result<SiblingDiscount> ReadSiblingDiscount() => Result.Success(_discount);

        public Result<FeeSave> SaveSiblingDiscount(SiblingDiscount discount, long? agreedTo, CurrentUser user) =>
            Save(agreedTo, () => SavedDiscount = _discount = discount);

        private Result<FeeSave> Save(long? agreedTo, Action save)
        {
            if (Unbilled > 0 && agreedTo != Unbilled)
            {
                return Result.Success(new FeeSave(false, Unbilled));
            }

            save();
            return Result.Success(new FeeSave(true, Unbilled));
        }
    }
}
