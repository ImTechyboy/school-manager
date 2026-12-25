using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Fees;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI14_CollectFee;

/// <summary>What the receipt will say. It is paper, so it is white in both themes, and has its own scroll.</summary>
public sealed class ReceiptPreview : Border
{
    private readonly StackPanel _paper = new();
    private readonly ScrollViewer _scroll;

    public ReceiptPreview()
    {
        Name = "ReceiptPreview";
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        SetResourceReference(BackgroundProperty, "Paper");
        SetResourceReference(BorderBrushProperty, "Line");
        _scroll = new ScrollViewer
        {
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _paper,
        };
        _paper.Margin = new Thickness(16, 12, 16, 12);
        Child = _scroll;
    }

    /// <param name="number">Null before the receipt is saved.</param>
    public void Show(
        string school, string? number, DateOnly on, Payer? payer, IReadOnlyList<PaymentLine> lines, Money total, Money? balance,
        PaymentMode paidBy, string? reference)
    {
        ArgumentNullException.ThrowIfNull(lines);
        _paper.Children.Clear();
        Add(school, "SectionTitle", TextAlignment.Center);
        Add(number is null ? "Receipt preview" : "Fee receipt", "Label", TextAlignment.Center, 8);
        Add($"Receipt no. {number ?? "given when saved"}", "Label");
        Add($"Date {IndianFormat.Date(on)}", "Label");

        if (payer is not null)
        {
            Add($"Student: {payer.Name}", "Label");
            Add(string.Join(", ", new[] { $"Admission no. {payer.AdmissionNo}", payer.Class }.Where(part => part.Length > 0)), "Label");
        }

        Rule();
        string? month = null;

        foreach (var line in lines.Where(line => line.Amount > Money.Zero))
        {
            if (line.Period != month)
            {
                month = line.Period;
                Add(month, "TableHeading");
            }

            Pair(line.Fee, IndianFormat.Rupees(line.Amount), "Label");
        }

        Rule();
        Pair("Total received", IndianFormat.Rupees(total), "SectionTitle");

        if (total > Money.Zero)
        {
            Add($"Paid by: {CollectFeeView.NameOf(paidBy)}", "Label");

            if (!string.IsNullOrWhiteSpace(reference))
            {
                Add($"Reference {reference.Trim()}", "Label");
            }

            if (balance is { } left)
            {
                Pair("Balance still due", IndianFormat.Rupees(left), "Label");
            }
        }
    }

    private void Add(string text, string style, TextAlignment align = TextAlignment.Left, double below = 0)
    {
        var words = Ink(FormParts.Text(text, style, below));
        words.TextAlignment = align;
        _paper.Children.Add(words);
    }

    private void Pair(string left, string right, string style)
    {
        var amount = Ink(FormParts.Text(right, style));
        amount.TextWrapping = TextWrapping.NoWrap;
        amount.VerticalAlignment = VerticalAlignment.Top;
        amount.Margin = new Thickness(12, 0, 0, 0);
        System.Windows.Documents.Typography.SetNumeralAlignment(amount, FontNumeralAlignment.Tabular);
        DockPanel.SetDock(amount, Dock.Right);
        var row = new DockPanel();
        row.Children.Add(amount);
        row.Children.Add(Ink(FormParts.Text(left, style)));
        _paper.Children.Add(row);
    }

    private void Rule()
    {
        var line = new Border { Height = 1, Margin = new Thickness(0, 8, 0, 8) };
        line.SetResourceReference(BackgroundProperty, "PaperText");
        _paper.Children.Add(line);
    }

    private static TextBlock Ink(TextBlock words)
    {
        words.SetResourceReference(TextBlock.ForegroundProperty, "PaperText");
        return words;
    }
}
