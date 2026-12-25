using System.Globalization;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Desktop.Screens.UI20_FeeSetup;

/// <summary>"Late fine" on UI-20 (RULE-25).</summary>
public sealed class LateFineForm : FeeForm
{
    private readonly IUnitOfWorkFactory _work;
    private readonly ComboBox _type = Choices("No fine", "One fixed amount", "An amount for each day");
    private readonly MoneyBox _amount = new() { Name = "FineAmount" };
    private readonly TextBox _grace = Box(3);
    private readonly MoneyBox _maximum = new() { Name = "FineMaximum" };

    public LateFineForm(IUnitOfWorkFactory work, CurrentUser user)
        : base(user)
    {
        _work = work;
        _type.Name = "FineType";
        _grace.Name = "GraceDays";
        var details = Row(
            Field("Fine", _amount, 160), Field("Days of grace", _grace, 160), Field("Maximum (0 is no maximum)", _maximum, 240));
        details.Name = "FineDetails";
        details.IsEnabled = false;
        _type.SelectionChanged += (_, _) => details.IsEnabled = _type.SelectedIndex != (int)FineType.None;
        Fields.Children.Add(Text("There is one fine for each due date, not one for each fee type. Previous dues and bounce charges never earn a fine."));
        Add(Row(Field("Late fine", _type, 280)));

        // Inside a panel of its own, which stays off for the accountant whatever the choice is.
        var holder = new StackPanel();
        holder.Children.Add(details);
        Add(holder);
    }

    protected override async Task<Result> ReadAsync()
    {
        var read = await new ReadLateFineAction(_work).RunAsync(User);

        if (read.IsSuccess)
        {
            _type.SelectedIndex = (int)read.Value.Type;
            _amount.Amount = read.Value.Amount;
            _grace.Text = read.Value.GraceDays.ToString(CultureInfo.InvariantCulture);
            _maximum.Amount = read.Value.Maximum;
        }

        return read;
    }

    protected override async Task<Result?> WriteAsync()
    {
        var type = (FineType)_type.SelectedIndex;

        // With no fine the three boxes are off, so a wrong one could not be put right.
        if (type == FineType.None)
        {
            var kept = await new ReadLateFineAction(_work).RunAsync(User);
            return kept.IsSuccess
                ? await new SaveLateFineAction(_work).RunAsync(User, kept.Value with { Type = FineType.None })
                : kept;
        }

        if (!Reads(_amount, out Money amount))
        {
            return Refused(_amount, IndianFormat.WholeRupeesMessage);
        }

        if (amount <= Money.Zero)
        {
            return Refused(_amount, SaveLateFineAction.NoAmount);
        }

        if (!Reads(_grace, out int grace))
        {
            return Refused(_grace, "Enter the days of grace as a whole number, like 5.");
        }

        return Reads(_maximum, out Money maximum)
            ? await new SaveLateFineAction(_work).RunAsync(User, new LateFineSettings(type, amount, grace, maximum))
            : Refused(_maximum, IndianFormat.WholeRupeesMessage);
    }

    protected override string Snapshot() => _type.SelectedIndex == (int)FineType.None
        ? "none"
        : $"{_type.SelectedIndex}|{Kept(_amount)}|{_grace.Text.Trim()}|{Kept(_maximum)}";
}
