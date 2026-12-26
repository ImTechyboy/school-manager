using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI20_FeeSetup;
using SchoolManager.Desktop.Screens.UI21_AutoFill;
using SchoolManager.Desktop.Screens.UI42_Settings;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-029: UI-21 inside Settings, on made-up data. It saves 3 pictures.</summary>
internal static class AutoFillCheck
{
    private const int FeesTab = 4;
    private const int AutoFillTab = 5;

    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        problems.AddRange(Looks(themes, folder));
        problems.AddRange(Principal(themes));
        problems.AddRange(Accountant(themes));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    private static IEnumerable<string> Looks(ThemeService themes, string folder)
    {
        foreach (var (theme, width, height, good) in new[]
        {
            (AppTheme.Light, 1366, 720, true), (AppTheme.Dark, 1080, 560, true), (AppTheme.Light, 1080, 560, false),
        })
        {
            var office = new SectionsCheck.Office();
            office.Values["fees.split_mode"] = "C";
            var (window, page, form) = Open(themes, new Percents(50, 25, 15, null), width, height, office: office);

            // After opening: a new window puts its own user's theme on.
            themes.Apply(theme);
            var others = Named<TextBox>(form, "Others");
            others.Text = good ? "10" : "5";
            window.UpdateLayout();
            ShellCheck.Pump();
            GalleryCheck.Save(
                (FrameworkElement)window.Content, 1,
                Path.Combine(folder, $"auto-fill-{(good ? theme : "wrong")}-{width}.png"));

            foreach (var problem in GalleryCheck.Cut(page))
            {
                yield return $"Auto-fill {theme} {width}: {problem}";
            }

            if (page.MainButton is not { } save || !GalleryCheck.Elements(window).Contains(save))
            {
                yield return "Auto-fill: Save is not in the window's footer";
            }

            // The window asks before it closes over unsaved work.
            others.Text = "10";
            window.Close();
        }
    }

    private static IEnumerable<string> Principal(ThemeService themes)
    {
        var percents = new Percents(null, null, null, null);
        var office = new SectionsCheck.Office();
        var (window, page, form) = Open(themes, percents, 1366, 720, office: office);
        var boxes = Named<WrapPanel>(form, "Percentages");
        var gets = Part<TextBlock>(form, "Gets");
        var amount = Named<MoneyBox>(form, "TryAmount");

        // A new school is on Mode A, with no percentages. That can be saved.
        if (boxes.IsEnabled || !form.SaveButton.IsEnabled || form.HasUnsavedWork
            || gets.Text != "Tuition ₹2,500  |  Transport ₹1,200  |  Exam ₹300  |  Computer ₹0")
        {
            yield return $"Auto-fill does not open on Mode A with its example: {gets.Text}";
        }

        Choose(form, "ModeB");

        if (gets.Text != "Tuition ₹2,128  |  Transport ₹1,021  |  Exam ₹511  |  Computer ₹340" || !form.HasUnsavedWork)
        {
            yield return $"The example of Mode B is wrong: {gets.Text}";
        }

        // TEST-080.
        Choose(form, "ModeC");
        var typed = Boxes(form);
        typed[0].Text = "50";
        typed[1].Text = "25";
        typed[2].Text = "10";
        var wrong = Part<MessageBar>(form, "WrongTotal");

        if (form.SaveButton.IsEnabled || wrong.Text != "The percentages add up to 95%. They must total 100%."
            || Part<TextBlock>(form, "Total").IsVisible)
        {
            yield return $"With 95% Save is on, or the message is wrong: {wrong.Text}";
        }

        Wait(form.SaveAsync());

        if (percents.Saved is not null || office.Values["fees.split_mode"] != "A")
        {
            yield return "95% was saved from the keyboard";
        }

        typed[2].Text = "1.5";

        if (form.SaveButton.IsEnabled || wrong.Text != AutoFill.WrongPercent)
        {
            yield return "A percentage with a point is not refused";
        }

        typed[2].Text = "15";
        window.UpdateLayout();

        if (!form.SaveButton.IsEnabled || wrong.Text.Length > 0 || Part<TextBlock>(form, "Total").Text != "Total 100% ✓"
            || gets.Text != "Tuition ₹2,000  |  Transport ₹1,000  |  Exam ₹600  |  Computer ₹400")
        {
            yield return $"With 100% Save is off, or the example is wrong: {gets.Text}";
        }

        // The example saves nothing, and says so when its student owes less.
        amount.Text = "5000";

        if (gets.Text != "This student owes ₹4,700. Enter that or less.")
        {
            yield return $"Too much in Try it says: {gets.Text}";
        }

        amount.Text = "10.50";

        if (gets.Text != SchoolManager.Domain.Amounts.IndianFormat.WholeRupeesMessage)
        {
            yield return $"Paise in Try it says: {gets.Text}";
        }

        amount.Text = "";
        Wait(form.SaveAsync());

        if (percents.Saved is not [50, 25, 15, null] || office.Values["fees.split_mode"] != "C" || form.HasUnsavedWork
            || form.Message != SettingsSection.Saved || !form.SaveButton.IsEnabled || Boxes(form)[1].Text != "25")
        {
            yield return "Mode C was not saved as typed";
        }

        // Back to Mode A with a wrong box: the box no longer matters.
        Boxes(form)[0].Text = "9";
        Choose(form, "ModeA");

        if (!form.SaveButton.IsEnabled || wrong.Text.Length > 0)
        {
            yield return "In Mode A the percentages still stop Save";
        }

        percents.Saved = null;
        Wait(form.SaveAsync());

        if (office.Values["fees.split_mode"] != "A" || percents.Saved is not null || Boxes(form)[0].Text != "50")
        {
            yield return "Mode A saved the percentages, or did not put the saved ones back";
        }

        // BUG-108: after a save, the keyboard is on the same percentage box.
        Choose(form, "ModeC");
        window.UpdateLayout();
        Named<TextBox>(form, "Others").Text = "15";

        foreach (var problem in KeyboardStays(window, form, "Auto-fill", () => Boxes(form)[1], box => box.Text = "20"))
        {
            yield return problem;
        }

        // TEMPORARY probe for the intermittent check (DEC-89). Taken out again once Windows CI has run it.
        var early = 0;
        var late = 0;
        var first = string.Empty;

        for (var turn = 0; turn < 200; turn++)
        {
            Boxes(form)[1].Focus();
            Wait(form.SaveAsync());
            window.UpdateLayout();
            var before = FocusManager.GetFocusedElement(window);

            if (before != Boxes(form)[1])
            {
                early++;
                first = first.Length > 0 ? first : $"turn {turn}: {before}, window active {window.IsActive}, now on {Keyboard.FocusedElement}";
            }

            ShellCheck.Pump();
            ShellCheck.Pump();
            late += FocusManager.GetFocusedElement(window) != Boxes(form)[1] ? 1 : 0;
        }

        if (early + late > 0)
        {
            yield return $"Probe: keyboard not on the box before settling {early} of 200, after settling {late} of 200. {first}";
        }

        // BUG-106: a percentage above 100 does not matter in Modes A and B, on the screen or in the save.
        foreach (var (name, mode, typo, split) in new[]
        {
            ("Tuition", "ModeA", "500", "Tuition ₹2,500  |  Transport ₹1,200  |  Exam ₹300  |  Computer ₹0"),
            ("Others", "ModeB", "150", "Tuition ₹2,128  |  Transport ₹1,021  |  Exam ₹511  |  Computer ₹340"),
            ("Tuition", "ModeB", "1.5", "Tuition ₹2,128  |  Transport ₹1,021  |  Exam ₹511  |  Computer ₹340"),
        })
        {
            Choose(form, "ModeC");
            var box = name == "Others" ? Named<TextBox>(form, "Others") : Boxes(form)[0];
            var right = box.Text;
            var place = Boxes(form).IndexOf(box);
            amount.Text = "4000";
            box.Text = typo;
            Choose(form, mode);

            if (gets.Text != split || !form.SaveButton.IsEnabled)
            {
                yield return $"{mode} after {typo}% in {name}: {gets.Text}";
            }

            Wait(form.SaveAsync());
            box = place < 0 ? box : Boxes(form)[place];

            if (office.Values["fees.split_mode"] != mode[^1..] || form.Message != SettingsSection.Saved || box.Text != right)
            {
                yield return $"{mode} was not saved after {typo}% in {name}: {form.Message}";
            }
        }

        window.Close();

        // A school with no fee types yet.
        (window, page, form) = Open(themes, new Percents(), 1080, 560);

        if (!Named<TextBlock>(form, "Owes").Text.StartsWith("Add the school's fee types", StringComparison.Ordinal)
            || Named<MoneyBox>(form, "TryAmount").IsEnabled)
        {
            yield return "Without fee types Try it does not say what to do";
        }

        window.Close();
    }

    // The accountant sees the page, may try amounts, and cannot change it.
    private static IEnumerable<string> Accountant(ThemeService themes)
    {
        var office = new SectionsCheck.Office();
        office.Values["fees.split_mode"] = "C";
        var (window, page, form) = Open(themes, new Percents(50, 25, 15, null), 1080, 560, Role.Accountant, office);
        var on = GalleryCheck.Elements(form)
            .Where(part => part is TextBox or RadioButton or Button && part.IsEnabled)
            .OfType<FrameworkElement>()
            .Select(part => part.Name)
            .ToList();

        if (page.MainButton is not null || on is not ["TryAmount"] || Boxes(form)[0].Text != "50")
        {
            yield return "The accountant can change the auto-fill, or does not see it: " + string.Join(", ", on);
        }

        foreach (var problem in GalleryCheck.Cut(form))
        {
            yield return $"Auto-fill for the accountant: {problem}";
        }

        window.Close();
    }

    private static (ShellWindow Window, SettingsPage Page, AutoFillForm Form) Open(
        ThemeService themes, Percents percents, int width, int height, Role role = Role.Principal, SectionsCheck.Office? office = null)
    {
        var (window, page) = SettingsCheck.Open(
            themes, new SettingsCheck.School(), width, height, role, office, percents: percents);

        if (role == Role.Principal)
        {
            GalleryCheck.Elements(page).OfType<SegmentedChoice>().Single().SelectedIndex = FeesTab;
            window.UpdateLayout();
        }

        var view = SettingsCheck.Shown<FeeSetupView>(page);
        Named<SegmentedChoice>(view, "FeeTabs").SelectedIndex = AutoFillTab;
        window.UpdateLayout();
        SettingsCheck.Until(() => SettingsCheck.Shown<AutoFillForm>(view).IsReady);
        window.UpdateLayout();
        return (window, page, SettingsCheck.Shown<AutoFillForm>(view));
    }

    /// <summary>
    /// BUG-108 and BUG-110: Ctrl+S from a box, on a page that puts new boxes on the screen after each
    /// save. The box in the same place has the keyboard then. For every tab that does this.
    /// </summary>
    internal static IEnumerable<string> KeyboardStays<T>(
        Window window, SettingsSection form, string page, Func<T> find, Action<T> change)
        where T : Control
    {
        window.UpdateLayout();
        var before = find();
        before.Focus();
        change(before);
        Wait(form.SaveAsync());
        window.UpdateLayout();
        // Windows moves the keyboard off a switched-off box a little later, by itself. A person sees where it
        // ends up, so the check looks after that has settled, and not while it is still being done.
        ShellCheck.Pump();
        ShellCheck.Pump();

        if (form.Message != SettingsSection.Saved || form.HasUnsavedWork)
        {
            yield return $"{page}: the save before looking at the keyboard failed: {form.Problem}";
        }

        var expected = find();

        if (FocusManager.GetFocusedElement(window) != expected)
        {
            // Without text typed in a box, so that a failed run says where the keyboard was and why.
            var at = FocusManager.GetFocusedElement(window);
            yield return $"{page}: saving from a box lost the keyboard: {at} (name '{(at as FrameworkElement)?.Name}', "
                + $"keyboard on it {at is UIElement { IsKeyboardFocused: true }}, window active {window.IsActive}, "
                + $"expected box in the window {expected.IsVisible && window.IsAncestorOf(expected)}, expected box enabled {expected.IsEnabled}, "
                + $"keyboard in the window {window.IsKeyboardFocusWithin}, now on {Keyboard.FocusedElement})";
        }
    }

    private static void Choose(AutoFillForm form, string mode) => Named<RadioButton>(form, mode).IsChecked = true;

    // Without "Others".
    private static List<TextBox> Boxes(AutoFillForm form) =>
        GalleryCheck.Elements(Named<WrapPanel>(form, "Percentages")).OfType<TextBox>().Where(box => box.Name != "Others").ToList();

    private static T Named<T>(FrameworkElement root, string name)
        where T : FrameworkElement => GalleryCheck.Elements(root).OfType<T>().First(part => part.Name == name);

    // Also finds what is hidden.
    private static T Part<T>(AutoFillForm form, string name)
        where T : FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(form, name);

    private static void Wait(Task task)
    {
        SettingsCheck.Until(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    /// <summary>Made-up fee types with their percentages, kept in memory.</summary>
    internal sealed class Percents(params int?[] percents) : IFeePercents
    {
        private static readonly string[] Names = ["Tuition", "Transport", "Exam", "Computer"];

        private int?[] _now = percents;

        public int?[]? Saved { get; set; }

        public IReadOnlyList<AutoFillType> Read(IUnitOfWork work) =>
            _now.Select((percent, i) => new AutoFillType(i + 1, Names[i], percent, 1)).ToList();

        public Result Save(IUnitOfWork work, IReadOnlyList<AutoFillType> types, CurrentUser user)
        {
            Saved = _now = types.Select(type => type.Percent).ToArray();
            return Result.Success();
        }
    }
}
