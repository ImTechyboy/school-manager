using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI19_Discounts;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-026: the drawer of UI-19 on made-up data. It saves 3 pictures.</summary>
internal static class DiscountCheck
{
    private const int Rupees = 1;
    private const int PreviousDues = 1;

    // The bars above and below a page. The Fees tab fits itself to the rest, as UI-43 does.
    private const double RoomAround = 180;

    private static readonly CurrentUser Accountant = new(4, "Ravi Accountant", Role.Accountant);
    private static readonly Approval Agreed = new(new CurrentUser(2, "Asha Principal", Role.Principal), "Agreed");

    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        problems.AddRange(Looks(themes, folder));
        problems.AddRange(Gives(themes));
        problems.AddRange(Refuses(themes));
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
            var (window, drawer) = Open(themes, new Fees(), width, height);

            // After opening: a new window puts its own user's theme on.
            themes.Apply(theme);

            if (good)
            {
                // ₹1,500 is used, and 20% of three fees of ₹1,000 is ₹600 more.
                Part<TextBox>(drawer, "PercentBox").Text = "20";
                Part<ComboBox>(drawer, "ToBox").SelectedIndex += 2;
                Part<TextBox>(drawer, "Reason").Text = "Father lost his job";
                SettingsCheck.Until(() => Text(drawer, "NewAmount").Length > 0);
            }
            else
            {
                Wait(drawer.SaveAsync());
            }

            window.UpdateLayout();
            ShellCheck.Pump();
            GalleryCheck.Save(
                (FrameworkElement)window.Content, 1,
                Path.Combine(folder, $"discount-{(good ? theme : "wrong")}-{width}.png"));

            foreach (var problem in GalleryCheck.Cut(drawer))
            {
                yield return $"Discount {theme} {width}: {problem}";
            }

            // The fields scroll inside the drawer, so Save stays in view.
            var save = Part<Button>(drawer, "Save");
            var bottom = save.TranslatePoint(new Point(0, save.ActualHeight), (UIElement)window.Content).Y;

            if (!save.IsVisible || bottom > height - 60)
            {
                yield return $"Discount {width}: Save is not in view but at {bottom:0}";
            }

            Close(window, drawer);
        }
    }

    private static IEnumerable<string> Gives(ThemeService themes)
    {
        var fees = new Fees();
        var (window, drawer) = Open(themes, fees, 1366, 720);
        var side = Part<Drawer>(drawer, "Side");
        var given = 0;
        drawer.Given += (_, _) => given++;

        if (FocusManager.GetFocusedElement(window) != Part<ComboBox>(drawer, "TypeBox")
            || Text(drawer, "LimitUsed") != "₹1,500 of ₹2,000 limit used"
            || Part<ComboBox>(drawer, "FromBox").Text != "June 2026" || drawer.HasUnsavedWork)
        {
            yield return $"The discount drawer does not open on this month with the limit: {Text(drawer, "LimitUsed")}";
        }

        Part<TextBox>(drawer, "PercentBox").Text = "20";
        SettingsCheck.Until(() => Text(drawer, "NewAmount").Length > 0);

        if (Text(drawer, "NewAmount") != "New amount: ₹800. It was ₹1,000." || Text(drawer, "Above").Length > 0
            || fees.Saved is not null || !drawer.HasUnsavedWork)
        {
            yield return $"The new amount is wrong: {Text(drawer, "NewAmount")}";
        }

        // In rupees, for three fees, above the limit.
        Part<SegmentedChoice>(drawer, "Unit").SelectedIndex = Rupees;
        Part<MoneyBox>(drawer, "AmountBox").Text = "200";
        Part<ComboBox>(drawer, "ToBox").SelectedIndex += 2;
        Part<TextBox>(drawer, "Reason").Text = "Father lost his job";
        SettingsCheck.Until(() => Text(drawer, "Above").Length > 0);

        if (Part<TextBox>(drawer, "PercentBox").IsVisible
            || Text(drawer, "NewAmount") != "New amount for 3 fees together: ₹2,400. It was ₹3,000."
            || Text(drawer, "Above") != "This discount of ₹600 goes above the limit. The principal has to approve it.")
        {
            yield return $"Above the limit the drawer says: {Text(drawer, "NewAmount")} {Text(drawer, "Above")}";
        }

        // The principal says no: nothing is saved, and what was typed stays.
        var asked = 0;
        Approval? answer = null;
        drawer.AskPrincipal = () =>
        {
            asked++;
            return answer;
        };
        Part<TextBox>(drawer, "Reason").Focus();
        Wait(drawer.SaveAsync());

        if (asked != 1 || fees.Saved is not null || !side.IsOpen || given != 0 || !Part<StackPanel>(drawer, "Fields").IsEnabled
            || FocusManager.GetFocusedElement(window) != Part<TextBox>(drawer, "Reason"))
        {
            yield return "Without the principal's yes the discount is not left as it was";
        }

        answer = Agreed;
        ShellCheck.Click(Part<Button>(drawer, "Save"));
        SettingsCheck.Until(() => !side.IsOpen);

        if (asked != 2 || side.IsOpen || given != 1 || fees.Approved != Agreed || drawer.HasUnsavedWork
            || fees.Saved is not { BasisPoints: null, Reason: "Father lost his job" } saved || saved.Amount != Money.FromRupees(200)
            || saved.From != new DateOnly(2026, 6, 1) || saved.To != new DateOnly(2026, 8, 1))
        {
            yield return "An approved discount is not saved as typed";
        }

        // Previous dues are one amount, so there are no months.
        Wait(drawer.OpenAsync(1));
        Part<ComboBox>(drawer, "TypeBox").SelectedIndex = PreviousDues;
        window.UpdateLayout();

        if (Part<ComboBox>(drawer, "FromBox").IsVisible || Part<TextBox>(drawer, "Reason").Text.Length > 0)
        {
            yield return "Previous dues ask for months, or the drawer opens with the last reason";
        }

        Close(window, drawer);
    }

    private static IEnumerable<string> Refuses(ThemeService themes)
    {
        var fees = new Fees();
        var (window, drawer) = Open(themes, fees, 1366, 720);
        Wait(drawer.SaveAsync());

        if (Field(drawer, "PercentField") != AddDiscountAction.WrongPercent || Field(drawer, "ReasonField") != AddDiscountAction.NoReason
            || FocusManager.GetFocusedElement(window) != Part<TextBox>(drawer, "PercentBox"))
        {
            yield return "An empty discount does not say what is missing, at the first box";
        }

        Part<TextBox>(drawer, "PercentBox").Text = "10";
        Part<TextBox>(drawer, "Reason").Text = "Help";
        Part<ComboBox>(drawer, "ToBox").SelectedIndex--;
        Wait(drawer.SaveAsync());

        if (Field(drawer, "ToField") != AddDiscountAction.WrongMonths || fees.Saved is not null)
        {
            yield return "A last month before the first month is not refused";
        }

        Part<SegmentedChoice>(drawer, "Unit").SelectedIndex = Rupees;
        Part<MoneyBox>(drawer, "AmountBox").Text = "10.50";
        Part<ComboBox>(drawer, "ToBox").SelectedIndex++;
        Wait(drawer.SaveAsync());

        if (Field(drawer, "AmountField") != IndianFormat.WholeRupeesMessage || fees.Saved is not null)
        {
            yield return "An amount with paise is not refused";
        }

        // What the store refuses is said in the drawer.
        fees.Problem = "There is nothing left to take off in these months.";
        Part<MoneyBox>(drawer, "AmountBox").Text = "10";
        Wait(drawer.SaveAsync());

        if (Part<MessageBar>(drawer, "Problem").Text != fees.Problem || !Part<Drawer>(drawer, "Side").IsOpen)
        {
            yield return "A refused discount does not say why";
        }

        Close(window, drawer);
    }

    private static (ShellWindow Window, DiscountDrawer Drawer) Open(ThemeService themes, Fees fees, int width, int height)
    {
        var drawer = new DiscountDrawer(fees, new PrincipalApproval(new Nobody()), Accountant, fees);
        var window = ShellCheck.Open(
            themes, Role.Accountant, width, height,
            pages: at => at == PageId.Settings ? new Grid { Height = height - RoomAround, Children = { drawer } } : null);
        window.Go(PageId.Settings);
        window.UpdateLayout();
        ShellCheck.Pump();
        Wait(drawer.OpenAsync(1));
        window.UpdateLayout();
        ShellCheck.Pump();
        return (window, drawer);
    }

    // Closed without a question, because a window with unsaved work would ask.
    private static void Close(ShellWindow window, DiscountDrawer drawer)
    {
        Part<Drawer>(drawer, "Side").IsOpen = false;
        window.Close();
    }

    private static void Wait(Task work)
    {
        SettingsCheck.Until(() => work.IsCompleted);
        work.GetAwaiter().GetResult();
        ShellCheck.Pump();
    }

    private static T Part<T>(DiscountDrawer drawer, string name) => (T)drawer.FindName(name);

    private static string Text(DiscountDrawer drawer, string name) => Part<TextBlock>(drawer, name).Text;

    private static string Field(DiscountDrawer drawer, string name) => Part<FieldLabel>(drawer, name).ShownError;

    private sealed class Nobody : IPasswordCheck
    {
        public Task<Result<CurrentUser>> CheckAsync(string username, string password, CancellationToken cancel) =>
            throw new NotSupportedException();
    }

    /// <summary>One student with 12 fees of ₹1,000 and old dues. It stands in for the data.</summary>
    private sealed class Fees : IDiscountStore, IClock
    {
        private static readonly LimitUse Limit = new(Money.FromRupees(1500), Money.FromRupees(2000));

        private readonly List<OpenFee> _tuition =
            [.. Enumerable.Range(0, 12).Select(month => new DateOnly(2026, 4, 1).AddMonths(month))
                .Select(month => new OpenFee(month, month.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture), Money.FromRupees(1000)))];

        public DateOnly Today => new(2026, 6, 15);

        public DateTimeOffset UtcNow => new(2026, 6, 15, 6, 0, 0, TimeSpan.Zero);

        public string? Problem { get; set; }

        public NewDiscount? Saved { get; private set; }

        public Approval? Approved { get; private set; }

        public Result<DiscountForm> Read(long studentId) => Result.Success(new DiscountForm(
            "Asha Verma",
            [
                new DiscountFeeType(1, "Tuition", false, _tuition),
                new DiscountFeeType(2, "Previous dues", true, [new OpenFee(new DateOnly(2026, 4, 1), "Previous dues", Money.FromRupees(3000))]),
            ],
            Limit));

        public Result<IReadOnlyList<GivenDiscount>> List(long studentId) => throw new NotSupportedException();

        public Result<DiscountEnd> End(long discountId, bool cancel, string reason, CurrentUser user, bool save) =>
            throw new NotSupportedException();

        public Result<DiscountResult> Give(NewDiscount discount, CurrentUser user, Approval? approval, bool save)
        {
            if (Problem is not null)
            {
                return Result.Failure<DiscountResult>(new AppError(AppErrorKind.Rule, Problem));
            }

            var off = discount.Amount ?? Rounding.Percent(Money.FromRupees(1000), discount.BasisPoints!.Value);
            var lines = _tuition.Where(fee => fee.Month >= discount.From && fee.Month <= discount.To)
                .Select(fee => new DiscountLine(fee.Label, fee.Month, fee.Left, fee.Left - off))
                .ToList();
            var given = lines.Aggregate(Money.Zero, (sum, _) => sum + off);
            var above = approval is null && Limit.Used + given > Limit.Limit;

            if (save && !above)
            {
                (Saved, Approved) = (discount, approval);
            }

            return Result.Success(new DiscountResult(save && !above, above, lines, given, Limit));
        }
    }
}
