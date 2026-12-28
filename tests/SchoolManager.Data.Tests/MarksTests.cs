using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Data.Repositories;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-155 and TEST-156 on a real database, and the acceptance criteria and edge cases of TASK-062.</summary>
public sealed class MarksTests : IDisposable
{
    private const string By = "'2026-04-01T09:00:00Z', 1";

    private static readonly CurrentUser Principal = new(1, "Principal", Role.Principal);
    private static readonly CurrentUser Admin = new(2, "Admin", Role.Admin);
    private static readonly CurrentUser Tara = new(81, "Tara", Role.Teacher);
    private static readonly CurrentUser Ravi = new(82, "Ravi", Role.Teacher);
    private static readonly CurrentUser Gita = new(83, "Gita", Role.Teacher);

    private readonly TestPc _pc = new("Sunrise School");
    private readonly LoginSchool.Hands _clock = new();
    private readonly MarksStore _store;
    private readonly long _exam;
    private readonly long _maths;
    private readonly long _science;
    private readonly long _sectionId = 41;
    private readonly long _asha = 901;
    private readonly long _bina = 902;

    public MarksTests()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 1, start_date = '2026-04-01', end_date = '2027-03-31';");
        var level = _pc.Read<long>("SELECT min(id) FROM class_level;");
        _pc.Execute($"""
            INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (2, 'adm', 'Admin', 'ADMIN', 'x', {By});
            INSERT INTO staff (id, staff_no, full_name, designation, joined_on, created_at, created_by)
            VALUES (81, 'E81', 'Tara', 'Teacher', '2026-04-01', {By}), (82, 'E82', 'Ravi', 'Teacher', '2026-04-01', {By}), (83, 'E83', 'Gita', 'Teacher', '2026-04-01', {By});
            INSERT INTO app_user (id, username, display_name, role, password_hash, staff_id, created_at, created_by)
            VALUES (81, 'tara', 'Tara', 'TEACHER', 'x', 81, {By}), (82, 'ravi', 'Ravi', 'TEACHER', 'x', 82, {By}), (83, 'gita', 'Gita', 'TEACHER', 'x', 83, {By});
            UPDATE app_setting SET value = 'ON' WHERE key = 'security.teacher_logins';
            INSERT INTO class_section (id, academic_year_id, class_level_id, name, class_teacher_id, created_at, created_by) VALUES (41, 1, {level}, 'Q', 81, {By});
            INSERT INTO subject (id, name, kind, created_at, created_by)
            VALUES (801, 'Maths', 'MAIN', {By}), (802, 'Hindi', 'MAIN', {By}), (803, 'Art', 'ACTIVITY', {By});
            INSERT INTO class_subject (id, academic_year_id, class_level_id, subject_id, is_optional, created_at, created_by)
            VALUES (801, 1, {level}, 801, 0, {By}), (802, 1, {level}, 802, 1, {By}), (803, 1, {level}, 803, 0, {By});
            INSERT INTO section_teacher (class_section_id, staff_id, subject_id, created_at, created_by) VALUES (41, 82, 801, {By}), (41, 83, 803, {By});
            INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, status, created_at, created_by)
            VALUES (901, 'M901', 'Asha', 'asha', '2015-01-01', 'FEMALE', '2026-04-01', 'ACTIVE', {By}), (902, 'M902', 'Bina', 'bina', '2015-01-01', 'FEMALE', '2026-04-01', 'ACTIVE', {By});
            INSERT INTO enrolment (id, student_id, academic_year_id, class_section_id, roll_no, joined_on, created_at, created_by)
            VALUES (901, 901, 1, 41, 1, '2026-04-01', {By}), (902, 902, 1, 41, 2, '2026-04-01', {By});
            INSERT INTO student_subject (enrolment_id, class_subject_id, created_at, created_by) VALUES (902, 802, {By});
            """);
        (_maths, _science) = (801, 802);
        var exams = new ExamStore(_pc.Database, _clock);
        Assert.True(new AddExamAction(exams).RunAsync(Principal, "Half-yearly").Result.IsSuccess);
        _exam = exams.Read().Value.Exams.Single().Id;
        Assert.True(new SaveExamClassAction(exams).RunAsync(
            Principal,
            new SaveExamClass(_exam, level, null, 100, 0, [new ExamSubjectRow(_maths, "", 8000, 2640, null), new ExamSubjectRow(_science, "", 10000, 3300, null)])).Result.IsSuccess);
        _store = new MarksStore(_pc.Database, _clock);
    }

    public void Dispose() => _pc.Dispose();

    private MarkChoices Choices(CurrentUser user) => new ReadMarkChoicesAction(_store).RunAsync(user).Result.Value;

    private long Paper(string subject) => Choices(Principal).Exams.Single().Sections.Single(one => one.SectionId == _sectionId).Papers.Single(one => one.Subject == subject).ExamSubjectId;

    private Task<Result<MarkSheet>> Sheet(CurrentUser user, string subject) => new ReadMarkSheetAction(_store).RunAsync(user, Paper(subject), _sectionId);

    private Task<Result<long>> Save(CurrentUser user, string subject, long enrolment, long version, MarkEntry entry) =>
        new SaveMarkAction(_store).RunAsync(user, Paper(subject), _sectionId, enrolment, version, entry);

    // TEST-155
    [Fact]
    public async Task Marks_with_two_decimals_are_saved_and_above_the_maximum_or_blank_are_handled()
    {
        Assert.Equal("The maximum is 80.", (await Save(Ravi, "Maths", _asha, 0, new(MarkStatus.Scored, 8050))).Error!.Message);
        Assert.Equal("The maximum is 80.", (await Save(Principal, "Maths", _asha, 0, new(MarkStatus.Scored, 8001))).Error!.Message);
        Assert.Equal(1, (await Save(Ravi, "Maths", _asha, 0, new(MarkStatus.Scored, 7925))).Value);

        var sheet = (await Sheet(Ravi, "Maths")).Value;
        Assert.Equal(["Asha", "Bina"], sheet.Rows.Select(row => row.Name));
        Assert.Equal((MarkStatus.Scored, 7925), (sheet.Rows[0].Status, sheet.Rows[0].MarksX100));
        Assert.Equal(MarkStatus.NotEntered, sheet.Rows[1].Status);
        Assert.Equal(8000, sheet.MaxX100);

        // Absent counts as 0 and is a row of its own. A blank takes the mark away again.
        Assert.True((await Save(Ravi, "Maths", _bina, 0, new(MarkStatus.Absent, null))).IsSuccess);
        Assert.Equal(MarkStatus.Absent, (await Sheet(Ravi, "Maths")).Value.Rows[1].Status);
        Assert.Equal(0, (await Save(Ravi, "Maths", _bina, 1, new(MarkStatus.NotEntered, null))).Value);
        Assert.Equal(MarkStatus.NotEntered, (await Sheet(Ravi, "Maths")).Value.Rows[1].Status);
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM mark;"));

        // Saving what is saved adds no history row. Each real change adds one, with the student and the subject.
        var before = _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'mark';");
        Assert.True((await Save(Ravi, "Maths", _asha, 1, new(MarkStatus.Scored, 7925))).IsSuccess);
        Assert.Equal(before, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'mark';"));
        Assert.True((await Save(Admin, "Maths", _asha, 1, new(MarkStatus.Scored, 7000))).IsSuccess);
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'mark' AND action = 'EDIT' AND old_json LIKE '%79.25%' AND new_json LIKE '%\"marks\":\"70\"%' AND new_json LIKE '%Asha%' AND new_json LIKE '%Maths%';"));
    }

    [Fact]
    public async Task Two_teachers_in_one_grid_cannot_overwrite_each_other_and_medical_retest_and_grace_need_the_principal()
    {
        // A window that saw a line before it was cleared cannot write over what was typed after (BUG-355): a line that is made
        // again gets a version above everything that happened to it. The same for a grade and a remark.
        _pc.Execute($"""
            INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, status, created_at, created_by)
            VALUES (903, 'M903', 'Chitra', 'chitra', '2015-01-01', 'FEMALE', '2026-04-01', 'ACTIVE', {By});
            INSERT INTO enrolment (id, student_id, academic_year_id, class_section_id, roll_no, joined_on, created_at, created_by)
            VALUES (903, 903, 1, 41, 3, '2026-04-01', {By});
            """);
        var chitra = 903L;
        Assert.Equal(1, (await Save(Ravi, "Maths", chitra, 0, new(MarkStatus.Scored, 6000))).Value);
        Assert.Equal(0, (await Save(Ravi, "Maths", chitra, 1, new(MarkStatus.NotEntered, null))).Value);
        Assert.Equal(3, (await Save(Ravi, "Maths", chitra, 0, new(MarkStatus.Scored, 7500))).Value);
        Assert.Equal(ConcurrentChange.Message, (await Save(Admin, "Maths", chitra, 1, new(MarkStatus.Scored, 6100))).Error!.Message);

        var grade = new ActivityGradeAction(_store);
        Assert.Equal(1, (await grade.RunAsync(Gita, _exam, 803, _sectionId, chitra, 0, "A1")).Value);
        Assert.Equal(0, (await grade.RunAsync(Gita, _exam, 803, _sectionId, chitra, 1, null)).Value);
        Assert.Equal(3, (await grade.RunAsync(Gita, _exam, 803, _sectionId, chitra, 0, "B1")).Value);
        Assert.Equal(ConcurrentChange.Message, (await grade.RunAsync(Admin, _exam, 803, _sectionId, chitra, 1, "A2")).Error!.Message);

        var remark = new RemarkAction(_store);
        Assert.Equal(1, (await remark.RunAsync(Tara, _exam, _sectionId, chitra, 0, "Good")).Value);
        Assert.Equal(0, (await remark.RunAsync(Tara, _exam, _sectionId, chitra, 1, string.Empty)).Value);
        Assert.Equal(3, (await remark.RunAsync(Tara, _exam, _sectionId, chitra, 0, "Better")).Value);
        Assert.Equal(ConcurrentChange.Message, (await remark.RunAsync(Admin, _exam, _sectionId, chitra, 1, "Fine")).Error!.Message);

        Assert.Equal(1, (await Save(Ravi, "Maths", _asha, 0, new(MarkStatus.Scored, 6000))).Value);

        // A reason typed without grace marks is not kept, and saving the same line again changes nothing (BUG-359).
        var history = _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'mark';");
        Assert.Equal(3, (await Save(Principal, "Maths", chitra, 3, new(MarkStatus.Scored, 7500, 0, "Typed by mistake"))).Value);
        Assert.Equal(history, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'mark';"));
        Assert.Equal(0, _pc.Read<long>("SELECT count(*) FROM mark WHERE grace_reason IS NOT NULL;"));

        // A second window still holds version 0 for this line.
        Assert.Equal(ConcurrentChange.Message, (await Save(Admin, "Maths", _asha, 0, new(MarkStatus.Scored, 6100))).Error!.Message);

        Assert.Equal(SaveMarkAction.NeedsPrincipal, (await Save(Ravi, "Maths", _asha, 1, new(MarkStatus.Scored, 6000, 200, "Kind"))).Error!.Message);
        Assert.Equal(SaveMarkAction.NeedsPrincipal, (await Save(Admin, "Maths", _asha, 1, new(MarkStatus.Medical, null))).Error!.Message);
        Assert.Equal(SaveMarkAction.NeedsPrincipal, (await Save(Ravi, "Maths", _bina, 0, new(MarkStatus.Retest, 5000))).Error!.Message);
        Assert.Equal(SaveMarkAction.NeedsReason, (await Save(Principal, "Maths", _asha, 1, new(MarkStatus.Scored, 6000, 200, " "))).Error!.Message);
        Assert.Equal("The maximum is 80.", (await Save(Principal, "Maths", _asha, 1, new(MarkStatus.Scored, 7900, 200, "Kind"))).Error!.Message);

        Assert.Equal(2, (await Save(Principal, "Maths", _asha, 1, new(MarkStatus.Scored, 6000, 200, "Rain on the day"))).Value);
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'mark' AND reason = 'Rain on the day' AND new_json LIKE '%\"grace\":\"2\"%';"));

        // A teacher cannot change a line the principal gave grace marks to, or a medical paper.
        Assert.Equal(MarksStore.PrincipalOnly, (await Save(Ravi, "Maths", _asha, 2, new(MarkStatus.Scored, 6500))).Error!.Message);
        Assert.True((await Save(Principal, "Maths", _bina, 0, new(MarkStatus.Medical, null))).IsSuccess);
        Assert.Equal(MarksStore.PrincipalOnly, (await Save(Ravi, "Maths", _bina, 1, new(MarkStatus.Absent, null))).Error!.Message);
        Assert.Equal(Principal.Id, _pc.Read<long>("SELECT medical_approved_by FROM mark WHERE enrolment_id = 902;"));

        _pc.Execute($"INSERT INTO final_result (enrolment_id, outcome, suggestion, detail_json, finalised_at, created_at, created_by) VALUES (901, 'PASS', 'PROMOTE', '{{}}', '2026-04-02T09:00:00Z', {By});");
        Assert.Equal(MarksStore.Finalised, (await Save(Principal, "Maths", _asha, 2, new(MarkStatus.Scored, 6500))).Error!.Message);
    }

    // TEST-156
    [Fact]
    public async Task A_teacher_enters_marks_only_for_their_own_subject_and_section_and_optional_subjects_list_only_those_who_chose_them()
    {
        // Ravi takes Maths in this section. Hindi is not his, and Tara, the class teacher with no subject listed, gets no marks.
        Assert.Equal(AppErrorKind.Permission, (await Save(Ravi, "Hindi", _bina, 0, new(MarkStatus.Scored, 5000))).Error!.Kind);
        Assert.Equal(AppErrorKind.Permission, (await Save(Tara, "Maths", _asha, 0, new(MarkStatus.Scored, 5000))).Error!.Kind);
        Assert.False((await Sheet(Tara, "Maths")).IsSuccess);
        Assert.False((await Sheet(Gita, "Maths")).IsSuccess);
        Assert.Equal(0, _pc.Read<long>("SELECT count(*) FROM mark;"));
        Assert.Equal(["Maths"], Choices(Ravi).Exams.Single().Sections.Single(one => one.SectionId == _sectionId).Papers.Select(one => one.Subject));
        Assert.Empty(Choices(Tara).Exams.Single().Sections.Single(one => one.SectionId == _sectionId).Papers);
        Assert.Equal(["Hindi", "Maths"], Choices(Admin).Exams.Single().Sections.Single(one => one.SectionId == _sectionId).Papers.Select(one => one.Subject).Order());

        // An optional subject lists only the students who chose it.
        var hindi = (await Sheet(Principal, "Hindi")).Value;
        Assert.Equal(["Bina"], hindi.Rows.Select(row => row.Name));
        Assert.Equal(MarksStore.NoStudent, (await Save(Principal, "Hindi", _asha, 0, new(MarkStatus.Scored, 5000))).Error!.Message);
        Assert.True((await Save(Principal, "Hindi", _bina, 0, new(MarkStatus.Scored, 5000))).IsSuccess);

        // Remarks: the class teacher and anyone who takes a subject there. Another section's teacher, and the office
        // roles without the right, get nothing.
        var remark = new RemarkAction(_store);
        Assert.Equal(1, (await remark.RunAsync(Tara, _exam, _sectionId, _asha, 0, "  Works  hard ")).Value);
        Assert.Equal("Works hard", (await new ReadRemarksAction(_store).RunAsync(Tara, _exam, _sectionId)).Value.Rows[0].Remark);
        Assert.True((await remark.RunAsync(Ravi, _exam, _sectionId, _bina, 0, "Quiet")).IsSuccess);
        Assert.Equal(RemarkAction.TooLong, (await remark.RunAsync(Tara, _exam, _sectionId, _bina, 0, new string('x', 301))).Error!.Message);
        Assert.Equal(0, (await remark.RunAsync(Tara, _exam, _sectionId, _asha, 1, "")).Value);
        Assert.Equal(AppErrorKind.Permission, (await remark.RunAsync(new CurrentUser(70, "Rita", Role.Receptionist), _exam, _sectionId, _asha, 0, "x")).Error!.Kind);

        // Activity grades: the class teacher and the teacher of that activity. The grade must be one of the school's grades.
        var activity = new ActivityGradeAction(_store);
        Assert.Equal(1, (await activity.RunAsync(Tara, _exam, 803, _sectionId, _asha, 0, "A1")).Value);
        Assert.Equal(MarksStore.BadGrade, (await activity.RunAsync(Gita, _exam, 803, _sectionId, _bina, 0, "Z9")).Error!.Message);
        Assert.True((await activity.RunAsync(Gita, _exam, 803, _sectionId, _bina, 0, "b1")).IsSuccess);
        Assert.Equal(AppErrorKind.Permission, (await activity.RunAsync(Ravi, _exam, 803, _sectionId, _bina, 0, "A1")).Error!.Kind);
        Assert.Equal(["B1", "A1"], (await new ReadActivityGradesAction(_store).RunAsync(Principal, _exam, 803, _sectionId)).Value.Rows.Select(row => row.Grade).OrderByDescending(grade => grade));
        Assert.Equal(ConcurrentChange.Message, (await activity.RunAsync(Tara, _exam, 803, _sectionId, _asha, 0, "A2")).Error!.Message);
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'activity_grade' AND action = 'ADD' AND new_json LIKE '%Art%' AND new_json LIKE '%Asha%';"));
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'report_remark' AND action = 'REMOVE';"));

        // The next action after the principal switches teacher logins off is refused.
        _pc.Execute("UPDATE app_setting SET value = 'OFF' WHERE key = 'security.teacher_logins';");
        Assert.Equal(TeacherScope.LoginsOff, (await Save(Ravi, "Maths", _asha, 0, new(MarkStatus.Scored, 5000))).Error!.Message);
        Assert.Equal(TeacherScope.LoginsOff, (await new ReadMarkChoicesAction(_store).RunAsync(Ravi)).Error!.Message);
    }
}
