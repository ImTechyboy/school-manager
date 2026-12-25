using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SchoolManager.Application.Fees;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI14_CollectFee;

/// <summary>
/// The principal's change of one receipt's split (RULE-22): the reason above the footer, and what is
/// still wrong with the amounts typed in the table. The rule itself is checked again by the save.
/// </summary>
public sealed class OverridePanel : DockPanel
{
    public const string NothingChanged = "Change the amounts of the part-paid month, or press Undo change.";

    public OverridePanel(double labelWidth)
    {
        Name = "OverridePanel";
        Height = 40;
        Margin = new Thickness(0, 8, 0, 0);
        Visibility = Visibility.Collapsed;
        var label = FormParts.Text("Reason", "Label");
        label.Width = labelWidth;
        label.VerticalAlignment = VerticalAlignment.Center;
        Reason.Name = "SplitReason";
        AutomationProperties.SetName(Reason, "Reason for changing the split");
        Children.Add(label);
        Children.Add(Reason);
    }

    public TextBox Reason { get; } = FormParts.Box(longest: 200);

    public bool IsOpen => Visibility == Visibility.Visible;

    public void Open() => Visibility = Visibility.Visible;

    public void Close()
    {
        Visibility = Visibility.Collapsed;
        Reason.Text = string.Empty;
    }

    /// <summary>What keeps the amounts from being used, or empty.</summary>
    /// <param name="typed">By charge. Null for a box that cannot be read.</param>
    public static string Problem(PaymentPreview automatic, IReadOnlyDictionary<long, Money?> typed)
    {
        ArgumentNullException.ThrowIfNull(automatic);
        ArgumentNullException.ThrowIfNull(typed);
        var left = Money.Zero;

        foreach (var line in automatic.Lines.Where(line => line.ChargeId is { } charge && typed.ContainsKey(charge)))
        {
            if (typed[line.ChargeId!.Value] is not { } amount)
            {
                return CollectFeeAction.WrongAmount;
            }

            if (amount > line.Owed)
            {
                return $"{line.Fee} cannot get more than the {IndianFormat.Rupees(line.Owed)} it owes.";
            }

            left += line.Amount - amount;
        }

        return left > Money.Zero ? $"{IndianFormat.Rupees(left)} is not given to any fee yet."
            : left < Money.Zero ? $"The fees get {IndianFormat.Rupees(Money.Zero - left)} too much."
            : typed.All(box => box.Value == automatic.Automatic[box.Key]) ? NothingChanged
            : string.Empty;
    }
}
