using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Exams;
using SchoolManager.Application.Students;
using SchoolManager.Data.Repositories;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-157 to TEST-160 on a real database: the results of a class are worked out, saved with their working and explained by it.</summary>
public sealed class ResultsTests : IDisposable
{
    private const string By = "'2026-04-01T09:00:00Z', 1";
    private const long Section = 51;

    private static readonly CurrentUser Principal = new(1, "Principal", Role.Principal);
    private static readonly CurrentUser Admin = new(2, "Admin", Role.Admin);

    private readonly TestPc _pc = new("Sunrise School");
    private readonly LoginSchool.Hands _clock = new();
    private readonly MarksStore _marks;
    private readonly ResultsStore _store;
    private readonly long _half;
    private readonly long _final;

    public ResultsTests()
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
        _store = new ResultsStore(_pc.Database, _clock);
    }

    public void Dispose() => _pc.Dispose();

    private static ExamSubjectRow[] Papers() => [new(801, "", 10000, 3300, null), new(802, "", 10000, 3300, null)];

    private static long Add(ExamStore exams, string name)
    {
        Assert.True(new AddExamAction(exams).RunAsync(Principal, name).Result.IsSuccess);

        return exams.Read().Value.Exams.Single(one => one.Name == name).Id;
    }

    private async Task Enter(long exam, string subject, long enrolment, MarkEntry entry, long section = Section)
    {
        var paper = (await new ReadMarkChoicesAction(_marks).RunAsync(Principal)).Value.Exams.Single(one => one.ExamId == exam)
            .Sections.Single(one => one.SectionId == section).Papers.Single(one => one.Subject == subject).ExamSubjectId;
        Assert.True((await new SaveMarkAction(_marks).RunAsync(Principal, paper, section, enrolment, 0, entry)).IsSuccess);
    }

    // Changes a mark that was entered before, with the version that the sheet shows.
    private async Task Change(long exam, string subject, long enrolment, MarkEntry entry)
    {
        var paper = (await new ReadMarkChoicesAction(_marks).RunAsync(Principal)).Value.Exams.Single(one => one.ExamId == exam)
            .Sections.Single(one => one.SectionId == Section).Papers.Single(one => one.Subject == subject).ExamSubjectId;
        var sheet = (await new ReadMarkSheetAction(_marks).RunAsync(Principal, paper, Section)).Value;
        Assert.True((await new SaveMarkAction(_marks).RunAsync(
            Principal, paper, Section, enrolment, sheet.Rows.Single(row => row.EnrolmentId == enrolment).Version, entry)).IsSuccess);
    }

    private (long? Percent, string? Grade, string Outcome, string Suggestion, string Detail) Row(long enrolment)
    {
        var where = $" FROM final_result WHERE enrolment_id = {enrolment};";
        var percent = _pc.Read<long>("SELECT ifnull(percent_x100, -1)" + where);

        return (percent < 0 ? null : percent, _pc.Read<string>("SELECT ifnull(grade, '')" + where) is { Length: > 0 } grade ? grade : null,
            _pc.Read<string>("SELECT outcome" + where), _pc.Read<string>("SELECT suggestion" + where), _pc.Read<string>("SELECT detail_json" + where));
    }

    private async Task EnterAll()
    {
        // Asha 60 then 70 (66%). Bina is medical in the first exam and 70 in the final (70%). Chitra is medical in both (no result).
        // Asha also took Sanskrit, an optional subject, with 80 and 90: 86%.
        await Enter(_half, "Maths", 911, new(MarkStatus.Scored, 6000));
        await Change(_final, "Maths", 911, new(MarkStatus.Scored, 7000));
        await Enter(_half, "Maths", 912, new(MarkStatus.Medical, null));
        await Enter(_final, "Maths", 912, new(MarkStatus.Scored, 7000));
        await Enter(_half, "Maths", 913, new(MarkStatus.Medical, null));
        await Enter(_final, "Maths", 913, new(MarkStatus.Medical, null));
        await Enter(_half, "Sanskrit", 911, new(MarkStatus.Scored, 8000));
        await Enter(_final, "Sanskrit", 911, new(MarkStatus.Scored, 9000));
    }

    // TEST-157, TEST-158, TEST-159
    [Fact]
    public async Task The_two_examples_and_a_class_with_no_result_are_worked_out_and_saved_with_their_working()
    {
        await EnterAll();
        Assert.Equal(3, (await new WorkOutResultsAction(_store).RunAsync(Principal, Section)).Value);

        // 66 in Maths and 86 in Sanskrit, the optional subject Asha chose: the average is 76.
        var asha = Row(911);
        Assert.Equal((7600L, "B1", "PASS", "PROMOTE"), (asha.Percent, asha.Grade, asha.Outcome, asha.Suggestion));
        Assert.Contains("\"subject\":\"Maths\",\"percentX100\":6600", asha.Detail, StringComparison.Ordinal);
        Assert.Contains("\"subject\":\"Sanskrit\",\"percentX100\":8600", asha.Detail, StringComparison.Ordinal);

        // The first exam was medical, so only the final counts: 70, and Bina did not choose Sanskrit.
        var bina = Row(912);
        Assert.Equal((7000L, "B2", "PASS", "PROMOTE"), (bina.Percent, bina.Grade, bina.Outcome, bina.Suggestion));
        Assert.DoesNotContain("Sanskrit", bina.Detail, StringComparison.Ordinal);
        Assert.Contains("\"counted\":false", bina.Detail, StringComparison.Ordinal);

        var chitra = Row(913);
        Assert.Equal((null, null, "NO_RESULT", "PRINCIPAL_TO_DECIDE"), (chitra.Percent, chitra.Grade, chitra.Outcome, chitra.Suggestion));
    }

    // TEST-160
    [Fact]
    public async Task A_paper_with_no_mark_is_named_and_the_pass_line_is_33_percent_after_grace()
    {
        await Enter(_half, "Maths", 911, new(MarkStatus.Scored, 3000));
        Assert.Equal(3, (await new WorkOutResultsAction(_store).RunAsync(Principal, Section)).Value);
        var asha = Row(911);
        Assert.Equal("NO_RESULT", asha.Outcome);
        Assert.Contains("\"missing\":[\"Maths in Final\"", asha.Detail, StringComparison.Ordinal);

        await Enter(_final, "Maths", 911, new(MarkStatus.Scored, 3299));
        await Enter(_half, "Sanskrit", 911, new(MarkStatus.Scored, 5000));
        await Enter(_final, "Sanskrit", 911, new(MarkStatus.Scored, 5000));
        Assert.True((await new WorkOutResultsAction(_store).RunAsync(Principal, Section)).IsSuccess);
        asha = Row(911);
        Assert.Equal(("FAIL", "REPEAT"), (asha.Outcome, asha.Suggestion));

        // Maths is 30 then 33.00: 0.4 x 30 + 0.6 x 33 = 31.8, which fails. A student with every paper at exactly 33 passes.
        await Enter(_half, "Maths", 912, new(MarkStatus.Scored, 3300));
        await Enter(_final, "Maths", 912, new(MarkStatus.Scored, 3300));
        Assert.True((await new WorkOutResultsAction(_store).RunAsync(Principal, Section)).IsSuccess);
        var bina = Row(912);
        Assert.Equal((3300L, "D", "PASS"), (bina.Percent, bina.Grade, bina.Outcome));
    }

    [Fact]
    public async Task Working_out_again_changes_only_what_changed_and_each_change_is_in_the_history()
    {
        await EnterAll();
        Assert.Equal(3, (await new WorkOutResultsAction(_store).RunAsync(Principal, Section)).Value);
        Assert.Equal(0, (await new WorkOutResultsAction(_store).RunAsync(Principal, Section)).Value);

        var before = _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'final_result';");
        Assert.Equal(3, before);

        // A changed mark changes that one result only, and it counts as a second saving of the row.
        await new SaveMarkAction(_marks).RunAsync(
            Principal, (await new ReadMarkChoicesAction(_marks).RunAsync(Principal)).Value.Exams.Single(one => one.ExamId == _final)
                .Sections.Single(one => one.SectionId == Section).Papers.Single(one => one.Subject == "Maths").ExamSubjectId,
            Section, 912, 1, new MarkEntry(MarkStatus.Scored, 8000));
        Assert.Equal(1, (await new WorkOutResultsAction(_store).RunAsync(Principal, Section)).Value);
        Assert.Equal(8000, Row(912).Percent);
        Assert.Equal(2, _pc.Read<long>("SELECT row_version FROM final_result WHERE enrolment_id = 912;"));

        // The history of the second working out shows the old result and the new one, with the pass line (BUG-430, BUG-432).
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'final_result' AND action = 'EDIT' AND entity_id = 912 AND old_json LIKE '%\"percent\":\"70.00\"%' AND old_json LIKE '%\"grade\":\"B2\"%' AND new_json LIKE '%\"percent\":\"80.00\"%' AND new_json LIKE '%\"passLine\":\"33%\"%';"));
    }

    [Fact]
    public async Task Only_the_principal_works_out_results_and_a_finalised_class_is_refused()
    {
        await EnterAll();
        Assert.Equal(AppErrorKind.Permission, (await new WorkOutResultsAction(_store).RunAsync(Admin, Section)).Error!.Kind);
        Assert.True((await new WorkOutResultsAction(_store).RunAsync(Principal, Section)).IsSuccess);

        _pc.Execute("UPDATE final_result SET finalised_at = '2026-04-02T09:00:00Z' WHERE enrolment_id = 911;");
        Assert.Equal(ResultsStore.Finalised, (await new WorkOutResultsAction(_store).RunAsync(Principal, Section)).Error!.Message);
        _pc.Execute($"INSERT INTO class_section (id, academic_year_id, class_level_id, name, created_at, created_by) VALUES (52, 1, (SELECT min(id) FROM class_level), 'S', {By});");
        Assert.Equal(WorkOutResultsAction.NoStudents, (await new WorkOutResultsAction(_store).RunAsync(Principal, 52)).Error!.Message);
        Assert.Equal(ResultsStore.NoClass, (await new WorkOutResultsAction(_store).RunAsync(Principal, 999)).Error!.Message);
    }

    // TEST-161
    [Fact]
    public async Task Finalising_with_a_missing_mark_or_shares_that_do_not_total_100_is_refused_and_names_what_is_wrong()
    {
        await EnterAll();
        var half = (await new ReadMarkChoicesAction(_marks).RunAsync(Principal)).Value.Exams.Single(one => one.ExamId == _half)
            .Sections.Single(one => one.SectionId == Section).Papers.Single(one => one.Subject == "Sanskrit").ExamSubjectId;
        var sheet = (await new ReadMarkSheetAction(_marks).RunAsync(Principal, half, Section)).Value;
        Assert.True((await new SaveMarkAction(_marks).RunAsync(
            Principal, half, Section, 911, sheet.Rows.Single(row => row.EnrolmentId == 911).Version, new MarkEntry(MarkStatus.NotEntered, null))).IsSuccess);

        var refused = await new FinaliseResultsAction(_store).RunAsync(Principal, Section);
        Assert.Equal("Sanskrit in Half-yearly is not entered for Asha. 1 more is not ready.", refused.Error!.Message);
        Assert.Equal(0, _pc.Read<long>("SELECT count(*) FROM final_result WHERE finalised_at IS NOT NULL;"));

        await Enter(_half, "Sanskrit", 911, new(MarkStatus.Scored, 8000));
        _pc.Execute("UPDATE exam_class SET share_percent = 30 WHERE exam_id = " + _final + ";");
        var message = (await new FinaliseResultsAction(_store).RunAsync(Principal, Section)).Error!.Message;
        Assert.EndsWith(" shares total 70%. They must total 100% before results are finalised.", message, StringComparison.Ordinal);
    }

    // TEST-162
    [Fact]
    public async Task Only_the_principal_finalises_and_a_finalised_class_stays_locked_until_the_principal_unlocks_it_with_a_reason()
    {
        await EnterAll();

        foreach (var role in Enum.GetValues<Role>().Where(role => role != Role.Principal))
        {
            Assert.Equal(AppErrorKind.Permission, (await new FinaliseResultsAction(_store).RunAsync(new CurrentUser(7, "Other", role), Section)).Error!.Kind);
            Assert.Equal(AppErrorKind.Permission, (await new UnlockResultsAction(_store).RunAsync(new CurrentUser(7, "Other", role), Section, "Because")).Error!.Kind);
        }

        // Chitra has no result, so the principal decides first. Going against a suggestion needs a reason.
        Assert.Equal(
            "Chitra has no result. Choose Promote or Repeat.", (await new FinaliseResultsAction(_store).RunAsync(Principal, Section)).Error!.Message);
        Assert.True((await new DecideResultAction(_store).RunAsync(Principal, Section, 913, "REPEAT", null)).IsSuccess);
        Assert.Equal(ResultsStore.NeedsReason, (await new DecideResultAction(_store).RunAsync(Principal, Section, 912, "REPEAT", null)).Error!.Message);
        Assert.True((await new DecideResultAction(_store).RunAsync(Principal, Section, 912, "REPEAT", "Long illness")).IsSuccess);
        var students = new StudentRepository(_pc.Database, _clock);
        Assert.Empty(students.Profile(911, new ProfileScope(null, false, false, false, false, true)).Value.Results!);
        Assert.Null(students.Profile(911, new ProfileScope(null, false, false, false, false)).Value.Results);
        // Report cards (TASK-065): a draft until the class is finalised, in roll order, with marks, activities, the remark and attendance.
        var level = _pc.Read<long>("SELECT min(id) FROM class_level;");
        _pc.Execute($"""
            INSERT INTO subject (id, name, kind, created_at, created_by) VALUES (803, 'Art', 'ACTIVITY', {By});
            INSERT INTO class_subject (id, academic_year_id, class_level_id, subject_id, is_optional, created_at, created_by) VALUES (803, 1, {level}, 803, 0, {By});
            INSERT INTO activity_grade (exam_id, enrolment_id, class_subject_id, grade, created_at, created_by) VALUES ({_final}, 911, 803, 'A', {By});
            INSERT INTO report_remark (exam_id, enrolment_id, remark, created_at, created_by) VALUES ({_final}, 911, 'Works hard', {By});
            """);

        // Issue 247 (BUG-742): the Finalise warning counts students with no remark in the last exam only.
        Assert.Equal(2, (await new ReadResultsAction(_store).RunAsync(Principal, Section)).Value.NoRemark);
        _pc.Execute($"INSERT INTO report_remark (exam_id, enrolment_id, remark, created_at, created_by) VALUES ({_half}, 912, 'Early', {By});");
        Assert.Equal(2, (await new ReadResultsAction(_store).RunAsync(Principal, Section)).Value.NoRemark);
        _pc.Execute($"INSERT INTO report_remark (exam_id, enrolment_id, remark, created_at, created_by) VALUES ({_final}, 912, 'Late', {By});");
        Assert.Equal(1, (await new ReadResultsAction(_store).RunAsync(Principal, Section)).Value.NoRemark);
        _pc.Execute($"DELETE FROM report_remark WHERE exam_id = {_final} AND enrolment_id = 912; DELETE FROM report_remark WHERE exam_id = {_half} AND enrolment_id = 912;");
        var cardStore = new ReportCardStore(_pc.Database, _clock);
        var cards = new ReadReportCardsAction(cardStore, _store, new AttendanceStore(_pc.Database, _clock));
        var draft = (await cards.RunAsync(Principal, Section, _final)).Value;
        Assert.All(draft, card => Assert.True(card.Draft));
        Assert.Equal(["Asha", "Bina", "Chitra"], draft.Select(card => card.Name));
        Assert.Equal(["Half-yearly", "Final"], draft[0].Exams);
        Assert.Equal(["Maths", "Sanskrit"], draft[0].Subjects.Select(subject => subject.Name));
        Assert.Equal(new CardCell("60 / 100", "C1"), draft[0].Subjects[0].Exams[0]);
        Assert.Equal(("66.00%", "B2"), (draft[0].Subjects[0].Percent, draft[0].Subjects[0].Grade));
        Assert.Equal(["Maths"], draft[1].Subjects.Select(subject => subject.Name));
        Assert.Equal(new CardCell("Medical", null), draft[1].Subjects[0].Exams[0]);
        Assert.Equal(("76.00%", "B1", "Pass", null), (draft[0].OverallPercent, draft[0].OverallGrade, draft[0].Result, draft[0].Decision));
        Assert.Equal(("No result", false), (draft[2].Result, draft[2].Incomplete));
        Assert.Equal([911L, 912L, 913L], draft.Select(card => card.EnrolmentId));

        // While the final exam is open the half-year card still shows its own percentage, and no result (BUG-510).
        await Change(_final, "Maths", 911, new(MarkStatus.NotEntered, null));
        var open = (await cards.RunAsync(Principal, Section, _half)).Value[0];
        Assert.Equal(("60.00%", "C1"), (open.Subjects[0].Percent, open.Subjects[0].Grade));
        Assert.Equal((null, null, true), (open.OverallPercent, open.Result, open.Incomplete));
        await Enter(_final, "Maths", 911, new(MarkStatus.Scored, 7000));

        // An exam with no share is still a column of its own card, with its marks (BUG-510).
        _pc.Execute("UPDATE exam_class SET share_percent = 0 WHERE exam_id = " + _half + ";");
        var unshared = (await cards.RunAsync(Principal, Section, _half)).Value[0];
        Assert.Equal(["Half-yearly", "Final"], unshared.Exams);
        Assert.Equal(new CardCell("60 / 100", "C1"), unshared.Subjects[0].Exams[0]);
        _pc.Execute("UPDATE exam_class SET share_percent = 40 WHERE exam_id = " + _half + ";");
        Assert.Equal(("Works hard", "Art"), (draft[0].Remark, draft[0].Activities.Single().Subject));
        Assert.Equal(ResultStyle.Both, draft[0].Style);
        Assert.Equal(ReadReportCardsAction.NotMarked, draft[0].Attendance);

        // Issue 247: half days are said on the attendance line, in English and with Hindi on.
        Assert.Equal("50% (absent 0 of 1 day, 1 half day)", ReadReportCardsAction.AttendanceWords(50, 0, 1, 1, hindi: false));
        Assert.Equal("91% (absent 12 of 200 days)", ReadReportCardsAction.AttendanceWords(91, 12, 0, 200, hindi: false));
        Assert.Equal(
            "50% (absent 0 of 1 day, 1 half day) / 50% (अनुपस्थित 0 / 1 दिन, 1 आधा दिन)",
            ReadReportCardsAction.AttendanceWords(50, 0, 1, 1, hindi: true));
        Assert.Equal(
            "88% (absent 1 of 20 days, 3 half days) / 88% (अनुपस्थित 1 / 20 दिन, 3 आधे दिन)",
            ReadReportCardsAction.AttendanceWords(88, 1, 3, 20, hindi: true));
        Assert.Equal("Sunrise School", draft[0].School.Name);

        // A teacher sees only their own class, and the classes list holds the section with its exams.
        _pc.Execute($"""
            INSERT INTO staff (id, staff_no, full_name, designation, joined_on, created_at, created_by)
            VALUES (81, 'E81', 'Tara', 'Teacher', '2026-04-01', {By}), (82, 'E82', 'Ravi', 'Teacher', '2026-04-01', {By}), (83, 'E83', 'Gita', 'Teacher', '2026-04-01', {By});
            INSERT INTO app_user (id, username, display_name, role, password_hash, staff_id, created_at, created_by)
            VALUES (81, 'tara', 'Tara', 'TEACHER', 'x', 81, {By}), (82, 'ravi', 'Ravi', 'TEACHER', 'x', 82, {By}), (83, 'gita', 'Gita', 'TEACHER', 'x', 83, {By});
            UPDATE class_section SET class_teacher_id = 81 WHERE id = {Section};
            INSERT INTO section_teacher (class_section_id, staff_id, subject_id, created_at, created_by) VALUES ({Section}, 82, 801, {By});
            """);
        Assert.Equal(AppErrorKind.Permission, (await cards.RunAsync(new CurrentUser(7, "Other", Role.Teacher), Section, _final)).Error!.Kind);
        Assert.Equal(AppErrorKind.Permission, (await cards.RunAsync(new CurrentUser(83, "Gita", Role.Teacher), Section, _final)).Error!.Kind);
        Assert.Equal(3, (await cards.RunAsync(new CurrentUser(81, "Tara", Role.Teacher), Section, _final)).Value.Count);
        Assert.Equal(3, (await cards.RunAsync(new CurrentUser(82, "Ravi", Role.Teacher), Section, _final)).Value.Count);
        Assert.Equal(AppErrorKind.Permission, (await cards.RunAsync(new CurrentUser(8, "Clerk", Role.Accountant), Section, _final)).Error!.Kind);
        var classes = (await new ReadReportCardClassesAction(cardStore).RunAsync(Admin)).Value;
        Assert.Equal(["Half-yearly", "Final"], classes.Single(one => one.SectionId == Section).Exams.Select(exam => exam.Name));
        Assert.Equal(ReportCardStore.NoExam, (await cards.RunAsync(Principal, Section, 99999)).Error!.Message);

        Assert.True((await new FinaliseResultsAction(_store).RunAsync(Principal, Section)).IsSuccess);

        // A finalised class prints final cards with the decision (the principal's decision wins over the suggestion).
        var final = (await cards.RunAsync(Admin, Section, _final)).Value;
        Assert.All(final, card => Assert.False(card.Draft));
        Assert.Equal(["Promoted to the next class", "To repeat the class", "To repeat the class"], final.Select(card => card.Decision));

        // The subject totals are on the final card too (BUG-504).
        Assert.Equal(("66.00%", "B2"), (final[0].Subjects[0].Percent, final[0].Subjects[0].Grade));
        Assert.Equal(("76.00%", "B1", "Pass"), (final[0].OverallPercent, final[0].OverallGrade, final[0].Result));

        // The grade names and the scale can change later, and a finalised card still shows the grades it was saved with (BUG-522).
        _pc.Execute("UPDATE grade_band SET grade = 'G' || min_percent_x100, min_percent_x100 = min_percent_x100 / 2 WHERE min_percent_x100 > 0;");
        var renamed = (await cards.RunAsync(Admin, Section, _final)).Value;
        Assert.Equal(new CardCell("60 / 100", "C1"), renamed[0].Subjects[0].Exams[0]);
        Assert.Equal(("66.00%", "B2", "76.00%", "B1"), (renamed[0].Subjects[0].Percent, renamed[0].Subjects[0].Grade, renamed[0].OverallPercent, renamed[0].OverallGrade));
        Assert.Equal(final.Select(card => card.Subjects.Select(subject => subject.Grade)), renamed.Select(card => card.Subjects.Select(subject => subject.Grade)));

        // The profile shows the finalised result with each paper behind it (UI-11).
        var shown = students.Profile(911, new ProfileScope(null, false, false, false, false, true)).Value.Results!.Single();
        Assert.Equal(("76.00%", "B1", "Pass", "Promote"), (shown.Percent, shown.Grade, shown.Outcome, shown.Decision));
        Assert.Contains(new ResultPaperLine("Maths", "Half-yearly", "60 of 100", "60.00%", true), shown.Papers);
        var medical = students.Profile(912, new ProfileScope(null, false, false, false, false, true)).Value.Results!.Single();
        Assert.Equal("Repeat", medical.Decision);
        Assert.Contains(new ResultPaperLine("Maths", "Half-yearly", "Medical", null, false), medical.Papers);

        // Nothing can be changed until it is unlocked.
        var paper = (await new ReadMarkChoicesAction(_marks).RunAsync(Principal)).Value.Exams.Single(one => one.ExamId == _final)
            .Sections.Single(one => one.SectionId == Section).Papers.Single(one => one.Subject == "Maths").ExamSubjectId;
        Assert.Equal(MarksStore.Finalised, (await new SaveMarkAction(_marks).RunAsync(Principal, paper, Section, 911, 1, new MarkEntry(MarkStatus.Scored, 9000))).Error!.Message);
        Assert.Equal(ResultsStore.Finalised, (await new DecideResultAction(_store).RunAsync(Principal, Section, 912, "PROMOTE", null)).Error!.Message);
        Assert.Equal(ResultsStore.Finalised, (await new FinaliseResultsAction(_store).RunAsync(Principal, Section)).Error!.Message);
        Assert.True((await new ReadResultsAction(_store).RunAsync(Admin, Section)).Value.Finalised);

        Assert.Equal(UnlockResultsAction.NeedsReason, (await new UnlockResultsAction(_store).RunAsync(Principal, Section, "  ")).Error!.Message);
        Assert.True((await new UnlockResultsAction(_store).RunAsync(Principal, Section, "Marks were wrong")).IsSuccess);
        Assert.True((await new SaveMarkAction(_marks).RunAsync(Principal, paper, Section, 911, 1, new MarkEntry(MarkStatus.Scored, 9000))).IsSuccess);
        Assert.False((await new ReadResultsAction(_store).RunAsync(Principal, Section)).Value.Finalised);
        Assert.Equal("Marks were wrong", _pc.Read<string>("SELECT reason FROM audit_log WHERE action = 'UNLOCK' ORDER BY id LIMIT 1"));
    }

    // TEST-162 and the acceptance criterion: results are finalised one section at a time (BUG-387, 389, 391, 395, 397).
    [Fact]
    public async Task Finalising_one_section_locks_only_that_section_and_a_finalised_class_keeps_its_saved_result()
    {
        _pc.Execute($"""
            INSERT INTO class_section (id, academic_year_id, class_level_id, name, created_at, created_by) VALUES (53, 1, (SELECT min(id) FROM class_level), 'S', {By});
            INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, status, created_at, created_by)
            VALUES (914, 'R914', 'Dina', 'dina', '2015-01-01', 'FEMALE', '2026-04-01', 'ACTIVE', {By});
            INSERT INTO enrolment (id, student_id, academic_year_id, class_section_id, roll_no, joined_on, created_at, created_by)
            VALUES (914, 914, 1, 53, 1, '2026-04-01', {By});
            INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, status, created_at, created_by)
            VALUES (915, 'R915', 'Eli', 'eli', '2015-01-01', 'MALE', '2026-04-01', 'ACTIVE', {By});
            INSERT INTO enrolment (id, student_id, academic_year_id, class_section_id, roll_no, joined_on, created_at, created_by)
            VALUES (915, 915, 1, 53, 2, '2026-04-01', {By});
            """);
        await EnterAll();
        await Enter(_half, "Maths", 914, new(MarkStatus.Scored, 3000), 53);
        await Enter(_final, "Maths", 914, new(MarkStatus.Scored, 3000), 53);
        await Enter(_half, "Maths", 915, new(MarkStatus.Scored, 3000), 53);
        await Enter(_final, "Maths", 915, new(MarkStatus.Scored, 3000), 53);
        var students = new StudentRepository(_pc.Database, _clock);
        var paper = (await new ReadMarkChoicesAction(_marks).RunAsync(Principal)).Value.Exams.Single(one => one.ExamId == _final)
            .Sections.Single(one => one.SectionId == Section).Papers.Single(one => one.Subject == "Maths").ExamSubjectId;
        var paperS = (await new ReadMarkChoicesAction(_marks).RunAsync(Principal)).Value.Exams.Single(one => one.ExamId == _final)
            .Sections.Single(one => one.SectionId == 53).Papers.Single(one => one.Subject == "Maths").ExamSubjectId;

        // Dina fails, so the suggestion is Repeat, and the principal agrees. A wrong mark is then put right and she passes: the
        // decision is asked for again, and a changed reason is saved (BUG-389, BUG-391).
        Assert.True((await new DecideResultAction(_store).RunAsync(Principal, 53, 914, "REPEAT", null)).IsSuccess);
        Assert.True((await new DecideResultAction(_store).RunAsync(Principal, 53, 914, "PROMOTE", "Worked hard")).IsSuccess);
        Assert.True((await new DecideResultAction(_store).RunAsync(Principal, 53, 914, "PROMOTE", "Parents asked for it")).IsSuccess);
        Assert.Equal("Parents asked for it", _pc.Read<string>("SELECT decision_reason FROM final_result WHERE enrolment_id = 914;"));
        Assert.True((await new DecideResultAction(_store).RunAsync(Principal, 53, 914, "REPEAT", null)).IsSuccess);
        Assert.True((await new SaveMarkAction(_marks).RunAsync(Principal, paperS, 53, 914, 1, new MarkEntry(MarkStatus.Scored, 9000))).IsSuccess);
        var again = (await new ReadResultsAction(_store).RunAsync(Principal, 53)).Value;
        Assert.Contains("Dina has a new suggestion: Promote. Decide again.", again.NotReady);
        Assert.Null(again.Lines.Single(line => line.EnrolmentId == 914).Decision);

        // Saving the decision of another student must not remove the question about Dina (BUG-417).
        Assert.True((await new DecideResultAction(_store).RunAsync(Principal, 53, 915, "REPEAT", null)).IsSuccess);
        Assert.Contains("Dina has a new suggestion: Promote. Decide again.", (await new ReadResultsAction(_store).RunAsync(Principal, 53)).Value.NotReady);
        Assert.StartsWith("Dina has a new suggestion", (await new FinaliseResultsAction(_store).RunAsync(Principal, 53)).Error!.Message, StringComparison.Ordinal);
        Assert.True((await new WorkOutResultsAction(_store).RunAsync(Principal, 53)).IsSuccess);
        Assert.Null(_pc.Read<string?>("SELECT decision FROM final_result WHERE enrolment_id = 914;"));
        Assert.True((await new DecideResultAction(_store).RunAsync(Principal, 53, 914, "PROMOTE", null)).IsSuccess);
        Assert.True((await new FinaliseResultsAction(_store).RunAsync(Principal, 53)).IsSuccess);

        // Section S is finalised, section R is not: marks of R can still be entered, and it can be worked out (BUG-387).
        Assert.True((await new SaveMarkAction(_marks).RunAsync(Principal, paper, Section, 911, 1, new MarkEntry(MarkStatus.Scored, 7100))).IsSuccess);
        Assert.Equal(1, _pc.Read<long>("SELECT min(is_locked) FROM exam_class;"));

        // Nobody can join a finalised section (BUG-419).
        var chitra = students.Profile(913, new ProfileScope(null, false, false, false, false)).Value;
        Assert.Equal(
            ChangeSectionAction.NewSectionFinalised,
            (await new ChangeSectionAction(students).RunAsync(Admin, new SectionChange(913, chitra.RowVersion, 53))).Error!.Message);

        var admission = new Admission(
            new StudentDetails("Newcomer", null, new DateOnly(2012, 5, 1), Gender.Female, new DateOnly(2026, 4, 1)),
            [new ParentDetails(ParentRelation.Father, "Mohan", "9876500000")],
            53);
        Assert.Equal(
            ChangeSectionAction.NewSectionFinalised,
            (await new AdmitStudentAction(students, new NoPhotos(), new LoginSchool.Hands { UtcNow = new DateTimeOffset(2026, 12, 1, 6, 0, 0, TimeSpan.Zero) }).RunAsync(Admin, admission, true)).Error!.Message);
        Assert.True((await new DecideResultAction(_store).RunAsync(Principal, Section, 913, "REPEAT", null)).IsSuccess);
        Assert.True((await new FinaliseResultsAction(_store).RunAsync(Principal, Section)).IsSuccess);

        // Unlocking S does not open R, and the marks of R stay locked (BUG-387).
        Assert.True((await new UnlockResultsAction(_store).RunAsync(Principal, 53, "Check")).IsSuccess);
        Assert.Equal(MarksStore.Finalised, (await new SaveMarkAction(_marks).RunAsync(Principal, paper, Section, 911, 2, new MarkEntry(MarkStatus.Scored, 5000))).Error!.Message);
        Assert.Equal(1, _pc.Read<long>("SELECT min(is_locked) FROM exam_class;"));

        // A finalised class shows what was saved even if the pass line changes afterwards (BUG-395).
        _pc.Execute("UPDATE app_setting SET value = '75' WHERE key = 'exam.pass_percent';");
        var shown = (await new ReadResultsAction(_store).RunAsync(Principal, Section)).Value;
        Assert.True(shown.Finalised);
        Assert.Equal(ResultOutcome.Pass, shown.Lines.Single(line => line.EnrolmentId == 911).Result.Outcome);

        // A student with a finalised result cannot be moved to another section (BUG-397).
        var asha = students.Profile(911, new ProfileScope(null, false, false, false, false)).Value;
        Assert.Equal(
            ChangeSectionAction.ResultsFinalised,
            (await new ChangeSectionAction(students).RunAsync(Admin, new SectionChange(911, asha.RowVersion, 53))).Error!.Message);
    }

    private sealed class NoPhotos : IPhotoShrinker
    {
        public Result<byte[]> Shrink(byte[] photo) => throw new NotSupportedException();
    }

    // TEST-165: the new school year counts a decision of the principal only while it fits the suggestion of the marks as they are now (BUG-485).
    [Fact]
    public async Task The_new_year_does_not_count_a_decision_made_before_the_marks_changed()
    {
        await EnterAll();
        Assert.Equal(3, (await new WorkOutResultsAction(_store).RunAsync(Principal, Section)).Value);
        Assert.True((await new DecideResultAction(_store).RunAsync(Principal, Section, 911, "REPEAT", "Needs more time")).IsSuccess);
        var year = new NewYearStore(_pc.Database, _clock);
        Assert.True(year.SaveDates(new NewYearDates("2027-28", new DateOnly(2027, 4, 1), new DateOnly(2028, 3, 31)), Principal).IsSuccess);

        // Asha stays in the class, as the principal decided.
        var move = year.Read().Value.Moves.Single(one => one.Class == _pc.Read<string>("SELECT name FROM class_level ORDER BY id LIMIT 1;"));
        Assert.Equal(1, move.Repeat);

        // A mark is put right so that Asha now fails: the old decision was made against another suggestion, so it is asked for again.
        await Change(_final, "Maths", 911, new(MarkStatus.Scored, 1000));
        await Change(_half, "Maths", 911, new(MarkStatus.Scored, 1000));
        await Change(_final, "Sanskrit", 911, new(MarkStatus.Scored, 1000));
        await Change(_half, "Sanskrit", 911, new(MarkStatus.Scored, 1000));
        var after = year.Read().Value.Moves.Single(one => one.Class == move.Class);
        Assert.Equal((0, move.NoDecision + 1), (after.Repeat, after.NoDecision));
    }
}
