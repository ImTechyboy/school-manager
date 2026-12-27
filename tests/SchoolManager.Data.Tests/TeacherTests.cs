using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Data.Repositories;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-136, TEST-137 and the acceptance criteria and edge cases of TASK-053.</summary>
public sealed class TeacherTests : IDisposable
{
    private const string By = "'2026-04-01T09:00:00Z', 1";

    private static readonly CurrentUser Tara = new(81, "Tara", Role.Teacher);
    private static readonly CurrentUser Principal = new(1, "Principal", Role.Principal);

    private readonly TestPc _pc = new("Sunrise School");
    private readonly LoginSchool.Hands _clock = new();
    private readonly TeacherStore _teachers;
    private readonly StudentRepository _students;
    private int _next = 900;

    // Sections 31 and 32 are in the current year. Tara is the class teacher of 31 only. Section 33 is last year's.
    public TeacherTests()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 1, start_date = '2026-04-01', end_date = '2027-03-31'; UPDATE student SET search_text = '-';");
        _pc.Execute($"""
            INSERT INTO academic_year (id, label, start_date, end_date, is_current, created_at, created_by)
            VALUES (9, '2025-26', '2025-04-01', '2026-03-31', 0, {By});
            INSERT INTO staff (id, staff_no, full_name, designation, joined_on, created_at, created_by)
            VALUES (81, 'E81', 'Tara', 'Teacher', '2026-04-01', {By}), (82, 'E82', 'Ravi', 'Teacher', '2026-04-01', {By});
            INSERT INTO app_user (id, username, display_name, role, password_hash, staff_id, created_at, created_by)
            VALUES (81, 'tara', 'Tara', 'TEACHER', 'x', 81, {By}), (82, 'ravi', 'Ravi', 'TEACHER', 'x', 82, {By});
            INSERT INTO class_section (id, academic_year_id, class_level_id, name, class_teacher_id, created_at, created_by)
            VALUES (31, 1, 1, 'Q', 81, {By}), (32, 1, 2, 'Q', NULL, {By}), (33, 9, 1, 'Q', 81, {By});
            UPDATE app_setting SET value = 'ON' WHERE key = 'security.teacher_logins';
            """);
        _teachers = new TeacherStore(_pc.Database, _clock);
        _students = new StudentRepository(_pc.Database, _clock);
    }

    public void Dispose() => _pc.Dispose();

    private void LoginsOff() => _pc.Execute("UPDATE app_setting SET value = 'OFF' WHERE key = 'security.teacher_logins';");

    private long Student(string name, long section, string status = "ACTIVE")
    {
        var id = _next++;
        var left = status == "ACTIVE" ? "NULL" : "'2026-12-01'";
        _pc.Execute($"""
            INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, status, left_on, left_reason, created_at, created_by)
            VALUES ({id}, 'T{id}', '{name}', '{name.ToLowerInvariant()}', '2015-01-01', 'FEMALE', '2026-04-01', '{status}', {left}, {(status == "ACTIVE" ? "NULL" : "'Moved'")}, {By});
            INSERT INTO enrolment (student_id, academic_year_id, class_section_id, joined_on, created_at, created_by)
            VALUES ({id}, 1, {section}, '2026-04-01', {By});
            """);
        return id;
    }

    private Task<Result<StudentList>> List(CurrentUser user, long? section = null) =>
        new ReadStudentsAction(_students).RunAsync(user, new StudentFilter { SectionId = section });

    // TEST-136
    [Fact]
    public async Task A_teacher_gets_nothing_from_another_class_through_every_query()
    {
        var own = Student("Asha Own", 31);
        var other = Student("Asha Other", 32);

        var listed = await List(Tara);
        Assert.Equal([own], listed.Value.Rows.Select(row => row.Id));
        Assert.Empty((await List(Tara, section: 32)).Value.Rows);
        Assert.Equal([own], (await List(Principal, section: 31)).Value.Rows.Select(row => row.Id));

        var profile = new ReadProfileAction(_students);
        Assert.True((await profile.RunAsync(Tara, own)).IsSuccess);
        Assert.False((await profile.RunAsync(Tara, other)).IsSuccess);
        Assert.False((await profile.RunAsync(Tara, other, quick: true)).IsSuccess);

        var sections = (await new ReadStudentsAction(_students).SectionsAsync(Tara)).Value;
        Assert.Equal([31L], sections.Select(one => one.Id));

        var search = new SearchQuery(new SearchRepository(_pc.Database, _clock));
        var found = (await search.RunAsync(Tara, "asha")).Value;
        Assert.Equal([own], found.Students.Rows.Select(row => row.Id));
    }

    // TEST-137
    [Fact]
    public async Task Nothing_sent_to_a_teacher_has_a_fee_or_salary_field()
    {
        Student("Asha Own", 31);
        var home = (await new ReadTeacherHomeAction(_teachers).RunAsync(Tara)).Value;
        var profile = (await new ReadProfileAction(_students).RunAsync(Tara, 900)).Value;

        var names = typeof(TeacherClass).GetProperties().Select(one => one.Name)
            .Concat(typeof(StudentList).GetProperties().Select(one => one.Name))
            .Concat(typeof(StudentRow).GetProperties().Select(one => one.Name));
        Assert.DoesNotContain(names, name => new[] { "Fee", "Salary", "Paise", "Amount", "Due", "Receipt" }.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase)));
        Assert.Single(home);
        Assert.Null(profile.Money);
        Assert.Null(profile.History);
    }

    [Fact]
    public async Task The_home_shows_the_own_classes_with_their_students_and_subjects()
    {
        Student("A", 31);
        Student("B", 31);
        Student("Gone", 31, status: "LEFT");
        Student("C", 32);
        _pc.Execute($"INSERT INTO subject (id, name, created_at, created_by) VALUES (71, 'Maths', {By}); INSERT INTO section_teacher (class_section_id, staff_id, subject_id, created_at, created_by) VALUES (32, 81, 71, {By});");

        var home = (await new ReadTeacherHomeAction(_teachers).RunAsync(Tara)).Value;

        Assert.Equal([31L, 32L], home.Select(one => one.SectionId));
        Assert.Equal((2, true), (home[0].Students, home[0].IsClassTeacher));
        Assert.Equal((1, false, "Maths"), (home[1].Students, home[1].IsClassTeacher, Assert.Single(home[1].Subjects)));
    }

    // The acceptance criterion: switching teacher logins off stops them at the next action.
    [Fact]
    public async Task Switching_teacher_logins_off_stops_a_teacher_at_the_next_action()
    {
        var own = Student("Asha Own", 31);
        Assert.True((await new ReadTeacherHomeAction(_teachers).RunAsync(Tara)).IsSuccess);
        var search = new SearchQuery(new SearchRepository(_pc.Database, _clock));

        LoginsOff();

        Assert.Equal(TeacherScope.LoginsOff, (await new ReadTeacherHomeAction(_teachers).RunAsync(Tara)).Error!.Message);
        Assert.Equal(AppErrorKind.Permission, (await List(Tara)).Error!.Kind);
        Assert.False((await new ReadStudentsAction(_students).SectionsAsync(Tara)).IsSuccess);
        Assert.False((await new ReadProfileAction(_students).RunAsync(Tara, own)).IsSuccess);
        Assert.False((await search.RunAsync(Tara, "asha")).IsSuccess);

        // The office is not stopped.
        Assert.True((await List(Principal)).IsSuccess);
    }

    // Edge cases: no class, moved during the year, and a past year's class.
    [Fact]
    public async Task A_teacher_with_no_class_a_moved_teacher_and_a_past_class()
    {
        var ravi = new CurrentUser(82, "Ravi", Role.Teacher);
        Assert.Empty((await new ReadTeacherHomeAction(_teachers).RunAsync(ravi)).Value);
        Assert.Empty((await List(ravi)).Value.Rows);

        // Tara's section 33 is last year's, so only 31 is hers.
        Assert.Equal([31L], (await new ReadTeacherHomeAction(_teachers).RunAsync(Tara)).Value.Select(one => one.SectionId));

        var set = new SetClassTeacherAction(_teachers);
        var version = _teachers.ReadTeachers().Value.Sections.Single(one => one.SectionId == 31).Version;
        Assert.True((await set.RunAsync(Principal, 31, version, 82)).IsSuccess);

        Assert.Empty((await new ReadTeacherHomeAction(_teachers).RunAsync(Tara)).Value);
        Assert.Equal([31L], (await new ReadTeacherHomeAction(_teachers).RunAsync(ravi)).Value.Select(one => one.SectionId));
    }

    [Fact]
    public async Task Only_the_principal_gives_classes_and_each_change_is_in_the_history()
    {
        var version = _teachers.ReadTeachers().Value.Sections.Single(one => one.SectionId == 32).Version;
        _pc.Execute("INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (90, 'adm', 'Adm', 'ADMIN', 'x', '2026-04-01T09:00:00Z', 1);");

        foreach (var user in new[] { Tara, new CurrentUser(90, "Adm", Role.Admin), new CurrentUser(91, "Acc", Role.Accountant) })
        {
            Assert.Equal(AppErrorKind.Permission, (await new SetClassTeacherAction(_teachers).RunAsync(user, 32, version, 81)).Error!.Kind);
            Assert.False((await new AddSectionTeacherAction(_teachers).RunAsync(user, 32, 81, null)).IsSuccess);
            Assert.False((await new ReadTeacherSetupAction(_teachers).RunAsync(user)).IsSuccess);
        }

        Assert.True((await new SetClassTeacherAction(_teachers).RunAsync(Principal, 32, version, 81)).IsSuccess);
        Assert.True((await new AddSectionTeacherAction(_teachers).RunAsync(Principal, 31, 82, null)).IsSuccess);
        var added = _teachers.ReadTeachers().Value.Sections.Single(one => one.SectionId == 31).Teachers.Single();
        Assert.True((await new RemoveSectionTeacherAction(_teachers).RunAsync(Principal, added.Id)).IsSuccess);

        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'class_section' AND action = 'CLASS_TEACHER';"));
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'section_teacher' AND action = 'ADD';"));
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'section_teacher' AND action = 'REMOVE';"));
    }

    // BUG-256 and BUG-262.
    [Fact]
    public async Task A_class_teacher_who_left_is_still_named_and_the_history_has_names()
    {
        var version = _teachers.ReadTeachers().Value.Sections.Single(one => one.SectionId == 31).Version;
        _pc.Execute("UPDATE staff SET left_on = '2026-06-01' WHERE id = 81;");

        var setup = _teachers.ReadTeachers().Value;

        Assert.True(setup.Staff.Single(one => one.Id == 81).Left);
        Assert.Equal(81, setup.Sections.Single(one => one.SectionId == 31).ClassTeacherId);

        // The principal can still take the section from the teacher who left.
        Assert.True((await new SetClassTeacherAction(_teachers).RunAsync(Principal, 31, version, 82)).IsSuccess);
        Assert.Equal(
            "{\"section\":\"Class 1 Q\",\"classTeacher\":\"Tara\"}",
            _pc.Read<string>("SELECT old_json FROM audit_log WHERE entity = 'class_section' AND action = 'CLASS_TEACHER';").Replace("Nursery", "Class 1", StringComparison.Ordinal));
        Assert.Contains("\"classTeacher\":\"Ravi\"", _pc.Read<string>("SELECT new_json FROM audit_log WHERE action = 'CLASS_TEACHER';"));

        _pc.Execute($"INSERT INTO subject (id, name, created_at, created_by) VALUES (71, 'Maths', {By});");
        Assert.False((await new AddSectionTeacherAction(_teachers).RunAsync(Principal, 32, 82, 71)).IsSuccess);
    }

    [Fact]
    public async Task Wrong_choices_are_refused()
    {
        var setup = _teachers.ReadTeachers().Value;
        var version = setup.Sections.Single(one => one.SectionId == 32).Version;
        _pc.Execute("UPDATE staff SET left_on = '2026-06-01' WHERE id = 82;");

        Assert.Equal(ConcurrentChange.Message, (await new SetClassTeacherAction(_teachers).RunAsync(Principal, 32, version + 5, 81)).Error!.Message);
        Assert.Equal(ConcurrentChange.Message, (await new SetClassTeacherAction(_teachers).RunAsync(Principal, 33, 1, 81)).Error!.Message);
        Assert.False((await new SetClassTeacherAction(_teachers).RunAsync(Principal, 32, version, 82)).IsSuccess);
        Assert.False((await new AddSectionTeacherAction(_teachers).RunAsync(Principal, 32, 82, null)).IsSuccess);
        Assert.False((await new AddSectionTeacherAction(_teachers).RunAsync(Principal, 32, 81, 9999)).IsSuccess);
        Assert.True((await new AddSectionTeacherAction(_teachers).RunAsync(Principal, 32, 81, null)).IsSuccess);
        Assert.Equal("This teacher already has it.", (await new AddSectionTeacherAction(_teachers).RunAsync(Principal, 32, 81, null)).Error!.Message);
        Assert.True(_teachers.ReadTeachers().Value.Staff.Single(one => one.Id == 82).Left);
    }
}
