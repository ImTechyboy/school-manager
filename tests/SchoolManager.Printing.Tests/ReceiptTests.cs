using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Printing.Common;
using SchoolManager.Printing.Receipts;
using Xunit;

namespace SchoolManager.Printing.Tests;

/// <summary>TASK-031: real receipts, from what was saved with them.</summary>
public sealed class ReceiptTests
{
    private const string LongFee =
        "Annual development, laboratory, library, computer and activity charges for the whole school year, with material for all practical classes";

    private const string LongHindi =
        "श्री कृष्ण चन्द्र प्रताप नारायण सिंह क्षेत्रपाल शेखावत राजपुरोहित विद्यार्थी";

    private static readonly ReceiptSnapshot Plain = new(
        "2026-27/0148", new DateOnly(2026, 12, 24), "2026-27", "2026-27",
        new SchoolSnapshot("Vidya Public School", "विद्या पब्लिक स्कूल", "12 Station Road, Jaipur", null, "0141-000000", "SAMPLE-123", "00AAAAA0000A0Z0", null, "Authorised signature"),
        new StudentSnapshot("Krishna Kshetrapal", "कृष्ण क्षेत्रपाल", "1042", "Class 8 A", "Sunita Kshetrapal"),
        [
            Line("Tuition", "ट्यूशन शुल्क", "December", 2500), Line("Transport", "परिवहन", "December", 1200),
            Line("Exam", "परीक्षा शुल्क", "December", 300),
        ],
        400_000, 80_000, PaymentMode.Cash, null, "Anita");

    private static readonly ReceiptSnapshot Cheque = Plain with { PaidBy = PaymentMode.Cheque, Reference = "004512" };

    private static readonly ReceiptSnapshot Gst = Total(Plain with
    {
        Number = "2027-28/0003",
        Date = new DateOnly(2027, 4, 5),
        FinancialYear = "2027-28",
        PaidBy = PaymentMode.Upi,
        Reference = "SAMPLE-0001",
        Lines =
        [
            Line("Previous dues", null, "Previous dues", 200_000), Line("Tuition", "ट्यूशन शुल्क", "February", 11800, 1800),
            Line("Late fine", null, "Due 10 Feb 2027", 90), Line("Tuition", "ट्यूशन शुल्क", "March", 4510, 688),
        ],
    });

    // Eight receipts, four for each kind of paper (TEST-086).
    public static TheoryData<string> Samples => [.. All.Keys];

    private static readonly Dictionary<string, Func<ReceiptSnapshot, IDocument>> Layouts = new()
    {
        ["a4-plain"] = saved => new ReceiptA4(new(saved)),
        ["a4-hindi-logo"] = saved => new ReceiptA4(new(saved with { Hindi = true }, Logo: Logo(colour: true))),
        ["a4-cheque-duplicate-cancelled"] = saved => new ReceiptA4(new(saved, Duplicate: true, Cancelled: true)),
        ["a4-gst-two-years-practice"] = saved => new ReceiptA4(new(saved, Practice: true)),
        ["80mm-plain"] = saved => new ReceiptThermal(new(saved)),
        ["80mm-hindi-logo"] = saved => new ReceiptThermal(new(saved with { Hindi = true }, Logo: Logo(colour: false))),
        ["80mm-cheque-duplicate-cancelled"] = saved => new ReceiptThermal(new(saved, Duplicate: true, Cancelled: true)),
        ["80mm-gst-two-years-practice"] = saved => new ReceiptThermal(new(saved, Practice: true)),
    };

    private static readonly Dictionary<string, ReceiptSnapshot> All = Layouts.Keys.ToDictionary(
        name => name,
        name => name.Contains("cheque", StringComparison.Ordinal) ? Cheque : name.Contains("gst", StringComparison.Ordinal) ? Gst : Plain);

    // TEST-086
    [Theory]
    [MemberData(nameof(Samples))]
    public void The_receipt_matches_its_approved_picture(string name)
    {
        var different = Different(name, All[name]);

        Assert.True(different <= 20, $"{different} dots differ from Approved/receipt-{name}.png");
    }

    // One digit of the smallest text, in each place where it could be wrong (DEC-22).
    [Theory]
    [MemberData(nameof(Samples))]
    public void The_comparison_notices_one_changed_digit(string name)
    {
        var saved = All[name];
        var lines = saved.Lines.ToArray();
        lines[^1] = lines[^1] with { AmountPaise = lines[^1].AmountPaise + 100 };

        ReceiptSnapshot[] changed =
        [
            saved with { Number = saved.Number[..^1] + "9" },
            saved with { Date = saved.Date.AddDays(1) },
            saved with { BalancePaise = saved.BalancePaise + 1000 },
            saved with { Student = saved.Student with { AdmissionNo = "1043" } },
            saved with { TotalPaise = saved.TotalPaise + 100, Lines = lines },
        ];

        Assert.All(changed, wrong => Assert.True(Different(name, wrong) > 20));
    }

    [Fact]
    public void The_comparison_notices_a_missing_mark()
    {
        const string Name = "cheque-duplicate-cancelled";

        ReceiptModel[] wrong = [new(Cheque, Duplicate: true), new(Cheque, Cancelled: true), new(Cheque with { PaidBy = PaymentMode.Card }, Duplicate: true, Cancelled: true)];

        Assert.All(wrong, receipt =>
        {
            Assert.True(Different("a4-" + Name, Picture(new ReceiptA4(receipt))) > 20);
            Assert.True(Different("80mm-" + Name, Picture(new ReceiptThermal(receipt))) > 20);
        });
    }

    // BUG-181: the layout chosen for this PC, on the printer chosen for it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_receipt_goes_to_the_printer_in_the_chosen_layout_and_a_second_print_says_DUPLICATE(bool duplicate)
    {
        var printing = new Printing();
        var paper = new ReceiptPrinter(printing);
        var logo = Logo(colour: false);

        var a4 = paper.Print(new(Plain, logo, duplicate), ReceiptLayout.A4, "Office");
        var thermal = paper.Print(new(Plain, logo, duplicate), ReceiptLayout.Thermal, "Counter");

        Assert.Equal([new TestPrint(true, "A4 on Office"), new TestPrint(false, "80mm on Counter")], [a4, thermal]);
        Assert.Equal(duplicate, PdfText.Read(Assert.Single(printing.Documents).GeneratePdf()).Contains("DUPLICATE", StringComparison.Ordinal));
        var strip = Assert.Single(printing.Strips).ToPng(203);
        Assert.Equal(new ReceiptThermal(new(Plain, logo, duplicate)).Draw().ToPng(203), strip);
        Assert.NotEqual(new ReceiptThermal(new(Plain, logo, !duplicate)).Draw().ToPng(203), strip);
    }

    // BUG-187 and DEC-76: the status of the receipt reaches the paper in both layouts.
    [Theory]
    [InlineData(ReceiptStatus.Valid, null)]
    [InlineData(ReceiptStatus.Pending, null)]
    [InlineData(ReceiptStatus.Cancelled, "CANCELLED")]
    [InlineData(ReceiptStatus.Bounced, "BOUNCED")]
    public void A_reprint_says_when_the_receipt_no_longer_counts(ReceiptStatus status, string? stamp)
    {
        var printing = new Printing();
        var paper = new ReceiptPrinter(printing);

        paper.Print(new(Cheque, null, Duplicate: true, status), ReceiptLayout.A4, "Office");
        paper.Print(new(Cheque, null, Duplicate: true, status), ReceiptLayout.Thermal, "Counter");

        var a4 = PdfText.Read(Assert.Single(printing.Documents).GeneratePdf());
        Assert.All(new[] { "CANCELLED", "BOUNCED" }, word => Assert.Equal(word == stamp ? 2 : 0, Regex.Count(a4, word)));
        var expected = new ReceiptThermal(new(
            Cheque, Duplicate: true, Cancelled: status == ReceiptStatus.Cancelled, Bounced: status == ReceiptStatus.Bounced));
        Assert.Equal(expected.Draw().ToPng(203), Assert.Single(printing.Strips).ToPng(203));
        Assert.All(new[] { "CANCELLED", "BOUNCED" }, word => Assert.Equal(
            word == stamp, PdfText.Read(expected.GeneratePdf()).Contains(word, StringComparison.Ordinal)));
    }

    private sealed class Printing : IPrinterService
    {
        public List<IDocument> Documents { get; } = [];

        public List<BlackWhite> Strips { get; } = [];

        public IReadOnlyList<string> Printers() => throw new NotSupportedException();

        public PrintResult Print(IDocument document, string printer)
        {
            Documents.Add(document);
            return new(true, $"A4 on {printer}", []);
        }

        public PrintResult PrintStrip(BlackWhite picture, string printer)
        {
            Strips.Add(picture);
            return new(false, $"80mm on {printer}", []);
        }
    }

    // TEST-087
    [Fact]
    public void Both_years_show_only_when_they_differ()
    {
        Assert.All(Texts(new(Gst)), text => Assert.Contains("Academic year 2026-27, Financial year 2027-28", text, StringComparison.Ordinal));
        Assert.All(Texts(new(Plain)), text =>
        {
            Assert.Contains("Academic year 2026-27", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Financial year", text, StringComparison.Ordinal);
        });
    }

    // TEST-088
    [Fact]
    public void The_total_is_also_in_words() =>
        Assert.All(Texts(new(Gst)), text =>
        {
            Assert.Contains("₹2,16,400", text, StringComparison.Ordinal);
            Assert.Contains(Joined("Rupees Two Lakh Sixteen Thousand Four Hundred Only"), Joined(text), StringComparison.Ordinal);
        });

    [Fact]
    public void A_reprint_from_the_saved_text_keeps_the_old_name_and_says_DUPLICATE()
    {
        // The receipt is given only its own saved text, so a new name in the student's record cannot reach it.
        var reprint = Texts(new(ReceiptSnapshot.Read(Plain.Write()), Duplicate: true));

        Assert.All(reprint, text =>
        {
            Assert.Contains("Krishna Kshetrapal", text, StringComparison.Ordinal);
            Assert.Contains("DUPLICATE", text, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData(false, false, false, PaymentMode.Cash)]
    [InlineData(true, false, false, PaymentMode.Cash)]
    [InlineData(false, true, false, PaymentMode.Card)]
    [InlineData(false, false, true, PaymentMode.Upi)]
    [InlineData(true, true, true, PaymentMode.Cheque)]
    public void Each_mark_prints_only_where_it_applies(bool duplicate, bool cancelled, bool practice, PaymentMode paidBy)
    {
        var receipt = new ReceiptModel(Plain with { PaidBy = paidBy }, Duplicate: duplicate, Cancelled: cancelled, Practice: practice);

        Assert.All(Texts(receipt), text =>
        {
            Assert.Equal(duplicate, text.Contains("DUPLICATE", StringComparison.Ordinal));
            Assert.Equal(cancelled, text.Contains("CANCELLED", StringComparison.Ordinal));
            Assert.Equal(practice, text.Contains("PRACTICE", StringComparison.Ordinal));
            Assert.Equal(paidBy == PaymentMode.Cheque, text.Contains("Subject to cheque clearance", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void A_cancelled_receipt_says_so_on_every_page_of_both_copies()
    {
        Assert.Equal(2, Regex.Count(PdfText.Read(new ReceiptA4(new(Cheque, Cancelled: true)).GeneratePdf()), "CANCELLED"));

        var pages = PdfText.Pages(new ReceiptA4(new(Many(70), Cancelled: true)).GeneratePdf());

        Assert.True(pages.Count >= 4);
        Assert.All(pages, page => Assert.Contains("CANCELLED", page, StringComparison.Ordinal));
    }

    // The fullest receipt that UI_GUIDE.md section 10 promises on half a page.
    [Theory]
    [InlineData(12, 1)]
    [InlineData(13, 2)]
    public void Twelve_lines_share_a_page_and_thirteen_do_not(int lines, int pages)
    {
        var receipt = new ReceiptA4(new(Many(lines) with { Hindi = true }, Logo: Logo(colour: true), Duplicate: true, Practice: true));

        Assert.Equal(pages, PdfText.Pages(receipt.GeneratePdf()).Count);
    }

    // TEST-201
    [Fact]
    public void Twelve_lines_with_long_names_give_each_copy_its_own_page()
    {
        var lines = Many(12).Lines.ToArray();
        lines[3] = lines[3] with { Fee = string.Join(" ", LongFee, LongFee, LongFee) };
        lines[7] = lines[7] with { Fee = string.Join(" ", LongFee, LongFee, LongFee) };

        var pages = PdfText.Pages(new ReceiptA4(new(Plain with { Lines = lines })).GeneratePdf());

        Assert.Equal(2, pages.Count);
        Assert.Contains("School copy", pages[0], StringComparison.Ordinal);
        Assert.Contains("Parent copy", pages[1], StringComparison.Ordinal);
        Assert.All(pages, page =>
        {
            AssertEnd(page);
            Assert.DoesNotContain("Page 1", page, StringComparison.Ordinal);
        });
    }

    // TEST-201: every length is tried, so the end comes at each place where a page could break.
    [Fact]
    public void A_copy_longer_than_a_page_repeats_its_heading_and_keeps_its_end_together()
    {
        var longest = 0;

        for (var count = 40; count <= 70; count++)
        {
            var pages = PdfText.Pages(new ReceiptA4(new(Many(count), Duplicate: true)).GeneratePdf());
            Assert.Equal(0, pages.Count % 2);
            var each = pages.Count / 2;
            longest = Math.Max(longest, each);

            for (var at = 0; at < pages.Count; at++)
            {
                Assert.Contains("Vidya Public School", pages[at], StringComparison.Ordinal);
                Assert.Contains("2026-27/0148", pages[at], StringComparison.Ordinal);
                Assert.Contains("DUPLICATE", pages[at], StringComparison.Ordinal);
                Assert.Contains(at < each ? "School copy" : "Parent copy", pages[at], StringComparison.Ordinal);
                Assert.Equal(each > 1, pages[at].Contains($"Page {(at % each) + 1} of {each}", StringComparison.Ordinal));

                if ((at + 1) % each == 0)
                {
                    AssertEnd(pages[at]);
                }
                else
                {
                    Assert.DoesNotContain("Total received", pages[at], StringComparison.Ordinal);
                    Assert.DoesNotContain("Authorised signature", pages[at], StringComparison.Ordinal);
                }
            }

            Assert.All(Enumerable.Range(1, count), line => Assert.Equal(2, Regex.Count(string.Concat(pages), $"Fee {line:000}")));
        }

        Assert.Equal(2, longest);
    }

    [Fact]
    public void A_very_long_Hindi_name_prints_in_full_on_both_papers()
    {
        var student = new StudentSnapshot(LongFee, LongHindi, "1042", "Class 8 A", LongFee);
        var receipt = new ReceiptModel(Plain with { Student = student, Hindi = true });

        Assert.Contains(LongHindi, receipt.Student, StringComparison.Ordinal);
        Assert.All(Texts(receipt), text => Assert.Contains(Joined($"({LongFee})"), Joined(text), StringComparison.Ordinal));
        Assert.Single(PdfText.Pages(new ReceiptA4(receipt).GeneratePdf()));
    }

    // BUG-175
    [Fact]
    public void A_month_and_its_first_fee_stay_together_and_no_fee_is_cut_between_pages()
    {
        // Each name takes several lines. A longer list in front moves the page break to each line of them.
        for (var first = 30; first <= 45; first++)
        {
            var lines = Many(first).Lines.ToList();

            for (var month = 1; month <= 9; month++)
            {
                lines.Add(Line($"Start{month} {LongFee} {LongFee} End{month}", null, $"Month{month}.", 100));
            }

            var pages = PdfText.Pages(new ReceiptA4(new(Total(Plain with { Lines = lines }))).GeneratePdf());
            Assert.True(pages.Count >= 4);

            for (var month = 1; month <= 9; month++)
            {
                Assert.Equal(2, pages.Count(page => page.Contains($"Month{month}.", StringComparison.Ordinal)
                    && page.Contains($"Start{month} ", StringComparison.Ordinal) && page.Contains($"End{month}", StringComparison.Ordinal)));
            }
        }
    }

    // DEC-77
    [Fact]
    public void A_month_that_goes_on_on_the_next_page_is_named_there_again()
    {
        var continued = 0;

        for (var first = 30; first <= 65; first++)
        {
            var lines = Many(first).Lines.ToList();
            lines.AddRange(Enumerable.Range(1, 5).Select(at => Line($"Late{at}.", null, "January", 100)));
            var pages = PdfText.Pages(new ReceiptA4(new(Total(Plain with { Lines = lines }))).GeneratePdf());

            // The second copy starts again with the first fee.
            foreach (var page in pages)
            {
                Assert.Equal(page.Contains("Fee 001", StringComparison.Ordinal), Has("December") && !Has("December (continued)"));
                Assert.Equal(!page.Contains("Fee 001", StringComparison.Ordinal) && Has("Fee 0"), Has("December (continued)"));
                Assert.Equal(Has("Late1."), Has("January") && !Has("January (continued)"));
                Assert.Equal(!Has("Late1.") && Has("Late"), Has("January (continued)"));
                continued += Has("January (continued)") ? 1 : 0;

                bool Has(string text) => page.Contains(text, StringComparison.Ordinal);
            }
        }

        Assert.True(continued > 0);
    }

    // BUG-173
    [Theory]
    [InlineData(4, 3000)]
    [InlineData(3000, 4)]
    public void A_logo_of_any_shape_prints_on_both_papers(int width, int height)
    {
        var receipt = new ReceiptModel(Plain, Logo: Logo(colour: false, width, height));

        Assert.All(Texts(receipt), text => Assert.Contains("Total received", text, StringComparison.Ordinal));
        Assert.True(new ReceiptThermal(receipt).Draw().Height > 0);
    }

    // DEC-76
    [Fact]
    public void Hindi_names_show_only_when_they_were_on_as_the_receipt_was_saved()
    {
        Assert.Equal("Student: Krishna Kshetrapal", new ReceiptModel(Plain).Student);
        Assert.Null(new ReceiptModel(Plain).SchoolHindi);
        Assert.Equal("Tuition", new ReceiptModel(Plain).Periods()[0].Lines[0].Fee);
        Assert.Equal("ट्यूशन शुल्क / Tuition", new ReceiptModel(Plain with { Hindi = true }).Periods()[0].Lines[0].Fee);
        Assert.Equal("विद्या पब्लिक स्कूल", new ReceiptModel(Plain with { Hindi = true }).SchoolHindi);
    }

    [Theory]
    [InlineData("Class 8 A", "Class 8 A")]
    [InlineData("Nursery A", "Class Nursery A")]
    [InlineData(null, null)]
    public void The_word_Class_prints_once(string? saved, string? printed) =>
        Assert.Equal(printed, new ReceiptModel(Plain with { Student = Plain.Student with { Class = saved } }).Class);

    [Fact]
    public void Round_off_is_the_difference_between_the_lines_and_the_total()
    {
        Assert.All(Texts(new(Plain)), text => Assert.DoesNotContain("Round-off", text, StringComparison.Ordinal));

        var up = Plain with { Lines = [.. Plain.Lines, new("Late fine", null, "December", 4950, 0)], TotalPaise = 405_000 };
        Assert.All(Texts(new(up)), text => Assert.Contains("Round-off", text, StringComparison.Ordinal));
        Assert.Equal("₹0.50", new ReceiptModel(up).RoundOff);

        var down = up with { Lines = [.. Plain.Lines, new("Late fine", null, "December", 5025, 0)] };
        Assert.Equal("-₹0.25", new ReceiptModel(down).RoundOff);
    }

    [Fact]
    public void Lines_stay_in_order_and_two_months_with_one_name_are_not_mixed()
    {
        var saved = Plain with { Lines = [Line("Tuition", null, "April", 1), Line("Exam", null, "May", 2), Line("Bus", null, "May", 3), Line("Tuition", null, "April", 4)] };

        Assert.Equal(
            ["April: Tuition ₹1", "May: Exam ₹2, Bus ₹3", "April: Tuition ₹4"],
            new ReceiptModel(saved).Periods().Select(p => $"{p.Period}: {string.Join(", ", p.Lines.Select(l => $"{l.Fee} {l.Amount}"))}"));
    }

    [Fact]
    public void What_the_school_did_not_enter_leaves_no_empty_label()
    {
        var bare = Plain with
        {
            School = new SchoolSnapshot("Vidya Public School", null, "", null, "", null, null, null, "Authorised signature"),
            Student = new StudentSnapshot("Krishna", null, "1042", null, null),
        };

        Assert.All(Texts(new(bare with { Hindi = true })), text =>
            Assert.All(["Phone", "Registration", "GSTIN", "Class", "Parent:", "Reference", "•"], label =>
                Assert.DoesNotContain(label, text, StringComparison.Ordinal)));
    }

    [Fact]
    public void A_logo_that_cannot_be_read_never_stops_a_receipt()
    {
        var broken = new ReceiptModel(Plain, Logo: [1, 2, 3]);

        Assert.True(Different("a4-plain", Picture(new ReceiptA4(broken))) <= 20);
        Assert.True(Different("80mm-plain", Picture(new ReceiptThermal(broken))) <= 20);
    }

    [Fact]
    public void A_colour_logo_is_left_out_on_80mm_paper_and_a_black_one_is_not()
    {
        var none = new ReceiptThermal(new(Plain)).Draw().Height;

        Assert.Equal(none, new ReceiptThermal(new(Plain, Logo: Logo(colour: true))).Draw().Height);
        Assert.True(new ReceiptThermal(new(Plain, Logo: Logo(colour: false))).Draw().Height > none + 80);
    }

    [Fact]
    public void An_80mm_receipt_is_576_dots_wide_and_has_no_grey()
    {
        var picture = Png.Read(Picture(new ReceiptThermal(new(Cheque, Logo: Logo(colour: false), Duplicate: true, Cancelled: true))));

        Assert.Equal(576, picture.Width);
        Assert.All(picture.Dots, dot => Assert.True(dot is 0 or 255));
        Assert.Single(PdfText.Pages(new ReceiptThermal(new(Many(70))).GeneratePdf()));
        Assert.Single(new ReceiptThermal(new(Cheque)).OnA4().GenerateImages());
    }

    // To make new approved pictures, or look at them: set SCHOOLMANAGER_SAVE_RECEIPTS to a folder.
    [Fact]
    public void Save_the_receipts_to_a_chosen_folder()
    {
        var folder = Environment.GetEnvironmentVariable("SCHOOLMANAGER_SAVE_RECEIPTS");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(folder), "No folder was chosen.");
        Directory.CreateDirectory(folder!);

        foreach (var (name, saved) in All)
        {
            File.WriteAllBytes(Path.Combine(folder!, $"receipt-{name}.png"), Picture(Layouts[name](saved)));
        }

        new ReceiptA4(new(Many(60), Cancelled: true)).GeneratePdf(Path.Combine(folder!, "receipt-two-pages.pdf"));
    }

    private static ReceiptSnapshotLine Line(string fee, string? hindi, string period, long rupees, long gst = 0) =>
        new(fee, hindi, period, rupees * 100, gst * 100);

    private static ReceiptSnapshot Total(ReceiptSnapshot saved) => saved with { TotalPaise = saved.Lines.Sum(line => line.AmountPaise) };

    // Fees with short names, all for one month.
    private static ReceiptSnapshot Many(int count) => Total(Plain with
    {
        Lines = [.. Enumerable.Range(1, count).Select(at => Line($"Fee {at:000}", "शुल्क", "December", 100))],
    });

    // The words on both papers.
    private static string[] Texts(ReceiptModel receipt) =>
        [PdfText.Read(new ReceiptA4(receipt).GeneratePdf()), PdfText.Read(new ReceiptThermal(receipt).GeneratePdf())];

    // Where a line wraps, the PDF leaves out the space.
    private static string Joined(string text) => text.Replace(" ", "", StringComparison.Ordinal);

    private static void AssertEnd(string page) =>
        Assert.All(["Total received", "Rupees ", "Paid by: Cash", "Balance still due", "Collected by: Anita", "Authorised signature"], words =>
            Assert.Contains(words, page, StringComparison.Ordinal));

    private static int Different(string name, ReceiptSnapshot saved) => Different(name, Picture(Layouts[name](saved)));

    // Dots that are clearly different. On A4, small edge smoothing differences between PCs are ignored.
    private static int Different(string name, byte[] made)
    {
        var (first, second) = (Png.Read(made), Png.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Approved", $"receipt-{name}.png"))));
        Assert.Equal(second.Width, first.Width);

        if (first.Height != second.Height)
        {
            return int.MaxValue;
        }

        var allowed = name.StartsWith("a4", StringComparison.Ordinal) ? 96 : 0;
        return Enumerable.Range(0, first.Height)
            .Sum(y => Enumerable.Range(0, first.Width).Count(x => Math.Abs(first.Shade(x, y) - second.Shade(x, y)) > allowed));
    }

    private static byte[] Picture(IDocument receipt) => receipt is ReceiptThermal thermal
        ? thermal.Draw().ToPng(SampleReceiptThermal.DotsPerInch)
        : Assert.Single(receipt.GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = 200 }));

    // A round badge, black on white, or in colour.
    internal static byte[] Logo(bool colour, int width = 200, int height = 200)
    {
        using var packed = new MemoryStream();

        using (var rows = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (var y = 0; y < height; y++)
            {
                rows.WriteByte(0); // No filter.

                for (var x = 0; x < width; x++)
                {
                    var far = Math.Sqrt(Math.Pow(x - 99.5, 2) + Math.Pow(y - 99.5, 2));
                    var ink = far is < 99 and > 85 || (Math.Abs(x - 99.5) < 12 && far < 70) || (Math.Abs(y - 99.5) < 12 && far < 70);
                    rows.Write(ink ? colour ? [40, 90, 200] : [0, 0, 0] : [255, 255, 255]);
                }
            }
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 2; // Red, green and blue.
        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);

        foreach (var (type, data) in new[] { ("IHDR", header), ("IDAT", packed.ToArray()), ("IEND", Array.Empty<byte>()) })
        {
            var chunk = new byte[data.Length + 12];
            BinaryPrimitives.WriteInt32BigEndian(chunk, data.Length);
            Encoding.ASCII.GetBytes(type, chunk.AsSpan(4));
            data.CopyTo(chunk, 8);
            BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(data.Length + 8), Crc(chunk.AsSpan(4, data.Length + 4)));
            png.Write(chunk);
        }

        return png.ToArray();
    }

    private static uint Crc(ReadOnlySpan<byte> data)
    {
        var sum = uint.MaxValue;

        foreach (var value in data)
        {
            sum ^= value;

            for (var bit = 0; bit < 8; bit++)
            {
                sum = (sum & 1) != 0 ? 0xEDB88320u ^ (sum >> 1) : sum >> 1;
            }
        }

        return ~sum;
    }
}
