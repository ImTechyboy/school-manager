using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Exams;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-171: the class result sheet and the subject averages hold the numbers of the report cards (TASK-069).</summary>
public sealed class ExamReportsTests : IDisposable
{
    private const string By = "'2026-04-01T09:00:00Z', 1";
    private const long Section = 51;

    private static readonly CurrentUser Principal = new(1, "Principal", Role.Principal);

    private readonly TestPc _pc = new("Sunrise School");
    private readonly LoginSchool.Hands _clock = new();
    private readonly MarksStore _marks;
    private readonly ExamReportsAction _reports;
    private readonly ReadReportCardsAction _cards;
    private readonly long _half;
    private readonly long _final;

    public ExamReportsTests()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 1, start_date = '2026-04-01', end_date = '2027-03-31';");
        var level = _pc.Read<long>("SELECT min(id) FROM class_level;");
        _pc.Execute($"""
            INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (2, 'adm', 'Admin', 'ADMIN', 'x', {By});
            INSERT INTO class_section (id, academic_year_id, class_level_id, name, created_at, created_by) VALUES ({Section}, 1, {level}, 'R', {By});
            INSERT INTO subject (id, name, kind, created_at, created_by) VALUES (801, 'Maths', 'MAIN', {By}), (802, 'Sanskrit', 'MAIN', {By});
            INSERT INTO class_subject (id, academic_year_id, class_level_id, subject_id, is_optional, created_at, created_by)
            VALUES (801, 1, {level}, 801, 0, {By}), (802, 1, {level}, 802, 1, {By});
            INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, status, created_at, created_by)
            VALUES (911, 'R911', 'Asha', 'asha', '2015-01-01', 'FEMALE', '2026-04-01', 'ACTIVE', {By}),
                   (912, 'R912', 'Bina', 'bina', '2015-01-01', 'FEMALE', '2026-04-01', 'ACTIVE', {By}),
                   (913, 'R913', 'Chitra', 'chitra', '2015-01-01', 'FEMALE', '2026-04-01', 'ACTIVE', {By});
            INSERT INTO enrolment (id, student_id, academic_year_id, class_section_id, roll_no, joined_on, created_at, created_by)
            VALUES (911, 911, 1, {Section}, 1, '2026-04-01', {By}), (912, 912, 1, {Section}, 2, '2026-04-01', {By}), (913, 913, 1, {Section}, 3, '2026-04-01', {By});
            INSERT INTO student_subject (enrolment_id, class_subject_id, created_at, created_by) VALUES (911, 802, {By});
            """);
        var exams = new ExamStore(_pc.Database, _clock);
        var (first, second) = (Add(exams, "Half-yearly"), Add(exams, "Final"));
        Assert.True(new SaveExamClassAction(exams).RunAsync(Principal, new SaveExamClass(first, level, null, 40, 0, Papers())).Result.IsSuccess);
        Assert.True(new SaveExamClassAction(exams).RunAsync(Principal, new SaveExamClass(second, level, null, 60, 0, Papers())).Result.IsSuccess);
        (_half, _final) = (first, second);
        _marks = new MarksStore(_pc.Database, _clock);
        var cardStore = new ReportCardStore(_pc.Database, _clock);
        _cards = new ReadReportCardsAction(cardStore, new ResultsStore(_pc.Database, _clock), new AttendanceStore(_pc.Database, _clock));
        _reports = new ExamReportsAction(new ReportRepository(_pc.Database, _clock), _cards, new ReadReportCardClassesAction(cardStore), new ResultsStore(_pc.Database, _clock));
    }

    public void Dispose() => _pc.Dispose();

    private static ExamSubjectRow[] Papers() => [new(801, "", 10000, 3300, null), new(802, "", 10000, 3300, null)];

    private static long Add(ExamStore exams, string name)
    {
        Assert.True(new AddExamAction(exams).RunAsync(Principal, name).Result.IsSuccess);

        return exams.Read().Value.Exams.Single(one => one.Name == name).Id;
    }

    private async Task Enter(long exam, string subject, long enrolment, MarkEntry entry)
    {
        var paper = (await new ReadMarkChoicesAction(_marks).RunAsync(Principal)).Value.Exams.Single(one => one.ExamId == exam)
            .Sections.Single(one => one.SectionId == Section).Papers.Single(one => one.Subject == subject).ExamSubjectId;
        Assert.True((await new SaveMarkAction(_marks).RunAsync(Principal, paper, Section, enrolment, 0, entry)).IsSuccess);
    }

    // Asha 60 then 70 (66%), and Sanskrit 80 and 90 (86%). Bina is medical in the first exam and 70 in the final (70%). Chitra is medical in both.
    private async Task EnterAll()
    {
        await Enter(_half, "Maths", 911, new(MarkStatus.Scored, 6000));
        await Enter(_final, "Maths", 911, new(MarkStatus.Scored, 7000));
        await Enter(_half, "Maths", 912, new(MarkStatus.Medical, null));
        await Enter(_final, "Maths", 912, new(MarkStatus.Scored, 7000));
        await Enter(_half, "Maths", 913, new(MarkStatus.Medical, null));
        await Enter(_final, "Maths", 913, new(MarkStatus.Medical, null));
        await Enter(_half, "Sanskrit", 911, new(MarkStatus.Scored, 8000));
        await Enter(_final, "Sanskrit", 911, new(MarkStatus.Scored, 9000));
    }

    private ReportRequest Ask(ReportKind kind, long? exam = null) =>
        new(kind, new(new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 1)), null, Section, ExamId: exam ?? ExamReportsAction.WholeYear);

    // The averages of a class that shows marks and grades have the grade of the percentage beside it; these checks look at the percentages.
    private static object?[] Plain(IReadOnlyList<object?> cells) =>
        [.. cells.Select(cell => cell is string text && text.Contains('%', StringComparison.Ordinal) ? text.Split(' ')[0] : cell)];

    private async Task<IReadOnlyList<ReportCardData>> Cards() => (await _cards.RunAsync(Principal, Section, _final)).Value;

    [Fact]
    public async Task The_class_result_sheet_holds_the_numbers_of_the_report_cards_in_roll_order_without_ranks()
    {
        await EnterAll();
        var cards = await Cards();
        var made = await _reports.RunAsync(Principal, Ask(ReportKind.ClassResults));

        Assert.True(made.IsSuccess, made.Error?.Message);
        var table = made.Value;
        Assert.Equal("Class result sheet", table.Title);
        Assert.Equal(["Roll no.", "Student", "Maths", "Sanskrit", "Percent", "Grade", "Result"], table.Columns.Select(column => column.Heading));
        Assert.Equal(cards.Select(card => card.Name), table.Rows.Select(row => row.Cells[1]));
        Assert.Equal([1, 2, 3], table.Rows.Select(row => row.Cells[0]));
        Assert.DoesNotContain(table.Columns, column => column.Heading.Contains("Rank", StringComparison.OrdinalIgnoreCase));

        for (var at = 0; at < cards.Count; at++)
        {
            var (card, cells) = (cards[at], table.Rows[at].Cells);
            var maths = card.Subjects.FirstOrDefault(subject => subject.Name == "Maths");
            var sanskrit = card.Subjects.FirstOrDefault(subject => subject.Name == "Sanskrit");
            Assert.Equal(maths?.Percent is { } m ? $"{m} {maths.Grade}" : "-", cells[2]);
            Assert.Equal(sanskrit?.Percent is { } s ? $"{s} {sanskrit.Grade}" : "-", cells[3]);
            Assert.Equal(card.OverallPercent ?? "-", cells[4]);
            Assert.Equal(card.OverallGrade ?? "-", cells[5]);
            Assert.Equal(card.Result ?? ReportCardWords.NotAllMarks, cells[6]);
        }

        // The numbers of the example in the cards: Asha 66% and 76% in all, Bina 70% (medical paper left out), Chitra has no result.
        Assert.StartsWith("66.00%", (string)table.Rows[0].Cells[2]!, StringComparison.Ordinal);
        Assert.Equal("76.00%", table.Rows[0].Cells[4]);
        Assert.Equal("Pass", table.Rows[0].Cells[6]);
        Assert.StartsWith("70.00%", (string)table.Rows[1].Cells[2]!, StringComparison.Ordinal);
        Assert.Equal(("-", "-", "No result"), (table.Rows[2].Cells[2], table.Rows[2].Cells[3], table.Rows[2].Cells[6]));
        Assert.Contains(ExamReportsAction.DraftNote, table.Notes);
    }

    [Fact]
    public async Task The_subject_averages_leave_out_a_medical_paper_and_count_absent_as_zero()
    {
        await EnterAll();
        var made = await _reports.RunAsync(Principal, Ask(ReportKind.SubjectAverages));
        var rows = made.Value.Rows.ToDictionary(row => (string)row.Cells[0]!, row => row.Cells);

        // Maths: Asha 66%, Bina 70%, and Chitra's papers are all medical, so she is not counted. Sanskrit: Asha 86% only.
        Assert.Equal<object?[]>(["Maths", 2, "68.00%", "70.00%", "66.00%"], Plain(rows["Maths"]));
        Assert.Equal<object?[]>(["Sanskrit", 1, "86.00%", "86.00%", "86.00%"], Plain(rows["Sanskrit"]));

        Assert.Matches(@"^68\.00% \S+$", (string)rows["Maths"][2]!);
        Assert.Contains(ExamReportsAction.LeftOut, made.Value.Notes);
    }

    [Fact]
    public async Task An_absent_paper_counts_as_zero_in_the_average_of_a_subject()
    {
        // Bina is absent in the half-yearly exam: her Maths is 0 x 40% and 70 x 60%, that is 42%, and it is in the average with Asha's 66%.
        await Enter(_half, "Maths", 911, new(MarkStatus.Scored, 6000));
        await Enter(_final, "Maths", 911, new(MarkStatus.Scored, 7000));
        await Enter(_half, "Maths", 912, new(MarkStatus.Absent, null));
        await Enter(_final, "Maths", 912, new(MarkStatus.Scored, 7000));
        var card = (await Cards()).Single(one => one.Name == "Bina").Subjects.Single(subject => subject.Name == "Maths");
        Assert.Equal("42.00%", card.Percent);

        var row = (await _reports.RunAsync(Principal, Ask(ReportKind.SubjectAverages))).Value.Rows.Single(one => (string)one.Cells[0]! == "Maths").Cells;
        Assert.Equal<object?[]>(["Maths", 2, "54.00%", "66.00%", "42.00%"], Plain(row));
    }

    [Fact]
    public async Task An_exam_shows_its_own_marks_and_the_whole_year_shows_the_totals_of_the_cards()
    {
        await EnterAll();

        var half = (await _reports.RunAsync(Principal, Ask(ReportKind.ClassResults, _half))).Value;
        Assert.Equal(["Roll no.", "Student", "Maths", "Sanskrit"], half.Columns.Select(column => column.Heading));
        Assert.Contains("Half-yearly", half.About, StringComparison.Ordinal);
        Assert.StartsWith("60 / ", (string)half.Rows[0].Cells[2]!, StringComparison.Ordinal);
        Assert.StartsWith("80 / ", (string)half.Rows[0].Cells[3]!, StringComparison.Ordinal);
        Assert.StartsWith("Medical", (string)half.Rows[1].Cells[2]!, StringComparison.Ordinal);

        var final = (await _reports.RunAsync(Principal, Ask(ReportKind.ClassResults, _final))).Value;
        Assert.StartsWith("70 / ", (string)final.Rows[0].Cells[2]!, StringComparison.Ordinal);
        Assert.StartsWith("90 / ", (string)final.Rows[0].Cells[3]!, StringComparison.Ordinal);

        var year = (await _reports.RunAsync(Principal, Ask(ReportKind.ClassResults))).Value;
        Assert.Contains("Whole year", year.About, StringComparison.Ordinal);
        Assert.StartsWith("66.00%", (string)year.Rows[0].Cells[2]!, StringComparison.Ordinal);
        Assert.Equal("76.00%", year.Rows[0].Cells[4]);

        // Averages of one exam: Maths in the half-yearly is Asha 60 only (Bina and Chitra are medical); in the final Asha 70 and Bina 70.
        var rows = (await _reports.RunAsync(Principal, Ask(ReportKind.SubjectAverages, _half))).Value.Rows.ToDictionary(row => (string)row.Cells[0]!, row => row.Cells);
        Assert.Equal<object?[]>(["Maths", 1, "60.00%", "60.00%", "60.00%"], Plain(rows["Maths"]));
        Assert.Equal<object?[]>(["Sanskrit", 1, "80.00%", "80.00%", "80.00%"], Plain(rows["Sanskrit"]));
        rows = (await _reports.RunAsync(Principal, Ask(ReportKind.SubjectAverages, _final))).Value.Rows.ToDictionary(row => (string)row.Cells[0]!, row => row.Cells);
        Assert.Equal<object?[]>(["Maths", 2, "70.00%", "70.00%", "70.00%"], Plain(rows["Maths"]));
    }

    // BUG-544: an absent paper is "Absent" on the sheet, as on the card, in a class that shows marks, grades or both.
    [Theory]
    [InlineData("MARKS")]
    [InlineData("GRADES")]
    [InlineData("BOTH")]
    public async Task An_absent_student_is_written_as_absent_in_every_style(string style)
    {
        _pc.Execute($"UPDATE class_level SET result_style = '{style}';");
        await Enter(_half, "Maths", 911, new(MarkStatus.Absent, null));
        await Enter(_half, "Maths", 912, new(MarkStatus.Scored, 5000));
        var card = (await _cards.RunAsync(Principal, Section, _half)).Value.Single(one => one.Name == "Asha").Subjects.Single(subject => subject.Name == "Maths");
        Assert.Equal("Absent", card.Exams[0].Marks);

        var sheet = (await _reports.RunAsync(Principal, Ask(ReportKind.ClassResults, _half))).Value;

        Assert.Equal("Absent", sheet.Rows[0].Cells[2]);
        Assert.NotEqual("Absent", sheet.Rows[1].Cells[2]);
    }

    // BUG-534: when the sections cannot be read, the page says that, so it can offer Try again, and not that there is no exam.
    [Fact]
    public async Task When_the_sections_with_an_exam_cannot_be_read_the_start_gives_the_failure_on()
    {
        var store = new ReportRepository(_pc.Database, _clock);
        var students = new StudentRepository(_pc.Database, _clock);
        var receipts = new ReceiptRepository(_pc.Database, _clock);
        var broken = new ExamReportsAction(store, _cards, new ReadReportCardClassesAction(new BrokenCards()), new ResultsStore(_pc.Database, _clock));
        var maker = new ReportMaker(
            store, new FeeReportsAction(store, receipts, students, receipts), new DiscountReportAction(store), new StudentReportsAction(store, students),
            new MoneyReportsAction(store, new DailyBookRepository(_pc.Database, _clock)), exams: broken);

        var start = await maker.StartAsync(Principal);

        Assert.True(start.IsSuccess, start.Error?.Message);
        Assert.Equal(BrokenCards.Words, start.Value.ExamsFailed?.Message);
        Assert.Empty(start.Value.Exams!);
    }

    private sealed class BrokenCards : IReportCardStore
    {
        public const string Words = "The data is busy. Try again.";

        public Result<IReadOnlyList<CardClass>> Classes(long? teacherUserId) =>
            Result.Failure<IReadOnlyList<CardClass>>(new AppError(AppErrorKind.Rule, Words));

        public Result<CardFacts> ReadFacts(long sectionId, long examId, long? teacherUserId) =>
            Result.Failure<CardFacts>(new AppError(AppErrorKind.Rule, Words));
    }

    [Fact]
    public async Task Only_those_who_may_export_marks_make_the_exam_reports_and_an_exam_must_be_chosen()
    {
        await EnterAll();

        foreach (var role in new[] { Role.Accountant, Role.Receptionist, Role.AdmissionClerk, Role.Teacher })
        {
            var refused = await _reports.RunAsync(new CurrentUser(7, "Other", role), Ask(ReportKind.ClassResults));
            Assert.False(refused.IsSuccess, role.ToString());
        }

        Assert.True((await _reports.RunAsync(new CurrentUser(2, "Admin", Role.Admin), Ask(ReportKind.SubjectAverages))).IsSuccess);
        var none = await _reports.RunAsync(Principal, new ReportRequest(ReportKind.ClassResults, new(new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 1))));
        Assert.Equal(ExamReportsAction.ChooseExam, none.Error!.Message);

        var choices = (await _reports.ChoicesAsync(Principal)).Value;
        Assert.Equal(["Half-yearly", "Final"], choices.Single(one => one.SectionId == Section).Exams.Select(exam => exam.Name));
        Assert.False((await _reports.ChoicesAsync(new CurrentUser(7, "Other", Role.Teacher))).IsSuccess);
    }
}
