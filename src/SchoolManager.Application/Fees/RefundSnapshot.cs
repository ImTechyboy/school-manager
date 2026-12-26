using System.Text.Json;

namespace SchoolManager.Application.Fees;

/// <summary>What happens to a fee whose money is given back (RULE-06).</summary>
public enum RefundEffect
{
    /// <summary>The student no longer owes it.</summary>
    FeeCancelled,

    /// <summary>The student has to pay it again.</summary>
    DueAgain,
}

/// <summary>
/// Everything a refund voucher prints, as it was when it was saved. It is kept as text for ever: do not
/// rename a value, and give a new one a default.
/// </summary>
/// <param name="ReceiptNumber">The receipt whose money it gives back.</param>
/// <param name="Hindi">Whether receipts showed Hindi names when it was saved.</param>
public sealed record RefundSnapshot(
    string Number,
    DateOnly Date,
    string FinancialYear,
    string ReceiptNumber,
    DateOnly ReceiptDate,
    SchoolSnapshot School,
    StudentSnapshot Student,
    IReadOnlyList<RefundSnapshotLine> Lines,
    long TotalPaise,
    PaymentMode PaidBy,
    string? Reference,
    string Reason,
    string ApprovedBy,
    bool Hindi = false)
{
    public string Write() => JsonSerializer.Serialize(this, ReceiptSnapshot.Json);

    public static RefundSnapshot Read(string text) => JsonSerializer.Deserialize<RefundSnapshot>(text, ReceiptSnapshot.Json)
        ?? throw new JsonException("The refund has no print details.");
}

public sealed record RefundSnapshotLine(string Fee, string? FeeHindi, string Period, long AmountPaise, RefundEffect Effect);
