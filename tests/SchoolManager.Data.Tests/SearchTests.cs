using System.Diagnostics;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Data.Repositories;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-117 and TEST-118: the quick search (UI-09, RULE-44).</summary>
public sealed class SearchTests : IDisposable
{
    private const string By = "'2026-04-01T09:00:00Z', 1";

    private readonly TestPc _pc = new("Sunrise School");
    private readonly SearchQuery _search;
    private int _next = 700;

    // Section 31 is the teacher's own, and 32 is not.
    public SearchTests()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 1, start_date = '2026-04-01', end_date = '2027-03-31'; UPDATE student SET search_text = '-';");
        _pc.Execute("UPDATE app_setting SET value = 'ON' WHERE key = 'security.teacher_logins';");
        _pc.Execute($"""
            INSERT INTO staff (id, staff_no, full_name, designation, joined_on, created_at, created_by)
            VALUES (81, 'E81', 'Tara', 'Teacher', '2026-04-01', {By});
            INSERT INTO app_user (id, username, display_name, role, password_hash, staff_id, created_at, created_by)
            VALUES (81, 'tara', 'Tara', 'TEACHER', 'x', 81, {By});
            INSERT INTO class_section (id, academic_year_id, class_level_id, name, class_teacher_id, created_at, created_by)
            VALUES (31, 1, 1, 'Q', 81, {By}), (32, 1, 2, 'Q', NULL, {By});
            """);
        _search = new SearchQuery(new SearchRepository(_pc.Database, new LoginSchool.Hands()));
    }

    public void Dispose() => _pc.Dispose();

    // TEST-117
    [Fact]
    public async Task The_right_student_comes_first()
    {
        var asha = Student("Asha Rao", "S-12", hindi: "आशा राव", phone: "9876500001");
        var natasha = Student("Natasha Mehta", "S-121", phone: "9812000000");
        var rao = Student("Kiran Asha", "S-5", phone: "9876500002");
        var left = Student("Asha Gone", "S-6", status: "LEFT");

        // Names that start with the letters, then a later name, then letters inside a name.
        Assert.Equal([asha, left, rao, natasha], await Ids("ASHA"));
        Assert.Equal([asha], await Ids("  asha   rao "));
        Assert.Equal([asha], await Ids("rao asha"));
        Assert.Equal([asha], await Ids("आशा"));
        Assert.Equal([asha], await Ids("राव"));
        Assert.Equal([asha, natasha], await Ids("s-12"));
        Assert.Equal([asha], await Ids("+91 98765-00001"));
        Assert.Equal([asha, rao], await Ids("98765"));

        var row = (await Find(Role.Principal, "s-12")).Students.Rows[0];
        Assert.Equal(("Asha Rao", "आशा राव", "S-12", "9876500001"), (row.Name, row.NameHindi, row.AdmissionNo, row.Phone));
        Assert.EndsWith(" Q", row.ClassName);
    }

    // BUG-193
    [Fact]
    public async Task The_exact_admission_number_comes_first()
    {
        var name = Student("5th Avenue Asha", "X-1");
        var longer = Student("Binu Shah", "51");
        var exact = Student("Zubin Zed", "5");

        var found = await Ids("5");

        Assert.Equal(exact, found[0]);
        Assert.Equal([name, longer], found[1..].Order());
    }

    // BUG-193: the alphabet would put Abra Das first.
    [Fact]
    public async Task A_word_that_starts_with_the_letters_comes_before_the_rest()
    {
        var inside = Student("Abra Das", "S-1");
        var alsoInside = Student("Vikram Shah", "S-2");
        var starts = Student("Kiran Rao", "S-3");

        Assert.Equal([starts, inside, alsoInside], await Ids("ra"));
    }

    [Fact]
    public async Task What_the_user_types_is_only_text()
    {
        var quote = Student("Mary D'Souza", "X1");
        var odd = Student("Ravi 100%_x", "X2");

        Assert.Equal([quote], await Ids("d'souza"));
        Assert.Equal([odd], await Ids("%"));
        Assert.Equal([odd], await Ids("_"));
        Assert.Empty(await Ids("' OR 1=1 --"));
        Assert.Empty(await Ids("   "));
        Assert.Contains(quote, await Ids("m"));
    }

    [Fact]
    public async Task Eight_are_shown_and_the_rest_are_counted()
    {
        for (var i = 0; i < 11; i++)
        {
            Student($"Zubin {i:00}", $"Z{i}");
        }

        var found = (await Find(Role.Principal, "zubin")).Students;

        Assert.Equal((8, 3), (found.Rows.Count, found.More));
        Assert.Equal("Zubin 00", found.Rows[0].Name);
    }

    [Fact]
    public async Task A_receipt_is_found_by_its_number()
    {
        var student = Student("Asha", "S1");
        Receipt(student, "2025-26/0012", "2025-12-01");
        Receipt(student, "2026-27/0112", "2026-12-02");
        Receipt(student, "2026-27/0012", "2026-12-01");
        Receipt(student, "2026-27/0120", "2026-12-03");

        Assert.Equal(["2026-27/0012", "2025-26/0012", "2026-27/0120", "2026-27/0112"], await Numbers("12"));
        Assert.Equal(["2025-26/0012"], await Numbers("2025-26/0012"));
        Assert.Equal(["2026-27/0012", "2025-26/0012"], await Numbers("0012"));
        Assert.Empty(await Numbers("asha"));
        Assert.Empty(await Numbers("%"));
    }

    // BUG-193
    [Fact]
    public async Task Eight_receipts_are_shown_and_the_rest_are_counted()
    {
        var student = Student("Asha", "S1");

        for (var i = 1; i <= 11; i++)
        {
            Receipt(student, $"2026-27/77{i:00}", "2026-12-01");
        }

        var found = (await Find(Role.Principal, "77")).Receipts;

        Assert.Equal((8, 3), (found.Rows.Count, found.More));
    }

    // TEST-118
    [Theory]
    [InlineData(Role.Principal, 1, 2)]
    [InlineData(Role.Accountant, 1, 2)]
    [InlineData(Role.Admin, 0, 2)]
    [InlineData(Role.AdmissionClerk, 0, 2)]
    [InlineData(Role.Receptionist, 0, 2)]
    [InlineData(Role.Teacher, 0, 1)]
    public async Task Receipts_and_students_follow_the_role(Role role, int receipts, int students)
    {
        var own = Student("Asha 77", "S1", section: 31);
        var other = Student("Asha 77", "S2", section: 32);
        Receipt(own, "2026-27/0077", "2026-12-01");

        var found = await Find(role, "77");

        Assert.Equal(receipts, found.Receipts.Rows.Count);
        Assert.Equal(students == 1 ? [own] : [own, other], found.Students.Rows.Select(row => row.Id));
        Assert.Equal((0, 0), (found.Students.More, found.Receipts.More));
    }

    [Fact]
    public async Task Five_thousand_students_are_searched_quickly()
    {
        _pc.Execute($"""
            WITH RECURSIVE n(i) AS (SELECT 10000 UNION ALL SELECT i + 1 FROM n WHERE i < 14999)
            INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, created_at, created_by)
            SELECT i, 'B' || i, 'Ram ' || i, 'ram ' || i || ' b' || i || ' 98765' || i, '2015-01-01', 'MALE', '2026-04-01', {By} FROM n;
            INSERT INTO enrolment (student_id, academic_year_id, class_section_id, joined_on, created_at, created_by)
            SELECT id, 1, 31, '2026-04-01', {By} FROM student WHERE id >= 10000;
            """);

        foreach (var role in new[] { Role.Principal, Role.Teacher })
        {
            await Find(role, "r");
            var watch = Stopwatch.StartNew();
            var found = await Find(role, "r");
            watch.Stop();

            Assert.True(found.Students.More > 4900);
            // The goal is 0.3 seconds on the Windows 11 PC. A shared machine gets more room.
            Assert.True(watch.ElapsedMilliseconds < 1500, $"{role}: {watch.ElapsedMilliseconds} ms");
        }
    }

    private async Task<SearchResult> Find(Role role, string text)
    {
        var found = await _search.RunAsync(new CurrentUser(role == Role.Teacher ? 81 : 1, "Test", role), text);
        Assert.True(found.IsSuccess, found.Error?.Message);
        return found.Value;
    }

    private async Task<long[]> Ids(string text) =>
        [.. (await Find(Role.Principal, text)).Students.Rows.Select(row => row.Id)];

    private async Task<string[]> Numbers(string text) =>
        [.. (await Find(Role.Principal, text)).Receipts.Rows.Select(row => row.Number)];

    private long Student(
        string name, string number, string? hindi = null, string? phone = null, long section = 31, string status = "ACTIVE")
    {
        var id = _next++;
        var search = $"{name} {hindi} {number} {phone}".ToLowerInvariant().Replace("'", "''", StringComparison.Ordinal);
        var left = status == "LEFT" ? "'2026-12-01', 'Moved'" : "NULL, NULL";
        _pc.Execute($"""
            INSERT INTO student (id, admission_no, full_name, name_hindi, search_text, date_of_birth, gender, admission_date, status, left_on, left_reason, created_at, created_by)
            VALUES ({id}, '{number}', '{name.Replace("'", "''", StringComparison.Ordinal)}', {(hindi is null ? "NULL" : $"'{hindi}'")}, '{search}', '2015-01-01', 'FEMALE', '2026-04-01', '{status}', {left}, {By});
            INSERT INTO enrolment (student_id, academic_year_id, class_section_id, joined_on, created_at, created_by)
            VALUES ({id}, 1, {section}, '2026-04-01', {By});
            """);

        if (phone is not null)
        {
            _pc.Execute($"INSERT INTO guardian (student_id, relation, full_name, phone, is_primary, created_at, created_by) VALUES ({id}, 'FATHER', 'Mohan', '{phone}', 1, {By});");
        }

        return id;
    }

    private void Receipt(long student, string number, string on)
    {
        var id = 7000 + _next++;
        _pc.Execute($"INSERT INTO receipt (id, receipt_no, financial_year_id, academic_year_id, student_id, receipt_date, total_paise, balance_after_paise, mode, split_mode, status, print_snapshot_json, request_id, created_at, created_by) VALUES ({id}, '{number}', 1, 1, {student}, '{on}', 10000, 0, 'CASH', 'A', 'VALID', '{{}}', 'r-{id}', {By});");
    }
}
