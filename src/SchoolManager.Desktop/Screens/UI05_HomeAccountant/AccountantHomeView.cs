using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI14_CollectFee;
using SchoolManager.Desktop.Screens.UI16_Receipts;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI05_HomeAccountant;

/// <summary>UI-05.</summary>
public sealed class AccountantHomeView : HomeView
{
    public const string NoReceipts = "No receipts today.";

    private readonly Func<Task<Result<MoneyHome>>> _read;

    public AccountantHomeView(string name, IClock clock, Func<Task<Result<MoneyHome>>> read)
        : base(name, clock)
    {
        _read = read;
        AddButton("Collect fee", HomeAsk.CollectFee, isMain: true);
        AddButton("Unpaid fees", HomeAsk.UnpaidFees);
        AddButton("Add expense", HomeAsk.AddExpense);
        AddButton("Count cash", HomeAsk.CountCash);
    }

    protected override async Task<string?> ShowNumbersAsync(Panel into)
    {
        ArgumentNullException.ThrowIfNull(into);
        var read = await _read();

        if (!read.IsSuccess)
        {
            return read.Error!.Message;
        }

        var home = read.Value;
        var numbers = new WrapPanel();
        numbers.Children.Add(Number("Collected today", IndianFormat.Rupees(home.Collected), HomeAsk.CollectedToday));
        numbers.Children.Add(Number("Cash in hand", IndianFormat.Rupees(home.CashInHand), HomeAsk.CashInHand));
        numbers.Children.Add(Number(
            "Cheques waiting", $"{IndianFormat.Count(home.ChequesWaiting)} ({IndianFormat.Rupees(home.ChequesValue)})",
            HomeAsk.ChequesWaiting));
        numbers.Children.Add(Number("Unpaid now", IndianFormat.Rupees(home.Unpaid), HomeAsk.UnpaidFees));
        into.Children.Add(numbers);
        var uncounted = home.CashDays.Where(flag => flag.Gap is null).ToList();

        if (uncounted.Count > 0)
        {
            var lines = new StackPanel();
            AddCashDays(lines, uncounted, NotCounted);
            var card = FormParts.Card("Cash not counted", lines);
            card.Margin = new Thickness(0, 0, 0, 12);
            into.Children.Add(card);
        }

        var list = new StackPanel();

        if (home.Receipts.Count == 0)
        {
            list.Children.Add(FormParts.Text(NoReceipts, below: 8));
        }
        else
        {
            // The room is short in a half-width window: Paid by, Time, No. and Class go first (DEC-155).
            list.Children.Add(Spare(Wrapping(Table(
                ["No.", "Time", "Student", "Class", "Amount", "Paid by", "Status"],
                home.Receipts.Take(10).Select(row => (IReadOnlyList<string>)
                [
                    row.Number, TimeOfDay(row.MadeAt), row.Student, row.Class, IndianFormat.Rupees(row.Total), CollectFeeView.NameOf(row.PaidBy),
                    ReceiptWords.Of(row.Status),
                ]),
                4), 2, 3), 5, 1, 0, 3));
        }

        var all = FormParts.Button("See all", "SecondButton", () => Ask(HomeAsk.Receipts));
        all.Name = "HomeReceipts";
        all.HorizontalAlignment = HorizontalAlignment.Left;
        list.Children.Add(all);
        into.Children.Add(FormParts.Card("Today's receipts", list));
        return null;
    }

    // In this PC's time. It is saved in UTC.
    private static string TimeOfDay(DateTimeOffset? at) =>
        at is { } made ? IndianFormat.Time(TimeOnly.FromDateTime(made.LocalDateTime)) : string.Empty;
}
