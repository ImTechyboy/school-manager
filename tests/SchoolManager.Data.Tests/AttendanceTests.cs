using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Attendance;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-138 and TEST-140, and the acceptance criteria of TASK-054.</summary>
public sealed class AttendanceTests : IDisposable
{
    private const string By = "'2026-04-01T09:00:00Z', 1";

    private static readonly CurrentUser Tara = new(81, "Tara", Role.Teacher);
    private static readonly CurrentUser Ravi = new(82, "Ravi", Role.Teacher);
    private static readonly CurrentUser Principal = new(1, "Principal", Role.Principal);

    // Wednesday 17 June 2026. Sunday is the weekly day off.
    private static readonly DateOnly Today = new(2026, 6, 17);

    private readonly TestPc _pc = new("Sunrise School");
    private readonly LoginSchool.Hands _clock = new() { UtcNow = new DateTimeOffset(2026, 6, 17, 12, 0, 0, TimeSpan.Zero) };
    private readonly AttendanceStore _store;
    private readonly long _asha;
    private readonly long _bina;
    private int _next = 900;

    public AttendanceTests()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 1, start_date = '2026-04-01', end_date = '2027-03-31'; UPDATE student SET search_text = '-';");
        _pc.Execute($"""
            INSERT INTO staff (id, staff_no, full_name, designation, joined_on, created_at, created_by)
            VALUES (81, 'E81', 'Tara', 'Teacher', '2026-04-01', {By}), (82, 'E82', 'Ravi', 'Teacher', '2026-04-01', {By});
            INSERT INTO app_user (id, username, display_name, role, password_hash, staff_id, created_at, created_by)
            VALUES (81, 'tara', 'Tara', 'TEACHER', 'x', 81, {By}), (82, 'ravi', 'Ravi', 'TEACHER', 'x', 82, {By});
            INSERT INTO class_section (id, academic_year_id, class_level_id, name, class_teacher_id, created_at, created_by)
            VALUES (31, 1, 1, 'Q', 81, {By}), (32, 1, 2, 'Q', 82, {By});
            UPDATE app_setting SET value = 'ON' WHERE key = 'security.teacher_logins';
            """);
        _asha = Student("Asha", 31);
        _bina = Student("Bina", 31, joined: "2026-06-16");
        Student("Chitra", 31, left: "2026-06-10");
        Student("Dev", 32);
        _store = new AttendanceStore(_pc.Database, _clock);
    }

    public void Dispose() => _pc.Dispose();

    private long Student(string name, long section, string joined = "2026-04-01", string? left = null)
    {
        var id = _next++;
        _pc.Execute($"""
            INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, status, created_at, created_by)
            VALUES ({id}, 'T{id}', '{name}', '{name.ToLowerInvariant()}', '2015-01-01', 'FEMALE', '2026-04-01', 'ACTIVE', {By});
            INSERT INTO enrolment (id, student_id, academic_year_id, class_section_id, joined_on, left_on, created_at, created_by)
            VALUES ({id}, {id}, 1, {section}, '{joined}', {(left is null ? "NULL" : $"'{left}'")}, {By});
            """);
        return id;
    }

    private Task<Result<AttendanceSheet>> Read(CurrentUser user, DateOnly day, long section = 31) =>
        new ReadAttendanceAction(_store, _clock).RunAsync(user, section, day);

    private async Task<Result> Mark(CurrentUser user, DateOnly day, AttendanceStatus status, string? reason = null, long section = 31)
    {
        var read = await Read(user, day, section);

        if (!read.IsSuccess)
        {
            return Result.Failure(read.Error!);
        }

        var sheet = read.Value;

        return await new MarkAttendanceAction(_store, _clock).RunAsync(
            user, section, day, sheet.Version, sheet.Students.Select(one => new AttendanceMark(one.EnrolmentId, status)).ToList(), reason);
    }

    // TEST-138
    [Fact]
    public async Task A_teacher_corrects_day_0_and_day_7_but_not_day_8_and_the_principal_can_with_a_reason()
    {
        var day7 = Today.AddDays(-7);
        var day8 = Today.AddDays(-8);

        Assert.True((await Mark(Tara, Today, AttendanceStatus.Present)).IsSuccess);
        Assert.True((await Mark(Tara, Today, AttendanceStatus.Absent)).IsSuccess);
        Assert.True((await Mark(Tara, day7, AttendanceStatus.Present)).IsSuccess);
        Assert.True((await Mark(Tara, day7, AttendanceStatus.Late)).IsSuccess);

        var refused = await Mark(Tara, day8, AttendanceStatus.Absent);
        Assert.Equal("This date is more than 7 days old. Ask the principal.", refused.Error!.Message);

        // The principal marks day 8 once without a reason, and then needs one to change it.
        Assert.True((await Mark(Principal, day8, AttendanceStatus.Present)).IsSuccess);
        Assert.False((await Mark(Principal, day8, AttendanceStatus.Absent)).IsSuccess);
        Assert.True((await Mark(Principal, day8, AttendanceStatus.Absent, "Wrong day entered")).IsSuccess);
        Assert.Equal(AttendanceStatus.Absent, (await Read(Principal, day8)).Value.Students[0].Status);

        // Old value, new value, user, time and reason of the correction.
        var row = _pc.Read<string>("SELECT old_json || '|' || new_json || '|' || reason || '|' || user_name FROM audit_log WHERE entity = 'attendance_register' AND reason IS NOT NULL;");
        Assert.Contains("\"present\":2", row);
        Assert.Contains("\"absent\":2", row);
        Assert.Contains("Asha: Present to Absent", row);
        Assert.EndsWith("|Wrong day entered|Principal", row);
        Assert.Equal(3, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'attendance_register' AND action = 'MARK';"));
    }

    // TEST-140
    [Fact]
    public async Task A_future_day_a_holiday_and_a_weekly_day_off_cannot_be_marked()
    {
        Assert.Equal("That day has not come yet.", (await Mark(Principal, Today.AddDays(1), AttendanceStatus.Present)).Error!.Message);
        Assert.Equal("That day is a weekly day off.", (await Mark(Principal, new DateOnly(2026, 6, 14), AttendanceStatus.Present)).Error!.Message);

        _pc.Execute($"INSERT INTO holiday (name, from_date, to_date, applies_to, created_at, created_by) VALUES ('Christmas', '2026-06-17', '2026-06-17', 'BOTH', {By});");
        Assert.Equal("Today is a holiday: Christmas.", (await Mark(Tara, Today, AttendanceStatus.Present)).Error!.Message);
        Assert.Equal(0, _pc.Read<long>("SELECT count(*) FROM attendance_register;"));

        // A holiday for staff only does not stop the students.
        _pc.Execute("UPDATE holiday SET applies_to = 'STAFF';");
        Assert.True((await Mark(Tara, Today, AttendanceStatus.Present)).IsSuccess);
    }

    [Fact]
    public async Task Everyone_starts_present_and_only_students_there_on_the_day_are_listed()
    {
        var sheet = (await Read(Tara, Today)).Value;

        Assert.False(sheet.Marked);
        Assert.Equal(["Asha", "Bina"], sheet.Students.Select(one => one.Name));
        Assert.All(sheet.Students, one => Assert.Equal(AttendanceStatus.Present, one.Status));

        // Bina joined on the 16th and Chitra left on the 10th.
        Assert.Equal(["Asha", "Chitra"], (await Read(Principal, new DateOnly(2026, 6, 10))).Value.Students.Select(one => one.Name));
        Assert.Equal(["Asha"], (await Read(Principal, new DateOnly(2026, 6, 15))).Value.Students.Select(one => one.Name));
    }

    [Fact]
    public async Task A_teacher_marks_only_their_own_class_and_only_while_logins_are_on()
    {
        Assert.Equal(AppErrorKind.Permission, (await Read(Ravi, Today, section: 31)).Error!.Kind);
        Assert.Equal(AppErrorKind.Permission, (await Mark(Ravi, Today, AttendanceStatus.Absent)).Error!.Kind);
        Assert.True((await Mark(Ravi, Today, AttendanceStatus.Absent, section: 32)).IsSuccess);

        _pc.Execute("UPDATE app_setting SET value = 'OFF' WHERE key = 'security.teacher_logins';");
        Assert.Equal(TeacherScope.LoginsOff, (await Read(Tara, Today)).Error!.Message);
        Assert.Equal(TeacherScope.LoginsOff, (await Mark(Tara, Today, AttendanceStatus.Absent)).Error!.Message);
        Assert.True((await Read(Principal, Today)).IsSuccess);

        foreach (var role in new[] { Role.Accountant, Role.AdmissionClerk, Role.Receptionist })
        {
            Assert.False((await Mark(new CurrentUser(70, "Other", role), Today, AttendanceStatus.Present)).IsSuccess);
        }
    }

    [Fact]
    public async Task Two_people_saving_the_same_day_are_not_mixed_up_and_wrong_students_are_refused()
    {
        var first = (await Read(Principal, Today)).Value;
        var action = new MarkAttendanceAction(_store, _clock);
        var all = first.Students.Select(one => new AttendanceMark(one.EnrolmentId, AttendanceStatus.Absent)).ToList();

        Assert.True((await action.RunAsync(Principal, 31, Today, first.Version, all)).IsSuccess);
        Assert.Equal(ConcurrentChange.Message, (await action.RunAsync(Principal, 31, Today, first.Version, all)).Error!.Message);

        var current = (await Read(Principal, Today)).Value;
        Assert.False((await action.RunAsync(Principal, 31, Today, current.Version, [new AttendanceMark(902, AttendanceStatus.Late)])).IsSuccess);
        Assert.False((await action.RunAsync(Principal, 31, Today, current.Version, [all[0], all[0]])).IsSuccess);

        // A student left out of the list keeps the mark they had.
        Assert.True((await action.RunAsync(Principal, 31, Today, current.Version, [new AttendanceMark(_bina, AttendanceStatus.Leave)])).IsSuccess);
        var saved = (await Read(Principal, Today)).Value.Students;
        Assert.Equal([AttendanceStatus.Absent, AttendanceStatus.Leave], saved.Select(one => one.Status));
        Assert.Equal(_asha, saved[0].EnrolmentId);
    }

    [Fact]
    public async Task The_first_save_and_each_correction_add_a_history_row()
    {
        Assert.True((await Mark(Tara, Today, AttendanceStatus.Present)).IsSuccess);
        Assert.True((await Mark(Tara, Today, AttendanceStatus.HalfDay)).IsSuccess);

        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'attendance_register' AND action = 'MARK' AND user_name = 'Tara';"));
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'attendance_register' AND action = 'EDIT' AND old_json IS NOT NULL;"));
        Assert.True(HistoryText.Knows("halfDay"));
    }

    [Fact]
    public async Task The_sheet_says_why_a_day_cannot_be_marked_and_each_person_sees_their_own_sections()
    {
        var sections = new ReadAttendanceSectionsAction(_store);

        Assert.Equal([31L, 32L], (await sections.RunAsync(Principal)).Value.Select(one => one.Id).Where(id => id > 30));
        Assert.Equal([31L], (await sections.RunAsync(Tara)).Value.Select(one => one.Id));
        Assert.False((await sections.RunAsync(new CurrentUser(70, "Other", Role.Accountant))).IsSuccess);

        Assert.Null((await Read(Tara, Today)).Value.Closed);
        Assert.Equal("That day is a weekly day off.", (await Read(Tara, new DateOnly(2026, 6, 14))).Value.Closed);

        var old = Today.AddDays(-8);
        Assert.Equal(AttendanceDay.TooOld, (await Read(Tara, old)).Value.Locked);
        Assert.Null((await Read(Principal, old)).Value.Locked);
        Assert.False((await Read(Principal, old)).Value.NeedsReason);

        Assert.True((await Mark(Principal, old, AttendanceStatus.Present)).IsSuccess);
        Assert.True((await Read(Principal, old)).Value.NeedsReason);
        Assert.False((await Read(Tara, Today)).Value.NeedsReason);
    }

    [Fact]
    public async Task Today_lists_the_classes_not_marked_and_says_nothing_on_a_day_off()
    {
        var today = new ReadAttendanceTodayAction(_store, _clock);

        Assert.Equal(1, (await today.RunAsync(Tara)).Value.Sections);
        Assert.Equal([31L], (await today.RunAsync(Tara)).Value.NotMarked);
        Assert.Contains(32L, (await today.RunAsync(Principal)).Value.NotMarked);

        Assert.True((await Mark(Tara, Today, AttendanceStatus.Present)).IsSuccess);
        Assert.Empty((await today.RunAsync(Tara)).Value.NotMarked);
        Assert.DoesNotContain(31L, (await today.RunAsync(Principal)).Value.NotMarked);

        _pc.Execute($"INSERT INTO holiday (name, from_date, to_date, applies_to, created_at, created_by) VALUES ('Christmas', '2026-06-17', '2026-06-17', 'BOTH', {By});");
        var closed = (await today.RunAsync(Principal)).Value;
        Assert.Equal("Today is a holiday: Christmas.", closed.Closed);
        Assert.Empty(closed.NotMarked);
        Assert.False((await today.RunAsync(new CurrentUser(70, "Other", Role.Accountant))).IsSuccess);
    }

    // BUG-284
    [Fact]
    public async Task A_student_who_changes_section_keeps_the_old_marks_and_never_has_two_marks_on_a_day()
    {
        var action = new MarkAttendanceAction(_store, _clock);
        var first = (await Read(Principal, Today)).Value;
        Assert.True((await action.RunAsync(
            Principal, 31, Today, first.Version,
            [new AttendanceMark(_asha, AttendanceStatus.Absent), new AttendanceMark(_bina, AttendanceStatus.Present)])).IsSuccess);

        _pc.Execute($"UPDATE enrolment SET class_section_id = 32 WHERE id = {_asha};");

        // Asha is still on the register where she was marked, and is not offered again in her new section that day.
        var old = (await Read(Principal, Today)).Value;
        Assert.Equal(["Asha", "Bina"], old.Students.Select(one => one.Name));
        Assert.DoesNotContain("Asha", (await Read(Principal, Today, section: 32)).Value.Students.Select(one => one.Name));

        // Only Bina is corrected. Asha's mark stays.
        Assert.True((await action.RunAsync(Principal, 31, Today, old.Version, [new AttendanceMark(_bina, AttendanceStatus.Late)])).IsSuccess);
        Assert.Equal([AttendanceStatus.Absent, AttendanceStatus.Late], (await Read(Principal, Today)).Value.Students.Select(one => one.Status));
        Assert.Equal(0, _pc.Read<long>("SELECT count(*) FROM (SELECT enrolment_id FROM student_attendance a JOIN attendance_register g ON g.id = a.register_id GROUP BY enrolment_id, g.attendance_date HAVING count(*) > 1);"));

        // The same when the joining date is corrected after marking.
        _pc.Execute($"UPDATE enrolment SET joined_on = '2026-06-18' WHERE id = {_bina};");
        Assert.Equal(["Asha", "Bina"], (await Read(Principal, Today)).Value.Students.Select(one => one.Name));
    }

    // BUG-310
    [Fact]
    public async Task A_class_without_students_is_not_asked_for_and_cannot_be_saved()
    {
        _pc.Execute($"INSERT INTO class_section (id, academic_year_id, class_level_id, name, created_at, created_by) VALUES (33, 1, 1, 'Empty', {By});");

        var notMarked = _store.NotMarked(Today, null).Value;
        Assert.DoesNotContain(33L, notMarked);
        Assert.Contains(31L, notMarked);

        var sheet = (await Read(Principal, Today, section: 33)).Value;
        Assert.Empty(sheet.Students);
        Assert.Equal(AttendanceStore.NoStudents, (await new MarkAttendanceAction(_store, _clock).RunAsync(Principal, 33, Today, sheet.Version, [])).Error!.Message);
        Assert.Equal(0, _pc.Read<long>("SELECT count(*) FROM attendance_register WHERE class_section_id = 33;"));
    }

    [Fact]
    public async Task A_day_before_the_school_year_is_refused_and_saving_nothing_new_adds_no_history()
    {
        _pc.Execute("UPDATE academic_year SET start_date = '2026-06-16' WHERE is_current = 1;");
        Assert.Equal(AttendanceStore.BeforeYear, (await Mark(Principal, new DateOnly(2026, 6, 15), AttendanceStatus.Present)).Error!.Message);

        Assert.True((await Mark(Principal, Today, AttendanceStatus.Absent)).IsSuccess);
        Assert.True((await Mark(Principal, Today, AttendanceStatus.Absent)).IsSuccess);
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'attendance_register';"));
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM attendance_register;"));
    }

    [Fact]
    public async Task The_principal_sees_how_many_are_present_and_the_receptionist_who_is_absent_with_the_parent_to_call()
    {
        _pc.Execute($"INSERT INTO guardian (student_id, relation, full_name, phone, phone_digits, is_primary, created_at, created_by) VALUES ({_asha}, 'MOTHER', 'Meena', '98765 43210', '9876543210', 1, {By});");
        var action = new MarkAttendanceAction(_store, _clock);
        var sheet = (await Read(Principal, Today)).Value;
        Assert.True((await action.RunAsync(Principal, 31, Today, sheet.Version, [new AttendanceMark(_asha, AttendanceStatus.Absent), new AttendanceMark(_bina, AttendanceStatus.HalfDay)])).IsSuccess);

        var today = (await new ReadAttendanceTodayAction(_store, _clock).RunAsync(Principal)).Value;
        Assert.Equal((1, 2), (today.PresentToday, today.MarkedToday));

        var receptionist = new CurrentUser(70, "Rita", Role.Receptionist);
        var absent = (await new ReadAbsentTodayAction(_store, _clock).RunAsync(receptionist)).Value.Single();
        Assert.Equal(("Asha", "Meena", "98765 43210"), (absent.Name, absent.Parent, absent.Phone));
        Assert.False((await new ReadAbsentTodayAction(_store, _clock).RunAsync(Tara)).IsSuccess);
        Assert.False((await new ReadAbsentTodayAction(_store, _clock).RunAsync(new CurrentUser(71, "Acc", Role.Accountant))).IsSuccess);
    }

    [Fact]
    public async Task A_student_who_joins_after_the_class_was_marked_is_stored_on_the_next_save()
    {
        Assert.True((await Mark(Principal, Today, AttendanceStatus.Present)).IsSuccess);
        var before = _pc.Read<long>("SELECT count(*) FROM student_attendance;");
        var late = Student("Esha", 31, joined: "2026-06-17");

        var sheet = (await Read(Principal, Today)).Value;
        Assert.False(sheet.Students.Single(one => one.EnrolmentId == late).Stored);
        Assert.Contains(31L, (await new ReadAttendanceTodayAction(_store, _clock).RunAsync(Principal)).Value.NotMarked);
        Assert.True((await Mark(Principal, Today, AttendanceStatus.Present)).IsSuccess);

        Assert.Equal(before + 1, _pc.Read<long>("SELECT count(*) FROM student_attendance;"));
        Assert.All((await Read(Principal, Today)).Value.Students, one => Assert.True(one.Stored));
    }
}
