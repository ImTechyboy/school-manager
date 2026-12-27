using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Certificates;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Printing.Certificates;
using SchoolManager.Printing.Common;
using Xunit;

namespace SchoolManager.Printing.Tests;

/// <summary>TASK-067: the three certificates on A4 (REQ-57, RULE-37).</summary>
public sealed class CertificateA4Tests
{
    private static readonly SchoolSnapshot School = new(
        "Vidya Public School", "विद्या पब्लिक स्कूल", "12 Station Road, Jaipur", null, "0141-000000", "SAMPLE-123", null, null, "Principal");

    private static readonly CertificatePerson Student = new(
        "Krishna Kshetrapal", "कृष्ण क्षेत्रपाल", "1042", "Class 8 A", "Sunita Kshetrapal",
        new DateOnly(2013, 5, 1), new DateOnly(2019, 4, 1), "12, Gandhi Nagar, Jaipur", "Rakesh Kshetrapal", "Sunita Kshetrapal");

    private static CertificateSnapshot Saved(CertificateKind kind, string number) => new(
        number, kind, new DateOnly(2027, 1, 5), School, Student,
        kind == CertificateKind.Transfer ? new DateOnly(2027, 1, 4) : null,
        kind switch { CertificateKind.Transfer => "Moved to Delhi", CertificateKind.Bonafide => "Bank account opening", _ => null },
        kind == CertificateKind.Bonafide ? null : "Very good", DuesPaise: 0);

    // TEST-169: the words of each certificate. The pictures are compared by the Planner's approved set.
    [Theory]
    [InlineData(CertificateKind.Transfer, "TRANSFER CERTIFICATE", "TC/0007", new[] { "Name of the student", "Krishna Kshetrapal", "Admission no.", "1042", "Father's name", "Rakesh Kshetrapal", "Mother's name", "Sunita Kshetrapal", "1 May 2013", "First May Two Thousand Thirteen", "1 Apr 2019", "Class at leaving", "Class 8 A", "4 Jan 2027", "Dues", "Paid", "Qualified for promotion to class:", "Seal", "Reason for leaving", "Moved to Delhi", "Conduct", "Very good" })]
    [InlineData(CertificateKind.Bonafide, "BONAFIDE CERTIFICATE", "BON/0003", new[] { "is a bonafide student of this school", "Krishna Kshetrapal", "child of Sunita Kshetrapal", "studies in Class 8 A", "This certificate is given for: Bank account opening", "Seal" })]
    [InlineData(CertificateKind.Character, "CHARACTER CERTIFICATE", "CHR/0002", new[] { "This is to certify that", "was last in Class 8 A", "conduct and character of the student were very good.", "Seal" })]
    public void Each_certificate_says_what_was_saved(CertificateKind kind, string title, string number, string[] words)
    {
        var text = PdfText.Read(new CertificateA4(Saved(kind, number)).GeneratePdf());
        Save(new CertificateA4(Saved(kind, number)), kind.ToString().ToLowerInvariant());

        foreach (var word in new[] { "Vidya Public School", "12 Station Road, Jaipur", "Phone 0141-000000", "Registration no. SAMPLE-123", title, $"Certificate no. {number}", "Date 5 Jan 2027", "Principal" }.Concat(words))
        {
            Assert.Contains(Joined(word), Joined(text), StringComparison.Ordinal);
        }

        Assert.DoesNotContain("DUPLICATE", text, StringComparison.Ordinal);
        Assert.DoesNotContain("PRACTICE", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_duplicate_and_a_practice_print_say_so_and_the_rest_is_the_same()
    {
        var saved = CertificateSnapshot.Read(Saved(CertificateKind.Transfer, "TC/0001").Write());
        var first = PdfText.Read(new CertificateA4(saved).GeneratePdf());
        var again = PdfText.Read(new CertificateA4(saved, duplicate: true, practice: true).GeneratePdf());

        Assert.Equal(first, again.Replace("DUPLICATE", "", StringComparison.Ordinal).Replace("PRACTICE", "", StringComparison.Ordinal));
        Assert.Contains("DUPLICATE", again, StringComparison.Ordinal);
        Assert.Contains("PRACTICE", again, StringComparison.Ordinal);
    }

    [Fact]
    public void A_transfer_certificate_says_not_paid_and_skips_a_parent_that_is_missing()
    {
        var text = PdfText.Read(new CertificateA4(Saved(CertificateKind.Transfer, "TC/0001") with
        {
            DuesPaise = 230000,
            Student = Student with { Mother = null },
        }).GeneratePdf());

        Assert.Contains(Joined("Dues Not paid"), Joined(text), StringComparison.Ordinal);
        Assert.Contains("Father's name", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Mother's name", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Guardian's name", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2013, 5, 1, "First May Two Thousand Thirteen")]
    [InlineData(1999, 12, 31, "Thirty-first December One Thousand Nine Hundred Ninety Nine")]
    [InlineData(2010, 2, 22, "Twenty-second February Two Thousand Ten")]
    public void A_date_is_written_in_words(int year, int month, int day, string words) =>
        Assert.Equal(words, DateWords.For(new DateOnly(year, month, day)));

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void It_goes_to_the_chosen_printer_with_its_marks(bool duplicate, bool practice)
    {
        var printing = new Printing();

        var sent = new CertificatePrinter(printing, practice).Print(new(Saved(CertificateKind.Bonafide, "BON/0001"), null, duplicate), "Office");

        Assert.True(sent.Printed);
        var text = PdfText.Read(Assert.Single(printing.Documents).GeneratePdf());
        Assert.Equal((duplicate, practice), (text.Contains("DUPLICATE", StringComparison.Ordinal), text.Contains("PRACTICE", StringComparison.Ordinal)));
        Assert.Equal(["Office"], printing.Printers);
    }

    [Fact]
    public void Hindi_names_print_only_when_the_school_chose_them()
    {
        Assert.DoesNotContain("कृष्ण", PdfText.Read(new CertificateA4(Saved(CertificateKind.Transfer, "TC/0001")).GeneratePdf()), StringComparison.Ordinal);
        Assert.Contains("कृष्ण", PdfText.Read(new CertificateA4(Saved(CertificateKind.Transfer, "TC/0001") with { Hindi = true }).GeneratePdf()), StringComparison.Ordinal);
    }

    // The longest address that can be typed and a long reason still fit on one page.
    [Theory]
    [InlineData(CertificateKind.Transfer)]
    [InlineData(CertificateKind.Bonafide)]
    [InlineData(CertificateKind.Character)]
    public void A_long_hindi_address_and_reason_stay_on_one_page(CertificateKind kind)
    {
        var address = string.Concat(Enumerable.Repeat("१२, गांधी नगर, मालवीय नगर के पास, जयपुर, राजस्थान ", 5)).Trim();
        var saved = Saved(kind, "TC/0001") with
        {
            Student = Student with { Address = address },
            Reason = string.Concat(Enumerable.Repeat("0123456789 reason ", 11)),
        };

        Assert.Single(PdfText.Pages(new CertificateA4(saved).GeneratePdf()));
    }

    // As in ReceiptTests: only when a person asks for the pictures, to be looked at and approved (TEST-169).
    private static void Save(CertificateA4 document, string name)
    {
        if (Environment.GetEnvironmentVariable("SCHOOLMANAGER_SAVE_RECEIPTS") is { Length: > 0 } folder)
        {
            File.WriteAllBytes(
                Path.Combine(folder, $"certificate-{name}-a4.png"),
                document.GenerateImages(new() { ImageFormat = ImageFormat.Png, RasterDpi = 100 }).Single());
        }
    }

    private static string Joined(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private sealed class Printing : IPrinterService
    {
        public List<IDocument> Documents { get; } = [];

        public List<string> Printers { get; } = [];

        IReadOnlyList<string> IPrinterService.Printers() => throw new NotSupportedException();

        public PrintResult Print(IDocument document, string printer)
        {
            Documents.Add(document);
            Printers.Add(printer);
            return new(true, "Sent", []);
        }

        public PrintResult PrintStrip(BlackWhite picture, string printer) => throw new NotSupportedException();
    }
}
