using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI20_FeeSetup;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Desktop.Screens.UI21_AutoFill;

/// <summary>
/// UI-21: how one payment is split (RULE-22). A tab of the Fees section, beside the fee setup. The
/// accountant can use "Try it", which saves nothing.
/// </summary>
public sealed class AutoFillForm : FeeForm
{
    private readonly IUnitOfWorkFactory _work;
    private readonly IFeePercents _percents;
    private readonly RadioButton[] _modes;
    private readonly WrapPanel _boxes = new() { Name = "Percentages", IsEnabled = false };
    private readonly TextBox _others = Box(3);
    private readonly FieldLabel _othersField;
    private readonly TextBlock _total = Text(string.Empty, "Body");
    private readonly MessageBar _wrongTotal = new() { Name = "WrongTotal", Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    private readonly MoneyBox _amount = new() { Name = "TryAmount" };
    private readonly TextBlock _owes = Text(string.Empty);
    private readonly TextBlock _gets = Text(string.Empty, "Body");
    private IReadOnlyList<(AutoFillType Type, TextBox Box)> _types = [];

    public AutoFillForm(IUnitOfWorkFactory work, IFeePercents percents, CurrentUser user)
        : base(user)
    {
        _work = work;
        _percents = percents;
        _others.Name = "Others";
        _othersField = Field("Others, %", _others, 160);
        _boxes.Children.Add(_othersField);
        _total.Name = "Total";
        _owes.Name = "Owes";
        _gets.Name = "Gets";
        _modes =
        [
            Mode("ModeA", "A. Priority order: fill the first fee type, then the next"),
            Mode("ModeB", "B. Proportional: share by what is owed"),
            Mode("ModeC", "C. School percentages"),
        ];

        var choice = new StackPanel();

        foreach (var mode in _modes)
        {
            choice.Children.Add(mode);
        }

        // The boxes are inside a panel of their own, which stays off for the accountant whatever the mode is.
        var details = new StackPanel { Margin = new Thickness(24, 4, 0, 0) };
        details.Children.Add(_boxes);
        details.Children.Add(Text("A fee type with an empty box shares Others, and so does one added later."));
        details.Children.Add(_total);
        details.Children.Add(_wrongTotal);
        choice.Children.Add(details);

        Fields.Children.Add(Text("How should one payment be split?", "SectionTitle"));
        Fields.Children.Add(Text("This affects new receipts only."));
        Add(choice);
        Fields.Children.Add(Text("Try it", "SectionTitle"));
        Fields.Children.Add(_owes);
        Fields.Children.Add(Row(Field("Amount received", _amount, 200)));
        Fields.Children.Add(_gets);

        _others.TextChanged += (_, _) => Changed();
        _amount.TextChanged += (_, _) => Try();
    }

    protected override bool MaySave => WrongNow() is null;

    protected override async Task<Result> ReadAsync()
    {
        var read = await new ReadAutoFillAction(_work, _percents).RunAsync(User);

        if (read.IsSuccess)
        {
            var saved = read.Value;
            var most = Total(Owed(saved.Types.Count));

            if (saved.Types.Select(type => (type.Id, type.Name)).SequenceEqual(_types.Select(one => (one.Type.Id, one.Type.Name))))
            {
                // The same boxes stay, so that the keyboard can come back to one of them (DEC-52).
                _types = saved.Types.Zip(_types, (type, one) => (type, one.Box)).ToList();

                foreach (var (type, box) in _types)
                {
                    box.Text = Written(type.Percent);
                }
            }
            else
            {
                _boxes.Children.Clear();
                _types = saved.Types.Select(type => (type, PercentBox(type))).ToList();
                _boxes.Children.Add(_othersField);
            }

            _others.Text = Written(saved.OthersPercent);
            _modes[(int)saved.Mode].IsChecked = true;
            _owes.Text = saved.Types.Count == 0
                ? "Add the school's fee types first."
                : "A made-up student owes: " + Listed(Owed(saved.Types.Count));
            _amount.IsEnabled = saved.Types.Count > 0;
            _amount.Amount ??= AutoFillExample.Amount < most ? AutoFillExample.Amount : most;
            Changed();
        }

        return read;
    }

    protected override async Task<Result?> WriteAsync() => Settings() is { } typed
        ? await new SaveAutoFillAction(_work, _percents).RunAsync(User, typed)
        : Result.Failure(new AppError(AppErrorKind.Input, AutoFill.WrongPercent));

    // In Modes A and B the percentages are not saved.
    protected override string Snapshot() => Mode() is var mode && mode != SplitMode.SchoolPercentages
        ? $"{mode}"
        : $"{mode}|{string.Join('|', _types.Select(one => one.Box.Text.Trim()))}|{_others.Text.Trim()}";

    private static IReadOnlyList<Money> Owed(int types) => AutoFillExample.Owed(types);

    private static Money Total(IEnumerable<Money> amounts) => amounts.Aggregate(Money.Zero, (sum, one) => sum + one);

    private static string Written(int? percent) => percent?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    private RadioButton Mode(string name, string words)
    {
        var one = new RadioButton { Name = name, Content = words, GroupName = "SplitMode" };
        one.SetResourceReference(StyleProperty, "Dot");
        one.Checked += (_, _) => Changed();
        return one;
    }

    private SplitMode Mode() => (SplitMode)Math.Max(0, Array.FindIndex(_modes, mode => mode.IsChecked == true));

    private TextBox PercentBox(AutoFillType type)
    {
        var box = Box(3);
        box.Text = Written(type.Percent);
        box.TextChanged += (_, _) => Changed();
        _boxes.Children.Add(Field($"{type.Name}, %", box, 160));
        return box;
    }

    // What is on the screen, or null if a box holds something else than a whole number.
    private AutoFill? Read()
    {
        var types = new List<AutoFillType>();

        foreach (var (type, box) in _types)
        {
            if (!Reads(box, out int percent))
            {
                return null;
            }

            types.Add(type with { Percent = box.Text.Trim().Length == 0 ? null : percent });
        }

        return Reads(_others, out int others) ? new AutoFill(Mode(), others, types) : null;
    }

    // Why Save is off, or null.
    private string? WrongNow() => Mode() != SplitMode.SchoolPercentages
        ? null
        : Read() is { } typed ? typed.Problem : AutoFill.WrongPercent;

    private void Changed()
    {
        var percentages = Mode() == SplitMode.SchoolPercentages;
        _boxes.IsEnabled = percentages;
        _wrongTotal.Text = WrongNow() ?? string.Empty;
        _total.Text = percentages && _wrongTotal.Text.Length == 0 ? "Total 100% ✓" : string.Empty;
        _total.Visibility = _total.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        CheckSave();
        Try();
    }

    private void Try()
    {
        if (_types.Count == 0)
        {
            _gets.Text = string.Empty;
            return;
        }

        if (WrongNow() is not null || Settings() is not { } settings)
        {
            _gets.Text = "Make the percentages total 100% to try it.";
            return;
        }

        // Read without MoneyBox.Check, which rewrites the text while it is typed.
        var most = Total(Owed(_types.Count));
        var amount = Money.Zero;
        _gets.Text = _amount.Text.Trim().Length > 0 && !IndianFormat.TryReadRupees(_amount.Text, out amount)
            ? IndianFormat.WholeRupeesMessage
            : amount > most ? $"This student owes {IndianFormat.Rupees(most)}. Enter that or less."
            : Listed(AutoFillExample.Split(settings, amount));
    }

    // In Modes A and B what is typed in the boxes changes nothing, so a wrong percentage does no harm.
    private AutoFill? Settings() => Mode() == SplitMode.SchoolPercentages
        ? Read()
        : new AutoFill(Mode(), 0, _types.Select(one => one.Type).ToList());

    private string Listed(IReadOnlyList<Money> amounts) =>
        string.Join("  |  ", _types.Zip(amounts, (one, amount) => $"{one.Type.Name} {IndianFormat.Rupees(amount)}"));
}
