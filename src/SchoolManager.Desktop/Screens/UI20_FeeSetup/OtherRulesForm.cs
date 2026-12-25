using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI20_FeeSetup;

/// <summary>"Other rules" on UI-20 (DEC-53).</summary>
public sealed class OtherRulesForm : FeeForm
{
    private readonly IUnitOfWorkFactory _work;
    private readonly ComboBox _joiner = Choices("Fees from the joining month", "Fees for the full year");
    private readonly MoneyBox _limit = new() { Name = "AccountantLimit" };
    private readonly MoneyBox _bounce = new() { Name = "BounceCharge" };

    public OtherRulesForm(IUnitOfWorkFactory work, CurrentUser user)
        : base(user)
    {
        _work = work;
        _joiner.Name = "MidYearJoiner";
        Add(Row(Field("A student who joins mid-year pays", _joiner, 300)));
        Add(Row(Field("Accountant's limit", _limit, 200)));
        Add(Text("Discounts and removed fines an accountant may give one student in one school year. Above it, the principal approves."));
        Add(Row(Field("Bounce charge", _bounce, 200)));
        Add(Text("Added as a new fee when a cheque bounces. 0 means no charge."));
    }

    protected override async Task<Result> ReadAsync()
    {
        var read = await new ReadOtherFeeRulesAction(_work).RunAsync(User);

        if (read.IsSuccess)
        {
            _joiner.SelectedIndex = (int)read.Value.MidYearJoiner;
            _limit.Amount = read.Value.AccountantLimit;
            _bounce.Amount = read.Value.BounceCharge;
        }

        return read;
    }

    protected override async Task<Result?> WriteAsync()
    {
        if (!Reads(_limit, out Money limit))
        {
            return Refused(_limit, IndianFormat.WholeRupeesMessage);
        }

        return Reads(_bounce, out Money bounce)
            ? await new SaveOtherFeeRulesAction(_work).RunAsync(
                User, new OtherFeeRules((MidYearJoiner)_joiner.SelectedIndex, limit, bounce))
            : Refused(_bounce, IndianFormat.WholeRupeesMessage);
    }

    protected override string Snapshot() => $"{_joiner.SelectedIndex}|{Kept(_limit)}|{Kept(_bounce)}";
}
