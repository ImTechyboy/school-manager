using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Fees;
using SchoolManager.Printing.ReportCards;
using Xunit;

namespace SchoolManager.Printing.Tests;

/// <summary>TASK-065: report cards on A4 (REQ-54, REQ-55).</summary>
public sealed class ReportCardTests
{
    private static readonly SchoolSnapshot School = new(
        "Vidya Public School", "स्कूल", "12 Station Road, Jaipur", null, "0141-000000", "SAMPLE-123", null, null, "Principal");

    private static readonly string[] Exams = ["Unit test 1", "Half-yearly", "Unit test 2", "Final"];

    private static readonly string[] Names =
        ["English", "Hindi", "Maths", "Science", "Social Science", "Sanskrit", "Computer", "Drawing", "Moral Science", "Music", "Dance", "EVS"];

    private static readonly byte[] Picture = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/q842iQAAAABJRU5ErkJggg==");

    private static ReportCardData Card(
        int subjects = 8, ResultStyle style = ResultStyle.Both, bool draft = false, int roll = 1, string? remark = "Asha works hard and is kind to others.",
        bool photo = false, string? name = null) => new(
        School, null, "2026-27", "Class 8 A", style, draft, "Final", Exams, name ?? $"Asha Verma {roll}", "आशा वर्मा", $"10{roll:D2}", roll,
        "Rakesh Verma", "Sunita Verma", photo ? Picture : null,
        [.. Names.Take(subjects).Select((subject, index) => new CardSubject(
            subject,
            [.. Exams.Select((_, exam) => index == 1 && exam == 1 ? new CardCell("Absent", "E")
                : index == 2 && exam == 2 ? new CardCell("Medical", null)
                : new CardCell($"{72 + index} / 100", "B1"))],
            "73.50%", "B1"))],
        "73.50%", "B1", "Pass", draft ? null : "Promoted to the next class",
        [new CardActivity("Art", "A"), new CardActivity("Sports", "B")], remark, "91% (absent 12 of 200 days)");

    // TEST-163: the words of the three styles. The pictures are compared by the Planner's approved set.
    [Theory]
    [InlineData(ResultStyle.Marks, new[] { "Total %", "72 / 100" }, new[] { "B1" })]
    [InlineData(ResultStyle.Grades, new[] { "Grade", "B1" }, new[] { "72 / 100", "Total %" })]
    [InlineData(ResultStyle.Both, new[] { "Total", "72 / 100", "B1" }, new[] { "Total %" })]
    public void A_card_shows_marks_grades_or_both_as_the_class_is_set(ResultStyle style, string[] shown, string[] left)
    {
        var document = new ReportCard([Card(style: style)]);
        var text = PdfText.Read(document.GeneratePdf());
        Save(document, style.ToString().ToLowerInvariant());

        foreach (var word in new[]
        {
            "Vidya Public School", "स्कूल", "12 Station Road, Jaipur", "REPORT CARD", "2026-27", "Final", "Asha Verma 1",
            "Class 8 A", "Roll no.", "Admission no.", "Father's name", "Rakesh Verma", "Mother's name", "Sunita Verma", "Unit test 1", "Half-yearly",
            "Unit test 2", "English", "Absent", "Medical", "Overall:", "Result:", "Pass", "Promoted to the next class", "Activities:", "Art A", "Sports B",
            "Attendance:", "91% (absent 12 of 200 days)", "Remarks", "Asha works hard", "Class teacher", "Parent", "Principal",
        }.Concat(shown))
        {
            Assert.True(Joined(text).Contains(Joined(word), StringComparison.Ordinal), $"The card does not say \"{word}\": {text}");
        }

        foreach (var word in left)
        {
            Assert.DoesNotContain(Joined(word), Joined(text), StringComparison.Ordinal);
        }

        Assert.DoesNotContain("DRAFT", text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unfinalised_card_says_DRAFT_and_has_no_decision()
    {
        var document = new ReportCard([Card(draft: true)]);
        var text = PdfText.Read(document.GeneratePdf());
        Save(document, "draft");

        Assert.Contains("DRAFT", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Promoted", text, StringComparison.Ordinal);
    }

    // The acceptance criterion: one student, 8 subjects and 4 exams, on one page.
    [Fact]
    public void A_student_with_8_subjects_and_4_exams_fits_on_one_page()
    {
        var pages = PdfText.Pages(new ReportCard([Card(subjects: 8, photo: true)]).GeneratePdf());

        Assert.Single(pages);
    }

    // The edge cases: 12 subjects, a 300-letter remark, medical and absent marks, and no photo.
    [Theory]
    [InlineData(ResultStyle.Both, true)]
    [InlineData(ResultStyle.Marks, false)]
    [InlineData(ResultStyle.Grades, true)]
    public void Twelve_subjects_and_a_300_letter_remark_still_fit_on_one_page(ResultStyle style, bool draft)
    {
        var remark = string.Concat(Enumerable.Repeat("Very good work this year. ", 12))[..300];
        var document = new ReportCard([Card(subjects: 12, style: style, draft: draft, remark: remark)]);
        var pages = PdfText.Pages(document.GeneratePdf());
        Save(document, $"twelve-{style.ToString().ToLowerInvariant()}");

        Assert.Single(pages);
        Assert.Contains(Joined(remark[..40]), Joined(pages[0]), StringComparison.Ordinal);
        Assert.Contains("EVS", pages[0], StringComparison.Ordinal);
        Assert.Contains("Absent", pages[0], StringComparison.Ordinal);
        Assert.Contains("Medical", pages[0], StringComparison.Ordinal);

        // Very long names of subjects and of the school, with DRAFT and PRACTICE, still fit on one page (BUG-522).
        var wide = Card(subjects: 12, style: style, draft: true, remark: remark);
        wide = wide with
        {
            School = wide.School with { Name = string.Concat(Enumerable.Repeat("Vidya Public School ", 6)) },
            Subjects = [.. wide.Subjects.Select(subject => subject with { Name = string.Concat(Enumerable.Repeat("Environmental Studies ", 5)) })],
        };
        Assert.Single(PdfText.Pages(new ReportCard([wide], practice: true).GeneratePdf()));
    }

    [Fact]
    public void A_card_with_no_hindi_name_or_photo_or_remark_prints_without_them()
    {
        var plain = Card(photo: false, remark: null) with { NameHindi = null, Father = null, Mother = null, Activities = [] };
        Save(new ReportCard([plain]), "no-photo");
        var open = Card() with { Result = null, OverallPercent = null, OverallGrade = null, Incomplete = true };
        var openText = PdfText.Read(new ReportCard([open]).GeneratePdf());
        Assert.Contains("Not all marks are in yet", openText, StringComparison.Ordinal);
        Assert.DoesNotContain("Result:", openText, StringComparison.Ordinal);
        var long_ = Card(subjects: 8, name: "Venkata Subramaniam Raghunathan Iyer-Krishnamurthy", photo: true) with { NameHindi = "वेंकट सुब्रमण्यम रघुनाथन अय्यर-कृष्णमूर्ति" };
        Save(new ReportCard([long_]), "long-name");
        var text = PdfText.Read(new ReportCard([plain]).GeneratePdf());

        Assert.Contains("Asha Verma 1", text, StringComparison.Ordinal);
        Assert.DoesNotContain("आशा", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Father's name", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Activities:", text, StringComparison.Ordinal);
        Assert.Contains("Photo", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Hindi_names_are_left_out_when_the_school_has_them_switched_off()
    {
        var text = PdfText.Read(new ReportCard([Card() with { Hindi = false }]).GeneratePdf());

        Assert.DoesNotContain("आशा", text, StringComparison.Ordinal);
        Assert.Contains("Asha Verma 1", text, StringComparison.Ordinal);
    }

    // TEST-164: a class of 60 prints 60 pages, in the order given (roll number order).
    [Fact]
    public void A_class_of_60_prints_60_pages_in_roll_number_order()
    {
        var cards = Enumerable.Range(1, 60).Select(roll => Card(subjects: 8, roll: roll, name: $"Pupil R{roll:D2}")).ToList();
        var pages = PdfText.Pages(new ReportCard(cards).GeneratePdf());

        Assert.Equal(60, pages.Count);

        for (var i = 0; i < 60; i++)
        {
            Assert.Contains($"Pupil R{i + 1:D2}", pages[i], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_practice_print_says_so()
    {
        var text = PdfText.Read(new ReportCard([Card()], practice: true).GeneratePdf());

        Assert.Contains("PRACTICE", text, StringComparison.Ordinal);
    }

    private static void Save(ReportCard document, string name)
    {
        if (Environment.GetEnvironmentVariable("SCHOOLMANAGER_SAVE_RECEIPTS") is { Length: > 0 } folder)
        {
            File.WriteAllBytes(
                Path.Combine(folder, $"reportcard-{name}-a4.png"),
                document.GenerateImages(new() { ImageFormat = ImageFormat.Png, RasterDpi = 100 }).First());
        }
    }

    private static string Joined(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
}
