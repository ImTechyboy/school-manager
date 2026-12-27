using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Exams;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-153, TEST-154 on a real database, and the acceptance criteria and edge cases of TASK-061.</summary>
public sealed class ExamTests : IDisposable
{
    private const string By = "'2026-04-01T09:00:00Z', 1";

    private static readonly CurrentUser Principal = new(1, "Principal", Role.Principal);
    private static readonly CurrentUser Admin = new(2, "Admin", Role.Admin);
    private static readonly CurrentUser Tara = new(81, "Tara", Role.Teacher);

    private readonly TestPc _pc = new("Sunrise School");
    private readonly LoginSchool.Hands _clock = new();
    private readonly ExamStore _store;
    private readonly long _level;
    private readonly long _maths;
    private readonly long _science;

    public ExamTests()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 1, start_date = '2026-04-01', end_date = '2027-03-31';");
        _pc.Execute($"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (2, 'adm', 'Admin', 'ADMIN', 'x', {By});");
        _level = _pc.Read<long>("SELECT min(id) FROM class_level;");
        _pc.Execute($"""
            INSERT INTO subject (id, name, kind, created_at, created_by) VALUES (801, 'Maths', 'MAIN', {By}), (802, 'Science', 'MAIN', {By}), (803, 'Art', 'ACTIVITY', {By});
            INSERT INTO class_subject (id, academic_year_id, class_level_id, subject_id, created_at, created_by)
            SELECT 801, 1, {_level}, 801, {By} UNION ALL SELECT 802, 1, {_level}, 802, {By} UNION ALL SELECT 803, 1, {_level}, 803, {By};
            """);
        (_maths, _science) = (801, 802);
        _store = new ExamStore(_pc.Database, _clock);
    }

    public void Dispose() => _pc.Dispose();

    private Task<Result> Add(string name, CurrentUser? user = null) => new AddExamAction(_store).RunAsync(user ?? Principal, name);

    private ExamSetup Setup() => new ReadExamSetupAction(_store).RunAsync(Principal).Result.Value;

    private Task<Result> Save(long exam, int share, long version = 0, int max = 8000, int pass = 3300, params long[] subjects) =>
        new SaveExamClassAction(_store).RunAsync(
            Principal,
            new SaveExamClass(exam, _level, null, share, version, [.. (subjects.Length == 0 ? [_maths] : subjects).Select(id => new ExamSubjectRow(id, "", max, pass, null))]));

    // TEST-153
    [Fact]
    public async Task Shares_of_90_can_be_saved_but_results_cannot_be_finalised()
    {
        Assert.True((await Add("Half-yearly")).IsSuccess);
        Assert.True((await Add("Final")).IsSuccess);
        var exams = Setup().Exams;
        Assert.True((await Save(exams[0].Id, 40)).IsSuccess);
        Assert.True((await Save(exams[1].Id, 50)).IsSuccess);

        var setup = Setup();
        Assert.Equal(90, setup.Shares.Single(one => one.ClassLevelId == _level).Total);

        var check = new CheckSharesAction(_store);
        var refused = await check.RunAsync(Principal, _level, null);
        Assert.Equal($"{setup.Shares.Single(one => one.ClassLevelId == _level).ClassName} shares total 90%. They must total 100% before results are finalised.", refused.Error!.Message);

        var final = Setup().Exams[1].Classes.Single();
        Assert.True((await Save(exams[1].Id, 60, final.Version)).IsSuccess);
        Assert.True((await check.RunAsync(Principal, _level, null)).IsSuccess);

        // Only the principal finalises.
        Assert.Equal(AppErrorKind.Permission, (await check.RunAsync(Admin, _level, null)).Error!.Kind);
    }

    [Fact]
    public async Task Shares_above_100_a_repeated_name_and_wrong_subjects_are_refused()
    {
        Assert.True((await Add("Half-yearly")).IsSuccess);
        Assert.False((await Add(" half-yearly ")).IsSuccess);
        Assert.Equal(AddExamAction.NoName, (await Add("  ")).Error!.Message);
        Assert.True((await Add("Final")).IsSuccess);
        var exams = Setup().Exams;

        Assert.True((await Save(exams[0].Id, 70)).IsSuccess);
        Assert.Contains("would total 130%", (await Save(exams[1].Id, 60)).Error!.Message);
        Assert.Equal(SaveExamClassAction.BadShare, (await Save(exams[1].Id, 101)).Error!.Message);
        Assert.Equal(SaveExamClassAction.BadMarks, (await Save(exams[1].Id, 10, max: 0)).Error!.Message);
        Assert.Equal(SaveExamClassAction.BadMarks, (await Save(exams[1].Id, 10, max: 5000, pass: 6000)).Error!.Message);
        Assert.Equal(SaveExamClassAction.TwiceSubject, (await Save(exams[1].Id, 10, subjects: [_maths, _maths])).Error!.Message);
        Assert.Equal(SaveExamClassAction.NoSubject, (await new SaveExamClassAction(_store).RunAsync(Principal, new SaveExamClass(exams[1].Id, _level, null, 10, 0, []))).Error!.Message);
        Assert.False((await Save(exams[1].Id, 10, subjects: [803])).IsSuccess);

        // A stale page is not mixed with the newer one.
        Assert.Equal(ConcurrentChange.Message, (await Save(exams[0].Id, 60, version: 99)).Error!.Message);
        Assert.Equal(ConcurrentChange.Message, (await Save(exams[0].Id, 60, version: 0)).Error!.Message);
    }

    [Fact]
    public async Task A_maximum_below_a_mark_already_entered_is_refused_and_so_is_taking_the_exam_away()
    {
        Assert.True((await Add("Half-yearly")).IsSuccess);
        var exam = Setup().Exams.Single();
        Assert.True((await Save(exam.Id, 100, subjects: [_maths, _science])).IsSuccess);
        var saved = Setup().Exams.Single().Classes.Single();
        var subject = _pc.Read<long>($"SELECT id FROM exam_subject WHERE class_subject_id = {_maths};");
        _pc.Execute($"""
            INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, status, created_at, created_by)
            VALUES (950, 'T950', 'Asha', 'asha', '2015-01-01', 'FEMALE', '2026-04-01', 'ACTIVE', {By});
            INSERT INTO class_section (id, academic_year_id, class_level_id, name, created_at, created_by) VALUES (95, 1, {_level}, 'Q', {By});
            INSERT INTO enrolment (id, student_id, academic_year_id, class_section_id, joined_on, created_at, created_by) VALUES (950, 950, 1, 95, '2026-04-01', {By});
            INSERT INTO mark (exam_subject_id, enrolment_id, status, marks_x100, created_at, created_by) VALUES ({subject}, 950, 'SCORED', 7000, {By});
            """);

        Assert.Equal(ExamStore.LowerThanMark, (await Save(exam.Id, 100, saved.Version, max: 6000, subjects: [_maths, _science])).Error!.Message);
        Assert.Equal(ExamStore.HasMarks, (await Save(exam.Id, 100, saved.Version, subjects: [_science])).Error!.Message);
        Assert.True((await Save(exam.Id, 100, saved.Version, max: 7000, subjects: [_maths, _science])).IsSuccess);
        Assert.Equal(ExamStore.HasMarks, (await new RemoveExamAction(_store).RunAsync(Principal, exam.Id, exam.Version)).Error!.Message);
        Assert.Equal(ExamStore.HasMarks, (await new RemoveExamClassAction(_store).RunAsync(Principal, saved.Id, saved.Version + 1)).Error!.Message);
        Assert.Single(Setup().Exams);
    }

    [Fact]
    public async Task A_finalised_class_cannot_be_changed_and_an_exam_without_marks_can_be_removed()
    {
        Assert.True((await Add("Final")).IsSuccess);
        var exam = Setup().Exams.Single();
        Assert.True((await Save(exam.Id, 50)).IsSuccess);
        var saved = Setup().Exams.Single().Classes.Single();
        _pc.Execute("UPDATE exam_class SET is_locked = 1;");

        Assert.Equal(ExamStore.Finalised, (await Save(exam.Id, 40, saved.Version)).Error!.Message);
        Assert.Equal(ExamStore.Finalised, (await new RemoveExamClassAction(_store).RunAsync(Principal, saved.Id, saved.Version)).Error!.Message);
        _pc.Execute("UPDATE exam_class SET is_locked = 0;");
        Assert.True((await new RemoveExamClassAction(_store).RunAsync(Principal, saved.Id, saved.Version)).IsSuccess);
        Assert.True((await new RemoveExamAction(_store).RunAsync(Principal, exam.Id, exam.Version)).IsSuccess);
        Assert.Empty(Setup().Exams);
    }

    [Fact]
    public async Task Only_the_principal_and_an_admin_set_up_exams_and_each_change_is_in_the_history()
    {
        Assert.Equal(AppErrorKind.Permission, (await Add("Final", Tara)).Error!.Kind);
        Assert.False((await new ReadExamSetupAction(_store).RunAsync(Tara)).IsSuccess);
        Assert.False((await new ReadGradeScaleAction(_store).RunAsync(Tara)).IsSuccess);
        Assert.True((await Add("Final", Admin)).IsSuccess);

        var exam = Setup().Exams.Single();
        Assert.True((await new RenameExamAction(_store).RunAsync(Admin, exam.Id, exam.Version, "Final exam")).IsSuccess);
        Assert.Equal(ConcurrentChange.Message, (await new RenameExamAction(_store).RunAsync(Admin, exam.Id, exam.Version, "Again")).Error!.Message);
        Assert.True((await Save(exam.Id, 100)).IsSuccess);
        Assert.True((await Save(exam.Id, 90, Setup().Exams.Single().Classes.Single().Version)).IsSuccess);

        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'exam' AND action = 'ADD' AND user_name = 'Admin';"));
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'exam' AND action = 'EDIT' AND old_json LIKE '%Final%' AND new_json LIKE '%Final exam%';"));
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'exam_class' AND action = 'ADD';"));
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'exam_class' AND action = 'EDIT' AND old_json LIKE '%\"share\":100%' AND new_json LIKE '%\"share\":90%' AND new_json LIKE '%Maths 80 (pass 33)%';"));
    }

    [Fact]
    public async Task The_starter_grades_are_there_and_a_change_is_checked_and_saved_with_a_history_row()
    {
        var read = new ReadGradeScaleAction(_store);
        Assert.Equal(GradeScale.Starter.Select(band => band.Grade), (await read.RunAsync(Principal)).Value.Select(band => band.Grade));

        var save = new SaveGradeScaleAction(_store);
        Assert.Equal(GradeScale.Overlap, (await save.RunAsync(Principal, [new("A", 5000), new("B", 5000), new("C", 0)])).Error!.Message);
        Assert.Equal(GradeScale.NoZero, (await save.RunAsync(Principal, [new("A", 5000)])).Error!.Message);
        Assert.Equal(AppErrorKind.Permission, (await save.RunAsync(Tara, [new("A", 0)])).Error!.Kind);

        Assert.True((await save.RunAsync(Admin, [new("Pass", 3300, " Good  work "), new("Fail", 0)])).IsSuccess);
        var now = (await read.RunAsync(Principal)).Value;
        Assert.Equal(["Pass", "Fail"], now.Select(band => band.Grade));
        Assert.Equal("Good work", now[0].Remark);
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'grade_scale' AND action = 'EDIT' AND old_json LIKE '%A1 from 91%' AND new_json LIKE '%Pass from 33%';"));

        // The same grades again change nothing and add no history row.
        Assert.True((await save.RunAsync(Admin, [new("Pass", 3300, "Good work"), new("Fail", 0)])).IsSuccess);
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'grade_scale';"));
    }
}
