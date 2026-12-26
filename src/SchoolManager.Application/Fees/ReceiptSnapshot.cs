using System.Text.Encodings.Web;
using System.Text.Json;

namespace SchoolManager.Application.Fees;

/// <summary>
/// Everything a receipt prints, as it was when it was saved, so that a reprint always matches (RULE-27).
/// It is kept as text for ever: do not rename a value, and give a new one a default.
/// </summary>
/// <param name="FinancialYear">Printed only when it differs from <paramref name="AcademicYear"/> (RULE-05).</param>
/// <param name="BalancePaise">Balance still due.</param>
/// <param name="Hindi">Whether receipts showed Hindi names when it was saved. Every reprint does the same (DEC-76).</param>
public sealed record ReceiptSnapshot(
    string Number,
    DateOnly Date,
    string AcademicYear,
    string FinancialYear,
    SchoolSnapshot School,
    StudentSnapshot Student,
    IReadOnlyList<ReceiptSnapshotLine> Lines,
    long TotalPaise,
    long BalancePaise,
    PaymentMode PaidBy,
    string? Reference,
    string CollectedBy,
    bool Hindi = false)
{
    // Hindi is kept as it is, not as \u codes.
    internal static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public string Write() => JsonSerializer.Serialize(this, Json);

    public static ReceiptSnapshot Read(string text) => JsonSerializer.Deserialize<ReceiptSnapshot>(text, Json)
        ?? throw new JsonException("The receipt has no print details.");
}

/// <param name="LogoId">The picture in the attachment table.</param>
public sealed record SchoolSnapshot(
    string Name,
    string? NameHindi,
    string Address,
    string? AddressHindi,
    string Phone,
    string? RegistrationNo,
    string? Gstin,
    long? LogoId,
    string SignatureLabel);

/// <param name="Class">With the stream and section. Null if the student was never put in a class.</param>
public sealed record StudentSnapshot(string Name, string? NameHindi, string AdmissionNo, string? Class, string? Parent);

/// <param name="GstPaise">The GST inside the amount.</param>
public sealed record ReceiptSnapshotLine(string Fee, string? FeeHindi, string Period, long AmountPaise, long GstPaise);
