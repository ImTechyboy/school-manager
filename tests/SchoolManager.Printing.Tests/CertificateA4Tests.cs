using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Certificates;
using SchoolManager.Application.Common;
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
    [InlineData(CertificateKind.Bonafide, "BONAFIDE CERTIFICATE", "BON/0003", new[] { "is a bonafide student of this school", "Krishna Kshetrapal", "child of Rakesh Kshetrapal and Sunita Kshetrapal", "studies in Class 8 A", "This certificate is given for: Bank account opening", "Seal" })]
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

    // The longest address, reason and conduct that can be typed, with a logo, Hindi names, DUPLICATE and PRACTICE (BUG-325).
    private static readonly byte[] Logo = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/q842iQAAAABJRU5ErkJggg==");

    [Theory]
    [InlineData(CertificateKind.Transfer, false)]
    [InlineData(CertificateKind.Bonafide, false)]
    [InlineData(CertificateKind.Character, false)]
    [InlineData(CertificateKind.Character, true)]
    public void The_longest_texts_with_everything_on_the_page_stay_on_one_page(CertificateKind kind, bool active)
    {
        var address = string.Concat(Enumerable.Repeat("१२, गांधी नगर, मालवीय नगर के पास, जयपुर, राजस्थान ", 5)).Trim();
        var saved = Saved(kind, "TC/0001") with
        {
            Student = Student with { Address = address },
            Reason = string.Concat(Enumerable.Repeat("0123456789 reason ", 12))[..200],
            Conduct = string.Concat(Enumerable.Repeat("0123456789 conduct ", 12))[..200],
            Hindi = true,
            DuesPaise = 230000,
            Active = active,
        };
        var pdf = new CertificateA4(saved, Logo, duplicate: true, practice: true).GeneratePdf();

        Assert.Single(PdfText.Pages(pdf));

        // Every ready design holds the same longest case on one page (DEC-121).
        foreach (var design in new[] { CertificateDesign.Classic, CertificateDesign.Modern })
        {
            Assert.Single(PdfText.Pages(new CertificateA4(saved with { Design = design }, Logo, duplicate: true, practice: true).GeneratePdf()));
        }

        if (kind == CertificateKind.Character)
        {
            var text = Joined(PdfText.Read(pdf));
            Assert.Contains(Joined(active ? "has studied in this school since" : "studied in this school from"), text, StringComparison.Ordinal);
        }
    }

    // TEST-169 (TASK-081): the ready designs change the look and never the details.
    [Theory]
    [InlineData(CertificateKind.Transfer)]
    [InlineData(CertificateKind.Bonafide)]
    [InlineData(CertificateKind.Character)]
    public void The_ready_designs_say_the_same_and_look_different(CertificateKind kind)
    {
        var standard = Saved(kind, "TC/0007");
        var words = PdfText.Read(new CertificateA4(standard).GeneratePdf());
        var pictures = new CertificatePictures();

        // Only when a person asks for the pictures, to be looked at and approved.
        if (Environment.GetEnvironmentVariable("SCHOOLMANAGER_SAVE_RECEIPTS") is { Length: > 0 } folder)
        {
            foreach (var design in new[] { CertificateDesign.Standard, CertificateDesign.Classic, CertificateDesign.Modern })
            {
                File.WriteAllBytes(
                    Path.Combine(folder, $"certificate-{kind.ToString().ToLowerInvariant()}-{design.ToString().ToLowerInvariant()}-a4.png"),
                    new CertificateA4(standard with { Design = design }, Logo, false, false)
                        .GenerateImages(new() { ImageFormat = ImageFormat.Png, RasterDpi = 100 }).Single());
            }
        }

        foreach (var design in new[] { CertificateDesign.Classic, CertificateDesign.Modern })
        {
            var other = standard with { Design = design };

            Assert.Equal(words, PdfText.Read(new CertificateA4(other).GeneratePdf()));
            Assert.NotEqual(
                pictures.Picture(new CertificatePrint(standard, null, false), 50), pictures.Picture(new CertificatePrint(other, null, false), 50));
        }

        // The look is saved with the certificate, and an older one without it reads as the standard design.
        Assert.Equal(CertificateDesign.Modern, CertificateSnapshot.Read((standard with { Design = CertificateDesign.Modern }).Write()).Design);
        Assert.Equal(CertificateDesign.Standard, CertificateSnapshot.Read(standard.Write().Replace(",\"Design\":\"Standard\"", string.Empty, StringComparison.Ordinal)).Design);
    }

    // A made-up A4 portrait page of the school's own, with a band of colour where its name would be.
    private static byte[] SampleLetterhead()
    {
        PrintFonts.Register();

        return SampleDocument();
    }

    private static byte[] SampleDocument() => Document.Create(document => document.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(0);
        page.Content().Column(column =>
        {
            column.Item().Height(30, Unit.Millimetre).Background(Colors.Blue.Medium);
            column.Item().ExtendVertical();
        });
    })).GenerateImages(new() { ImageFormat = ImageFormat.Png, RasterDpi = 60 }).First();

    private static CertificateSnapshot OnLetterhead(CertificateSnapshot saved, int top, int bottom) =>
        saved with { Design = CertificateDesign.Letterhead, Letterhead = new LetterheadInfo(5, "sha", top, bottom) };

    // TEST-168 and TEST-169 (TASK-081, DEC-121): a letterhead prints the same details between the header and footer spaces.
    [Theory]
    [InlineData(CertificateKind.Transfer)]
    [InlineData(CertificateKind.Bonafide)]
    [InlineData(CertificateKind.Character)]
    public void A_letterhead_keeps_the_details_between_its_spaces_and_the_same_words(CertificateKind kind)
    {
        var picture = SampleLetterhead();
        var standard = Saved(kind, "TC/0007");
        var saved = OnLetterhead(standard, 40, 25);
        var pdf = new CertificateA4(saved, Logo, false, false, picture).GeneratePdf();
        var text = PdfText.Read(pdf);
        var plain = PdfText.Read(new CertificateA4(standard).GeneratePdf());

        Assert.Single(PdfText.Pages(pdf));

        // The letterhead has the school's name already, so the page does not print it again. The rest is the same.
        Assert.DoesNotContain("Vidya Public School", text, StringComparison.Ordinal);
        Assert.Contains("Krishna Kshetrapal", text, StringComparison.Ordinal);
        Assert.Equal(plain.Contains("Seal", StringComparison.Ordinal), text.Contains("Seal", StringComparison.Ordinal));
        Assert.True(CertificateA4.Fits(saved));
        Assert.Equal(12, CertificateA4.SizeFor(saved));

        // The picture is printed on the page: it differs from the same page without it.
        Assert.NotEqual(
            new CertificatePictures().Picture(new CertificatePrint(saved, null, false, picture), 40),
            new CertificatePictures().Picture(new CertificatePrint(saved, null, false, null), 40));

        // Both spaces 0 mm: the whole page is used. Both 100 mm: not even the longest details fit, so issuing is refused.
        Assert.True(CertificateA4.Fits(OnLetterhead(standard, 0, 0)));
        // The short certificates may still fit in the 97 mm left. The Transfer Certificate, with its table, does not.
        Assert.Equal(kind != CertificateKind.Transfer, CertificateA4.Fits(OnLetterhead(standard, 100, 100)));
        Assert.True(CertificateA4.Fits(standard));
    }

    // BUG-435: nothing of the certificate is printed in the header space or the footer space (DEC-121), for any pair of spaces.
    [Theory]
    [InlineData(40, 25)]
    [InlineData(0, 0)]
    [InlineData(80, 10)]
    [InlineData(10, 90)]
    public void Nothing_is_printed_in_the_header_space_or_the_footer_space(int top, int bottom)
    {
        var saved = OnLetterhead(Saved(CertificateKind.Character, "CHR/0001"), top, bottom);
        const int Dpi = 100;
        var page = Png.Read(new CertificateA4(saved, null, false, false, null).GenerateImages(new() { ImageFormat = ImageFormat.Png, RasterDpi = Dpi }).Single());

        // Millimetres to dots, with 1 mm to spare for the edge of a letter.
        var headerRows = (int)((top - 1) * Dpi / 25.4);
        var footerRows = (int)((bottom - 1) * Dpi / 25.4);

        bool Inked(int row) => Enumerable.Range(0, page.Width).Any(x => page.Shade(x, row) < 200);

        Assert.DoesNotContain(Enumerable.Range(0, Math.Max(0, headerRows)), Inked);
        Assert.DoesNotContain(Enumerable.Range(page.Height - Math.Max(0, footerRows), Math.Max(0, footerRows)), Inked);

        // And the page is not empty: the details are there between the spaces.
        Assert.Contains(Enumerable.Range(0, page.Height), Inked);
    }

    [Fact]
    public void A_letterhead_shrinks_the_text_a_step_at_a_time_to_ten_points_and_then_refuses()
    {
        var longest = Saved(CertificateKind.Transfer, "TC/0001") with
        {
            Student = Student with { Address = string.Concat(Enumerable.Repeat("१२, गांधी नगर, मालवीय नगर के पास, जयपुर, राजस्थान ", 5)).Trim() },
            Reason = string.Concat(Enumerable.Repeat("0123456789 reason ", 12))[..200],
            Conduct = string.Concat(Enumerable.Repeat("0123456789 conduct ", 12))[..200],
            Hindi = true,
            DuesPaise = 230000,
        };
        var sizes = Enumerable.Range(0, 101).Where(top => top % 5 == 0).Select(top => CertificateA4.SizeFor(OnLetterhead(longest, top, 25))).ToList();

        // The text only gets smaller as the space grows, never below 10 pt, and a very large space refuses.
        Assert.Equal(sizes.OrderByDescending(size => size), sizes);
        Assert.All(sizes, size => Assert.InRange(size, 10, 12));
        Assert.Contains(sizes, size => size < 12);
        Assert.False(CertificateA4.Fits(OnLetterhead(longest, 100, 100)));

        // A very long name still keeps the test page on one page when it fits, with the picture.
        var name = longest with { Student = longest.Student with { Name = string.Concat(Enumerable.Repeat("Krishna ", 12)).Trim() } };
        var saved = OnLetterhead(name, 40, 25);

        if (CertificateA4.Fits(saved))
        {
            Assert.Single(PdfText.Pages(new CertificateA4(saved, null, false, false, SampleLetterhead()).GeneratePdf()));
        }

        // The look saved with a certificate comes back the same, so a duplicate prints on the picture it was issued on.
        Assert.Equal(saved.Letterhead, CertificateSnapshot.Read(saved.Write()).Letterhead);
    }

    [Fact]
    public void A_guardian_is_never_called_a_parent()
    {
        var text = PdfText.Read(new CertificateA4(Saved(CertificateKind.Bonafide, "BON/0001") with
        {
            Student = Student with { Father = null, Mother = null, Parent = "Uncle Suresh" },
        }).GeneratePdf());
        var both = PdfText.Read(new CertificateA4(Saved(CertificateKind.Bonafide, "BON/0001") with
        {
            Student = Student with { Parent = "Uncle Suresh" },
        }).GeneratePdf());

        Assert.Contains(Joined("under the care of Uncle Suresh"), Joined(text), StringComparison.Ordinal);
        Assert.DoesNotContain("child of", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Suresh", both, StringComparison.Ordinal);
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
