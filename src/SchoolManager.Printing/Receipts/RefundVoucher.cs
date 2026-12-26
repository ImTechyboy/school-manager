using SchoolManager.Application.Fees;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Printing.Receipts;

/// <summary>
/// The words of a refund voucher (RULE-06). It prints on the same papers as a receipt: give it to
/// <see cref="ReceiptA4"/> or <see cref="ReceiptThermal"/>.
/// </summary>
public sealed record RefundVoucher(RefundSnapshot Refund, byte[]? Logo = null, bool Duplicate = false)
    : ReceiptModel(AsReceipt(Refund), Logo, Duplicate)
{
    internal override string Title => "REFUND VOUCHER";

    internal override string Number => $"Voucher no. {Refund.Number}";

    internal override string Years => $"For receipt no. {Refund.ReceiptNumber} of {IndianFormat.Date(Refund.ReceiptDate)}";

    internal override string TotalLabel => "Total paid back";

    internal override string PaidBy => $"Paid back by: {ModeName}";

    // A voucher says nothing about what is still due.
    internal override string? Balance => null;

    internal override IReadOnlyList<string> Notes => [$"Reason: {Refund.Reason}", $"Approved by: {Refund.ApprovedBy}"];

    /// <summary>Whoever gets the money signs here.</summary>
    internal override string CollectedBy => "Received by ______________";

    protected override string FileTitle => $"Refund voucher {Refund.Number}";

    private static ReceiptSnapshot AsReceipt(RefundSnapshot refund)
    {
        ArgumentNullException.ThrowIfNull(refund);

        return new(
            refund.Number, refund.Date, refund.FinancialYear, refund.FinancialYear, refund.School, refund.Student,
            [.. refund.Lines.Select(line => new ReceiptSnapshotLine(
                $"{line.Fee} ({(line.Effect == RefundEffect.DueAgain ? "due again" : "fee cancelled")})",
                line.FeeHindi, line.Period, line.AmountPaise, GstPaise: 0))],
            refund.TotalPaise, BalancePaise: 0, refund.PaidBy, refund.Reference, refund.ApprovedBy, refund.Hindi);
    }
}
