using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using SchoolManager.Application.Fees;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI16_Receipts;

/// <summary>What the drawers of a receipt and of a cheque have in common.</summary>
internal static class DrawerParts
{
    /// <summary>A new column that starts with a part, taken from the column it was in.</summary>
    public static StackPanel Holding(UIElement first)
    {
        ((Panel?)LogicalTreeHelper.GetParent(first))?.Children.Remove(first);
        var page = new StackPanel();
        page.Children.Add(first);
        return page;
    }

    /// <summary>The buttons at the bottom, taken from the row they were in.</summary>
    public static StackPanel Buttons(params Button[] buttons)
    {
        foreach (var button in buttons)
        {
            ((Panel?)button.Parent)?.Children.Remove(button);
        }

        return FormParts.Row(buttons);
    }

    /// <summary>Words, with an amount of money at the right.</summary>
    public static DockPanel Pair(string left, Money right, string style)
    {
        var amount = FormParts.Text(IndianFormat.Rupees(right), style);
        amount.TextWrapping = TextWrapping.NoWrap;
        amount.VerticalAlignment = VerticalAlignment.Top;
        amount.Margin = new Thickness(12, 0, 0, 0);
        Typography.SetNumeralAlignment(amount, FontNumeralAlignment.Tabular);
        DockPanel.SetDock(amount, Dock.Right);
        var row = new DockPanel();
        row.Children.Add(amount);
        row.Children.Add(FormParts.Text(left, style));
        return row;
    }

    public static void History(Panel into, IEnumerable<ReceiptEvent> steps)
    {
        foreach (var step in steps)
        {
            into.Children.Add(FormParts.Text($"{step.What} by {step.By}"));
            into.Children.Add(FormParts.Text(
                string.Join(". ", new[] { FormParts.Moment(step.At), step.Reason }.Where(part => !string.IsNullOrEmpty(part))), "Label", 8));
        }
    }
}
