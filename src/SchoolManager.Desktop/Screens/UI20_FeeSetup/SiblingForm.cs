using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Desktop.Screens.UI20_FeeSetup;

/// <summary>"Sibling discount" on UI-20 (RULE-02).</summary>
public sealed class SiblingForm : FeeForm
{
    private readonly IFeeSetupStore _store;
    private readonly TextBox _second = Box(6);
    private readonly TextBox _later = Box(6);
    private readonly ComboBox _leaves = Choices("Keep the discount until the year ends", "Stop it from the next month");
    private SiblingDiscount? _read;

    public SiblingForm(IFeeSetupStore store, CurrentUser user)
        : base(user)
    {
        _store = store;
        _second.Name = "SecondChild";
        _later.Name = "LaterChildren";
        _leaves.Name = "OlderChildLeaves";
        Fields.Children.Add(Text(
            "The oldest child pays the full fee. The discount is taken from the fee types that have it ticked under Fee types."));
        Add(Row(Field("2nd child, %", _second, 200), Field("3rd child and later, %", _later, 200)));
        Add(Row(Field("When the older child leaves", _leaves, 380)));
    }

    protected override async Task<Result> ReadAsync()
    {
        var read = await new ReadSiblingDiscountAction(_store).RunAsync(User);

        if (read.IsSuccess)
        {
            _read = read.Value;
            _second.Text = PercentText.Write(_read.SecondChild);
            _later.Text = PercentText.Write(_read.LaterChildren);
            _leaves.SelectedIndex = (int)_read.OlderChildLeaves;
        }

        return read;
    }

    protected override async Task<Result?> WriteAsync()
    {
        if (!PercentText.TryRead(_second.Text, out var second))
        {
            return Refused(_second, $"2nd child: {SaveFeeTypesAction.WrongPercent}");
        }

        if (!PercentText.TryRead(_later.Text, out var later))
        {
            return Refused(_later, $"3rd child and later: {SaveFeeTypesAction.WrongPercent}");
        }

        var discount = _read! with
        {
            SecondChild = second,
            LaterChildren = later,
            OlderChildLeaves = (SiblingLeaves)_leaves.SelectedIndex,
        };
        return await AskAndSaveAsync(agreed => new SaveSiblingDiscountAction(_store).RunAsync(User, discount, agreed));
    }

    protected override string Snapshot() => $"{Kept(_second)}|{Kept(_later)}|{_leaves.SelectedIndex}";
}
