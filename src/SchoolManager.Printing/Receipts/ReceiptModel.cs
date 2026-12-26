using QuestPDF.Drawing.Exceptions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Fees;
using SchoolManager.Domain.Amounts;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.Receipts;

/// <summary>
/// The words of one receipt, in the order both layouts print them (UI_GUIDE.md section 10). They come only
/// from what was saved with the receipt, never from today's student record (RULE-27).
/// </summary>
/// <param name="Logo">The picture that <see cref="SchoolSnapshot.LogoId"/> names, or null.</param>
/// <param name="Duplicate">True for every print after the first.</param>
/// <param name="Practice">True in Practice mode (RULE-43).</param>
/// <param name="Bounced">Its cheque bounced (DEC-76).</param>
public record ReceiptModel(
    ReceiptSnapshot Saved, byte[]? Logo = null, bool Duplicate = false, bool Cancelled = false,
    bool Practice = false, bool Bounced = false)
{
    /// <summary>What the paper is, in large letters. Null for a receipt, which says so in its number.</summary>
    internal virtual string? Title => null;

    /// <summary>The word across a receipt that no longer counts, or null.</summary>
    internal string? Stamp => Cancelled ? "CANCELLED" : Bounced ? "BOUNCED" : null;

    // More lines than this never share a page, even if they would fit.
    internal const int MostLinesInHalfAPage = 12;

    internal string? SchoolHindi => Shown(Saved.School.NameHindi);

    internal string Address => Joined(" • ", Saved.School.Address, With("Phone ", Saved.School.Phone));

    internal string? Registration => With("Registration no. ", Saved.School.RegistrationNo);

    internal string? Gstin => With("GSTIN ", Saved.School.Gstin);

    internal virtual string Number => $"Receipt no. {Saved.Number}";

    internal string Date => $"Date {IndianFormat.Date(Saved.Date)}";

    internal virtual string Years => Saved.AcademicYear == Saved.FinancialYear
        ? $"Academic year {Saved.AcademicYear}"
        : $"Academic year {Saved.AcademicYear}, Financial year {Saved.FinancialYear}";

    internal string Student => Shown(Saved.Student.NameHindi) is { } hindi
        ? $"Student: {hindi} ({Saved.Student.Name})"
        : $"Student: {Saved.Student.Name}";

    // Most classes are saved as "Class 8 A", but the first ones as "Nursery A".
    internal string? Class =>
        Saved.Student.Class?.StartsWith("Class ", StringComparison.OrdinalIgnoreCase) == true
            ? Saved.Student.Class
            : With("Class ", Saved.Student.Class);

    internal string AdmissionNo => $"Admission no. {Saved.Student.AdmissionNo}";

    internal string? Parent => With("Parent: ", Saved.Student.Parent);

    /// <summary>The words that mark a print as something else than a normal first receipt.</summary>
    internal IEnumerable<string> Marks
    {
        get
        {
            if (Duplicate)
            {
                yield return "DUPLICATE";
            }

            if (Practice)
            {
                yield return "PRACTICE";
            }
        }
    }

    internal virtual string TotalLabel => "Total received";

    internal string Total => Rupees(Saved.TotalPaise);

    internal string InWords => AmountInWords.For(new Money(Saved.TotalPaise));

    internal virtual string PaidBy => $"Paid by: {ModeName}";

    protected string ModeName => Saved.PaidBy == PaymentMode.Upi ? "UPI" : Saved.PaidBy.ToString();

    internal string? Reference => With("Reference ", Saved.Reference);

    internal string? ChequeNote => Saved.PaidBy == PaymentMode.Cheque ? "Subject to cheque clearance" : null;

    /// <summary>What is still due after it, or null if the paper does not say.</summary>
    internal virtual string? Balance => Rupees(Saved.BalancePaise);

    /// <summary>More lines above the signature.</summary>
    internal virtual IReadOnlyList<string> Notes => [];

    internal virtual string CollectedBy => $"Collected by: {Saved.CollectedBy}";

    internal string Signature => $"{Saved.School.SignatureLabel} ______________";

    /// <summary>What rounding added to the lines, or took off. Null when it changed nothing (RULE-18).</summary>
    internal string? RoundOff =>
        Saved.TotalPaise - Saved.Lines.Sum(line => line.AmountPaise) is var paise and not 0 ? Rupees(paise) : null;

    /// <summary>The lines under the month or term they are for, in the order they were saved.</summary>
    internal IReadOnlyList<(string Period, IReadOnlyList<(string Fee, string Amount)> Lines)> Periods()
    {
        var periods = new List<(string Period, IReadOnlyList<(string, string)> Lines)>();

        foreach (var line in Saved.Lines)
        {
            // Only neighbours are put together, so the same month of two years is never mixed.
            if (periods.Count == 0 || periods[^1].Period != line.Period)
            {
                periods.Add((line.Period, new List<(string, string)>()));
            }

            ((List<(string, string)>)periods[^1].Lines).Add((Fee(line), Rupees(line.AmountPaise)));
        }

        return periods;
    }

    internal DocumentMetadata Metadata()
    {
        // The receipt's own date, so the same receipt always makes the same file.
        var made = new DateTimeOffset(Saved.Date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        return new() { Title = FileTitle, CreationDate = made, ModifiedDate = made };
    }

    protected virtual string FileTitle => $"Fee receipt {Saved.Number}";

    /// <summary>The logo, ready to draw. A picture that cannot be read never stops a receipt.</summary>
    internal Image? Picture()
    {
        try
        {
            return Logo is null ? null : Image.FromBinaryData(Logo);
        }
        catch (DocumentComposeException)
        {
            return null;
        }
    }

    private string Fee(ReceiptSnapshotLine line)
    {
        var name = Shown(line.FeeHindi) is { } hindi ? $"{hindi} / {line.Fee}" : line.Fee;
        return line.GstPaise > 0 ? $"{name} (includes GST {Rupees(line.GstPaise)})" : name;
    }

    private string? Shown(string? hindi) => Saved.Hindi && !string.IsNullOrWhiteSpace(hindi) ? hindi : null;

    private static string Rupees(long paise) => IndianFormat.Rupees(new Money(paise));

    private static string? With(string label, string? text) => string.IsNullOrWhiteSpace(text) ? null : label + text;

    internal static string Joined(string between, params string?[] parts) =>
        string.Join(between, parts.Where(part => !string.IsNullOrWhiteSpace(part)));
}
