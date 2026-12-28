using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Attendance;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>The monthly register (UI-26), the low attendance list and the Attendance tab of a profile (TASK-055, TEST-141).</summary>
public sealed class AttendanceReportsTests : IDisposable
{
    private const string By = "'2026-04-01T09:00:00Z', 1";

    private static readonly CurrentUser Principal = new(1, "Principal", Role.Principal);
    private static readonly CurrentUser Admin = new(2, "Admin", Role.Admin);
    private static readonly CurrentUser Receptionist = new(3, "Rita", Role.Receptionist);

    private readonly TestPc _pc = new("Sunrise School");
    private readonly LoginSchool.Hands _clock = new() { UtcNow = new DateTimeOffset(2026, 8, 5, 12, 0, 0, TimeSpan.Zero) };
    private readonly AttendanceStore _store;
    private readonly AttendanceReportsAction _reports;
    private readonly List<long> _students = [];
    private int _next = 900;

    public AttendanceReportsTests()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 1, start_date = '2026-04-01', end_date = '2027-03-31'; UPDATE student SET search_text = '-';");
        _pc.Execute($"""
            INSERT INTO class_section (id, academic_year_id, class_level_id, name, created_at, created_by)
            VALUES (31, 1, 1, 'Q', {By}), (32, 1, 2, 'Q', {By});
            """);
        _store = new AttendanceStore(_pc.Database, _clock);
        _reports = new AttendanceReportsAction(new ReportRepository(_pc.Database, _clock), _store);
    }

    public void Dispose() => _pc.Dispose();

    private long Student(string name, long section = 31, string joined = "2026-04-01", string? left = null)
    {
        var id = _next++;
        _pc.Execute($"""
            INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, status, created_at, created_by)
            VALUES ({id}, 'T{id}', '{name}', '{name.ToLowerInvariant()}', '2015-01-01', 'FEMALE', '2026-04-01', 'ACTIVE', {By});
            INSERT INTO enrolment (id, student_id, academic_year_id, class_section_id, roll_no, joined_on, left_on, created_at, created_by)
            VALUES ({id}, {id}, 1, {section}, {_students.Count + 1}, '{joined}', {(left is null ? "NULL" : $"'{left}'")}, {By});
            """);
        _students.Add(id);
        return id;
    }

    // Saves the section's register for a day, a mark for each student by the rule.
    private async Task Save(DateOnly day, Func<long, AttendanceStatus> mark, long section = 31)
    {
        var sheet = (await new ReadAttendanceAction(_store, _clock).RunAsync(Principal, section, day)).Value;
        var saved = await new MarkAttendanceAction(_store, _clock).RunAsync(
            Principal, section, day, sheet.Version, sheet.Students.Select(one => new AttendanceMark(one.EnrolmentId, mark(one.EnrolmentId))).ToList(), null);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
    }

    private async Task<ReportTable> Register(int month, long? classId = null, long? sectionId = 31, CurrentUser? user = null)
    {
        var made = await _reports.RunAsync(user ?? Principal, new ReportRequest(ReportKind.MonthlyRegister, ReportPeriod.Month(new DateOnly(2026, 8, 1)), classId, sectionId, month));
        Assert.True(made.IsSuccess, made.Error?.Message);
        return made.Value;
    }

    private static string Text(ReportRow row, int at) => ReportTable.Words(row.Cells[at]);

    // TEST-141: 60 students and 31 days, each mark in its day, and the totals are right.
    [Fact]
    public async Task A_register_of_60_students_and_31_days_has_each_mark_and_right_totals()
    {
        for (var at = 1; at <= 60; at++)
        {
            Student($"Student {at:00}");
        }

        var july = Enumerable.Range(1, 31).Select(day => new DateOnly(2026, 7, day)).Where(day => day.DayOfWeek != DayOfWeek.Sunday).ToList();

        foreach (var day in july)
        {
            // The first student is absent on the first 10 school days, the second is late every school day, the third has leave on one.
            var at = july.IndexOf(day);
            await Save(day, id => id == _students[0] && at < 10 ? AttendanceStatus.Absent
                : id == _students[1] ? AttendanceStatus.Late
                : id == _students[2] && at == 3 ? AttendanceStatus.Leave
                : AttendanceStatus.Present);
        }

        var table = await Register(7);

        // Roll, name, 31 days and the six totals.
        Assert.Equal(2 + 31 + 6, table.Columns.Count);
        Assert.Equal(60, table.Rows.Count);
        var first = table.Rows[0];
        var totals = 2 + 31;

        // July 2026 has 27 school days: 31 days and four Sundays. The first student is absent on the first 10 of them.
        Assert.Equal("A", Text(first, 2));
        Assert.Equal("-", Text(first, 2 + 4));
        Assert.Equal("A", Text(first, 2 + 10));
        Assert.Equal("P", Text(first, 2 + 12));
        Assert.Equal(new[] { "17", "10", "0", "0", "0", "63%" }, Enumerable.Range(totals, 6).Select(at => Text(first, at)));
        Assert.Equal(new[] { "0", "0", "27", "0", "0", "100%" }, Enumerable.Range(totals, 6).Select(at => Text(table.Rows[1], at)));
        Assert.Equal("L", Text(table.Rows[1], 2));
        Assert.Equal("V", Text(table.Rows[2], 2 + 3));
        Assert.Equal(new[] { "26", "0", "0", "0", "1", "96%" }, Enumerable.Range(totals, 6).Select(at => Text(table.Rows[2], at)));

        // The totals row adds the days of each kind over all students.
        int Total(int at) => Convert.ToInt32(table.Totals[at], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(17 + 26 + 57 * 27, Total(totals));
        Assert.Equal(10, Total(totals + 1));
        Assert.Equal(27, Total(totals + 2));
        Assert.Equal(1, Total(totals + 4));
        Assert.Contains("60 students", table.Notes);

        // The word "Total" does not stand in the narrow Roll column of one section, which breaks it (BUG-413).
        Assert.Equal("Total", table.Totals[table.Columns.Select((column, at) => (column, at)).First(pair => pair.column.Heading == "Student").at]);
        Assert.Null(table.Totals[0]);

        // A holiday added on a day that is marked takes the day out of the totals, and it shows a dash (BUG-411).
        _pc.Execute($"INSERT INTO holiday (name, from_date, to_date, applies_to, created_at, created_by) VALUES ('Fair', '2026-07-13', '2026-07-13', 'STUDENTS', {By});");
        var holiday = await Register(7);
        Assert.Equal("-", Text(holiday.Rows[0], 2 + 12));
        Assert.Equal("16", Text(holiday.Rows[0], totals));
        Assert.Equal("26", Text(holiday.Rows[1], totals + 2));
        Assert.Equal("100%", Text(holiday.Rows[1], totals + 5));
    }

    // The edge cases of the ticket: a class with no marks, a student who joined or left in the month, and February.
    [Fact]
    public async Task A_class_with_no_marks_a_joiner_a_leaver_and_February_are_shown_right()
    {
        var steady = Student("Asha");
        Student("Bina", joined: "2026-08-03");
        Student("Chitra", left: "2026-08-04");
        Student("Dev", 32);
        _clock.UtcNow = new DateTimeOffset(2026, 8, 7, 12, 0, 0, TimeSpan.Zero);

        // Nothing is marked yet: everyone is listed, with nothing in the days, and the page says so.
        var empty = await Register(8);
        Assert.Equal(3, empty.Rows.Count);
        Assert.Contains("Nothing was marked this month.", empty.Notes);
        Assert.Equal(string.Empty, Text(empty.Rows[0], 2 + 3));

        foreach (var day in new[] { new DateOnly(2026, 8, 3), new DateOnly(2026, 8, 4), new DateOnly(2026, 8, 5) })
        {
            await Save(day, id => id == steady && day.Day == 4 ? AttendanceStatus.Absent : AttendanceStatus.Present);
        }

        var table = await Register(8);
        var rows = table.Rows.ToDictionary(row => Text(row, 1));
        var days = 2;

        // Asha is marked on 3, 4 and 5 August. 1 and 2 August have no mark, as they were not saved.
        Assert.Equal("P", Text(rows["Asha"], days + 2));
        Assert.Equal("A", Text(rows["Asha"], days + 3));
        Assert.Equal("67%", Text(rows["Asha"], days + 31 + 5));

        // Bina joined on 3 August, so 1 and 2 August stay empty. Chitra left on 4 August, so nothing after it.
        Assert.Equal(string.Empty, Text(rows["Bina"], days));
        Assert.Equal("P", Text(rows["Bina"], days + 2));
        Assert.Equal("P", Text(rows["Chitra"], days + 3));
        Assert.Equal(string.Empty, Text(rows["Chitra"], days + 4));
        Assert.Equal("100%", Text(rows["Chitra"], days + 31 + 5));

        // Another section with no marks is a table of its own, and every student is on the list of the class.
        var other = await Register(8, sectionId: 32);
        Assert.Single(other.Rows);
        Assert.Contains("Nothing was marked this month.", other.Notes);
        var everyone = (await Register(8, sectionId: null)).Rows.Select(row => Text(row, 2)).ToList();
        Assert.All(new[] { "Asha", "Bina", "Chitra", "Dev" }, name => Assert.Contains(name, everyone));

        // February has its own number of days, also in a leap year.
        _clock.UtcNow = new DateTimeOffset(2027, 3, 5, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(2 + 28 + 6, (await Register(2)).Columns.Count);
        _clock.UtcNow = new DateTimeOffset(2028, 3, 5, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(2 + 29 + 6, (await Register(2)).Columns.Count);
    }

    // Students below 75% of the school days of a period, the lowest first, with the parent to call.
    [Fact]
    public async Task The_low_attendance_list_has_the_students_below_75_percent_lowest_first()
    {
        var low = Student("Asha");
        var lower = Student("Bina");
        Student("Chitra");
        Student("Dev", 32);
        _pc.Execute($"INSERT INTO guardian (student_id, relation, full_name, phone, is_primary, created_at, created_by) VALUES ({low}, 'FATHER', 'Mohan', '9876543210', 1, {By});");

        // Five school days of August: Asha is present on three (60%), Bina on one (20%), the others on all.
        var days = new[] { 3, 4, 5, 6, 7 }.Select(day => new DateOnly(2026, 8, day)).ToList();
        _clock.UtcNow = new DateTimeOffset(2026, 8, 8, 12, 0, 0, TimeSpan.Zero);

        foreach (var day in days)
        {
            var at = days.IndexOf(day);
            await Save(day, id => id == low && at >= 3 ? AttendanceStatus.Absent : id == lower && at >= 1 ? AttendanceStatus.Absent : AttendanceStatus.Present);
            await Save(day, _ => AttendanceStatus.Present, section: 32);
        }

        var request = new ReportRequest(ReportKind.LowAttendance, new ReportPeriod(new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31)));
        var made = (await _reports.RunAsync(Principal, request)).Value;

        Assert.Equal(["Bina", "Asha"], made.Rows.Select(row => Text(row, 2)));
        // One decimal place, so that a student just under the limit is not shown as 75% on a list of those below it.
        Assert.Equal("20.0%", Text(made.Rows[0], 5));
        Assert.Equal("60.0%", Text(made.Rows[1], 5));
        Assert.Equal("5", Text(made.Rows[1], 3));
        Assert.Equal("2", Text(made.Rows[1], 4));
        Assert.Equal("Mohan", Text(made.Rows[1], 6));
        Assert.Equal("9876543210", Text(made.Rows[1], 7));
        Assert.Contains("2 students", made.Notes);

        // One class only, and nobody when the period has no marks.
        Assert.Empty((await _reports.RunAsync(Admin, request with { ClassId = 2 })).Value.Rows);

        // 38 present days of 51 is 74.51%: below 75 although it rounds to 75 (BUG-405).
        var calendar = new SchoolCalendar([7], []);
        var lowDays = Enumerable.Range(0, 200).Select(at => new DateOnly(2026, 4, 1).AddDays(at)).Where(day => day.DayOfWeek != DayOfWeek.Sunday).Take(51).ToList();
        var marks = lowDays.Select((day, at) => new DayMark(day, at < 38 ? AttendanceStatus.Present : AttendanceStatus.Absent)).ToList();
        Assert.Equal(75, AttendancePercent.Of(marks, calendar));
        Assert.True(AttendancePercent.Below(marks, calendar, 75));
        Assert.False(AttendancePercent.Below(marks.Take(38), calendar, 75));
        Assert.Empty((await _reports.RunAsync(Principal, new ReportRequest(ReportKind.LowAttendance, new ReportPeriod(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30))))).Value.Rows);

        // The list itself: a student with 38 of 51 school days is on it as 74.5%, not as 75% (BUG-415).
        var near = Student("Esha");

        foreach (var (day, at) in lowDays.Select((day, at) => (day, at)))
        {
            await Save(day, id => id == near && at >= 38 ? AttendanceStatus.Absent : AttendanceStatus.Present);
        }

        var nearly = (await _reports.RunAsync(Principal, new ReportRequest(ReportKind.LowAttendance, new ReportPeriod(lowDays[0], lowDays[^1])))).Value;
        Assert.Equal(["Esha"], nearly.Rows.Select(row => Text(row, 2)));
        Assert.Equal(("51", "13", "74.5%"), (Text(nearly.Rows[0], 3), Text(nearly.Rows[0], 4), Text(nearly.Rows[0], 5)));
    }

    // Only the principal and an admin export student attendance (REQ-75), and the pages need no more than that.
    [Fact]
    public async Task Only_who_may_export_attendance_gets_the_reports()
    {
        Student("Asha");
        Assert.Contains(ReportList.For(Role.Principal), report => report.Kind == ReportKind.MonthlyRegister);
        Assert.Contains(ReportList.For(Role.Admin), report => report.Kind == ReportKind.LowAttendance);
        Assert.DoesNotContain(ReportList.For(Role.Accountant), report => report.Group == ReportList.Attendance);
        Assert.DoesNotContain(ReportList.For(Role.Teacher), report => report.Group == ReportList.Attendance);

        var refused = await _reports.RunAsync(Receptionist, new ReportRequest(ReportKind.MonthlyRegister, ReportPeriod.Month(new DateOnly(2026, 8, 1)), Month: 8));
        Assert.Equal(AppErrorKind.Permission, refused.Error!.Kind);
        Assert.True((await _reports.RunAsync(Admin, new ReportRequest(ReportKind.MonthlyRegister, ReportPeriod.Month(new DateOnly(2026, 8, 1)), Month: 8))).IsSuccess);
    }

    // UI-11: the Attendance tab has the year, the months and the days absent.
    [Fact]
    public async Task The_profile_shows_the_percent_the_months_and_the_days_absent()
    {
        var asha = Student("Asha");
        _clock.UtcNow = new DateTimeOffset(2026, 8, 7, 12, 0, 0, TimeSpan.Zero);
        var july = new[] { 1, 2, 3, 4 }.Select(day => new DateOnly(2026, 7, day)).ToList();
        var august = new[] { 3, 4 }.Select(day => new DateOnly(2026, 8, day)).ToList();

        foreach (var day in july.Concat(august))
        {
            await Save(day, _ => day.Day == 2 && day.Month == 7 ? AttendanceStatus.Absent : day.Day == 3 && day.Month == 7 ? AttendanceStatus.HalfDay : AttendanceStatus.Present);
        }

        var read = new ReadStudentAttendanceAction(_store);
        var years = (await read.RunAsync(Principal, asha)).Value;
        var year = Assert.Single(years);

        // Six school days: 4 present, 1 half day, 1 absent is 4.5 of 6, 75%.
        Assert.Equal(("2026-27", 75), (year.Year, year.Percent));
        Assert.Equal(new[] { 4, 0, 1, 1, 0 }, new[] { year.Present, year.Late, year.HalfDay, year.Absent, year.Leave });
        Assert.Equal(["July 2026", "August 2026"], year.Months.Select(month => month.Name));
        Assert.Equal(new[] { 63, 100 }, year.Months.Select(month => month.Percent ?? -1));
        Assert.Equal([new DateOnly(2026, 7, 2)], year.AbsentOn);
        Assert.Equal(AppErrorKind.Permission, (await read.RunAsync(new CurrentUser(9, "Gita", Role.Accountant), asha)).Error!.Kind);

        // A teacher reads only the students of their own classes, and not while teacher logins are off (BUG-401).
        _pc.Execute($"""
            INSERT INTO staff (id, staff_no, full_name, designation, joined_on, created_at, created_by)
            VALUES (81, 'E81', 'Tara', 'Teacher', '2026-04-01', {By}), (82, 'E82', 'Ravi', 'Teacher', '2026-04-01', {By});
            INSERT INTO app_user (id, username, display_name, role, password_hash, staff_id, created_at, created_by)
            VALUES (81, 'tara', 'Tara', 'TEACHER', 'x', 81, {By}), (82, 'ravi', 'Ravi', 'TEACHER', 'x', 82, {By});
            UPDATE class_section SET class_teacher_id = 81 WHERE id = 31;
            UPDATE app_setting SET value = 'ON' WHERE key = 'security.teacher_logins';
            """);
        var tara = new CurrentUser(81, "Tara", Role.Teacher);
        var ravi = new CurrentUser(82, "Ravi", Role.Teacher);
        Assert.Single((await read.RunAsync(tara, asha)).Value);
        Assert.Equal("This student was not found.", (await read.RunAsync(ravi, asha)).Error!.Message);
        _pc.Execute("UPDATE app_setting SET value = 'OFF' WHERE key = 'security.teacher_logins';");
        Assert.Equal(TeacherScope.LoginsOff, (await read.RunAsync(tara, asha)).Error!.Message);
    }
}
