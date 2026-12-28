using System.Globalization;
using System.Text.Json;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Application.Students;

/// <summary>Turns the history rows of a student into plain words. A value it does not know is left out.</summary>
public static class StudentHistoryText
{
    private const string Nothing = "empty";

    private static readonly Dictionary<string, string> Labels = new()
    {
        ["name"] = "Name",
        ["nameHindi"] = "Name in Hindi",
        ["dateOfBirth"] = "Date of birth",
        ["gender"] = "Gender",
        ["admissionDate"] = "Admission date",
        ["admissionNo"] = "Admission number",
        ["category"] = "Category",
        ["bloodGroup"] = "Blood group",
        ["srnApaarId"] = "SRN or APAAR ID",
        ["address"] = "Address",
        ["previousSchool"] = "Previous school",
        ["house"] = "House",
        ["idCardAddress"] = "ID card address",
        ["idCardAddressCheck"] = "ID card address to be checked",
        ["idCardAddressByHand"] = "ID card address typed by hand",
        ["relation"] = "Relation",
        ["phone"] = "Phone",
        ["email"] = "Email",
        ["occupation"] = "Occupation",
        ["mainContact"] = "Main contact",
        ["siblings"] = "Brothers and sisters",
        ["title"] = "Document",
        ["joinedOn"] = "Joined the class",
        ["leftOn"] = "Left on",
        ["backOn"] = "Back on",
        ["rollNo"] = "Roll number",
        ["classSectionId"] = "Class",
        ["feeTypeId"] = "Fee",
        ["fees"] = "Number of fees",
        ["totalPaise"] = "Total",
        ["percentBp"] = "Percentage",
        ["amountPaise"] = "Amount",
        ["fromDate"] = "From",
        ["toDate"] = "To",
        ["givenPaise"] = "Taken off",
        ["approvalReason"] = "Why it was approved",
        ["owesBeforePaise"] = "Owed before",
        ["owesAfterPaise"] = "Owed after",
        ["firstDue"] = "First due date",
        ["lastDue"] = "Last due date",
    };

    /// <summary>What was done, in a few words.</summary>
    public static string What(string action, string entity, string? newJson) => (entity, action) switch
    {
        ("student", "ADD") => "Student admitted",
        ("student", "LEFT") => "Marked as left",
        ("student", "BACK") => "Taken back",
        ("student", "LINK") => "Linked to brothers and sisters",
        ("student", "UNLINK") => "Brother or sister removed",
        ("student", _) when Has(newJson, "familyId") => "Linked to brothers and sisters",
        ("student", _) when Has(newJson, "photoId") => "Details or photo changed",
        ("student", _) => "Details changed",
        ("guardian", "ADD") => "Parent added",
        ("guardian", _) => "Parent's details changed",
        ("enrolment", "ADD") => "Put in a class",
        ("enrolment", _) when Has(newJson, "classSectionId") => "Class or section changed",
        ("enrolment", _) => "Joining day changed",
        ("student_subject", _) => "Optional subjects changed",
        ("student_document", _) => "Document added",
        ("fee_opt_out", "ADD") => "Opted out of a fee",
        ("fee_opt_out", _) => "Opt-out undone",
        ("concession", "ADD") => "Discount given",
        ("concession", "CANCEL") => "Discount cancelled",
        ("concession", _) => "Discount ended",
        ("charge", "ADD") => "Fees made",
        ("charge", "CANCEL") => "Fees cancelled",
        ("charge", "RESTORE") => "Fees put back",
        ("charge", _) => "Fee changed",
        _ => "Changed",
    };

    /// <param name="nameOf">Gives the name of a class section or fee type for its number.</param>
    public static IReadOnlyList<string> Details(string? oldJson, string? newJson, Func<string, long, string?> nameOf)
    {
        ArgumentNullException.ThrowIfNull(nameOf);
        var before = Read(oldJson);
        var after = Read(newJson);
        var lines = new List<string>();

        foreach (var key in before.Keys.Union(after.Keys).Where(Labels.ContainsKey))
        {
            var was = before.TryGetValue(key, out var old) ? Show(key, old, nameOf) : null;
            var now = after.TryGetValue(key, out var next) ? Show(key, next, nameOf) : null;

            if (before.Count > 0 && after.Count > 0)
            {
                lines.Add($"{Labels[key]}: {was ?? Nothing} → {now ?? Nothing}");
            }
            else if ((now ?? was) is { } only)
            {
                lines.Add($"{Labels[key]}: {only}");
            }
        }

        return lines;
    }

    private static bool Has(string? json, string name) => Read(json).ContainsKey(name);

    private static Dictionary<string, JsonElement> Read(string? json) => json is null
        ? []
        : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json) ?? [];

    private static string? Show(string key, JsonElement value, Func<string, long, string?> nameOf) => value.ValueKind switch
    {
        JsonValueKind.True => "Yes",
        JsonValueKind.False => "No",
        JsonValueKind.Number when key.EndsWith("Paise", StringComparison.Ordinal) =>
            IndianFormat.Rupees(new Money(value.GetInt64())),
        JsonValueKind.Number when key == "percentBp" => $"{PercentText.Write(value.GetInt32())}%",
        JsonValueKind.Number when key.EndsWith("Id", StringComparison.Ordinal) => nameOf(key, value.GetInt64()),
        JsonValueKind.Number => IndianFormat.Count(value.GetInt64()),
        JsonValueKind.String => Show(key, value.GetString()!),
        _ => null,
    };

    private static string? Show(string key, string text) =>
        key is "gender" or "relation" && text.Length > 0 ? text[0] + text[1..].ToLowerInvariant()
        : DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? IndianFormat.Date(day)
        : text.Length == 0 ? null
        : text;
}
