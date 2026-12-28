using System.Diagnostics;
using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Fees;
using SchoolManager.Printing.Reports;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TASK-042: a real Excel file, checked and saved in a real database.</summary>
public sealed class ImportTests : FeeTests
{
    private const string Everything = """
        SELECT (SELECT count(*) FROM student) || '|' || (SELECT count(*) FROM guardian) || '|' || (SELECT count(*) FROM enrolment)
            || '|' || (SELECT count(*) FROM charge) || '|' || (SELECT count(*) FROM audit_log)
            || '|' || (SELECT count(*) FROM import_batch) || '|' || (SELECT group_concat(series || next_number) FROM number_series);
        """;

    private static readonly CurrentUser Clerk = new(1, "System", Role.AdmissionClerk);

    private readonly StudentTemplate _sheets = new();

    // TEST-114
    [Fact]
    public async Task Of_200_rows_with_12_mistakes_188_are_ready_and_the_12_have_the_right_reasons()
    {
        await Save(Plan(1, "Tuition", 1000));
        await TryAdmit("2026-04-01");
        _pc.Execute("UPDATE student SET admission_no = 'OLD-7', srn_apaar_id = 'SRN1' WHERE id = (SELECT max(id) FROM student);");
        var rows = Rows(200);
        Dictionary<int, (StudentColumn Column, SheetCell Cell, string Reason)> mistakes = new()
        {
            [5] = (StudentColumn.AdmissionNo, new(""), "Enter the admission number."),
            [20] = (StudentColumn.AdmissionNo, new("OLD-7"), "Admission number OLD-7 is already used in the app by Asha Rao."),
            [30] = (StudentColumn.FullName, new("  "), "Enter the student's name."),
            [40] = (StudentColumn.BirthDate, new("12/25/2016"), "Date of birth: \"12/25/2016\" is not a date the app can read. Type day/month/year, such as 24/12/2016."),
            [50] = (StudentColumn.BirthDate, new("02/04/2026"), "Date of birth cannot be in the future."),
            [60] = (StudentColumn.Gender, new("Boy"), "\"Boy\" is not in the list of genders. Choose Male, Female or Other."),
            [70] = (StudentColumn.Class, new("Class 99"), "\"Class 99\" is not a class with a section in the app. Choose the class from the list."),
            [80] = (StudentColumn.Section, new("Z"), $"{Class(1)} has no section \"Z\". It has "),
            [90] = (StudentColumn.FatherPhone, new("9.8E+09"), "Father's phone: Excel changed the number to 9.8E+09. Type all 10 digits again."),
            [100] = (StudentColumn.FatherPhone, new("98765"), "Father's phone: Enter a 10-digit phone number."),
            [110] = (StudentColumn.PreviousDues, new("3000.50"), "Previous dues: Enter whole rupees only, like 4000."),
            [120] = (StudentColumn.SrnApaarId, new("srn1"), "This SRN or APAAR ID is already used in the app by Asha Rao, admission no. OLD-7."),
        };

        foreach (var (row, mistake) in mistakes)
        {
            rows[row - 2][mistake.Column] = mistake.Cell;
        }

        var before = Rows(Everything);
        var check = await Check(rows);

        Assert.Equal(188, check.Ready.Count);
        Assert.Empty(check.Possible);
        Assert.Equal(mistakes.Keys.Order(), check.Problems.Select(one => one.Row.Number));
        Assert.All(check.Problems, one =>
            Assert.StartsWith(mistakes[one.Row.Number].Reason, Assert.Single(one.Reasons), StringComparison.Ordinal));
        Assert.Equal(before, Rows(Everything));

        Assert.Equal(188, (await Import(check)).Value);
        Assert.Equal(188 + long.Parse(before[0].Split('|')[0], CultureInfo.InvariantCulture), Number("SELECT count(*) FROM student;"));
        Assert.Equal(["STUDENTS|students.xlsx|200|188|12"], Rows("SELECT kind || '|' || file_name || '|' || rows_total || '|' || rows_added || '|' || rows_skipped FROM import_batch;"));
        Assert.Equal(check.File.Sha256, Rows("SELECT file_sha256 FROM import_batch;").Single());

        // Only the 12 are written for staff, and once they are right they come in.
        var corrected = check.Left(false).Select(one => one.Row.Cells.ToDictionary()).ToList();
        var good = Rows(200);

        for (var i = 0; i < corrected.Count; i++)
        {
            corrected[i] = good[check.Left(false)[i].Row.Number - 2];
        }

        var second = await Check(corrected);
        Assert.Equal((12, 0, 0), (second.Ready.Count, second.Possible.Count, second.Problems.Count));
        Assert.Equal(12, (await Import(second)).Value);

        // A row for a section whose results are finalised is a problem row; the other class still comes in (BUG-451).
        _pc.Execute($"INSERT INTO final_result (enrolment_id, outcome, suggestion, detail_json, finalised_at, created_at, created_by) VALUES ((SELECT e.id FROM enrolment e JOIN student s ON s.id = e.student_id WHERE s.full_name = 'Pupil P0'), 'PASS', 'PROMOTE', '{{}}', '2026-04-02T09:00:00Z', {By});");
        var late = Rows(2);

        for (var i = 0; i < late.Count; i++)
        {
            late[i][StudentColumn.AdmissionNo] = new($"{7001 + i}");
            late[i][StudentColumn.FullName] = new($"Late L{i}");
            late[i][StudentColumn.BirthDate] = new($"0{i + 1}/03/2013");
            late[i][StudentColumn.FatherName] = new($"Late father {i}");
            late[i][StudentColumn.FatherPhone] = new($"{9100000000 + i}");
            late[i][StudentColumn.MotherName] = new($"Late mother {i}");
        }

        var later = await Check(late);
        Assert.Equal((1, 0, 1), (later.Ready.Count, later.Possible.Count, later.Problems.Count));
        var problem = Assert.Single(later.Problems);
        Assert.Equal(2, problem.Row.Number);
        Assert.Equal(ChangeSectionAction.NewSectionFinalised, Assert.Single(problem.Reasons));
    }

    // TEST-115: the files as they are on the disk at that moment are what a stopped app leaves.
    [Fact]
    public async Task Stopping_the_app_during_the_import_leaves_nothing_of_it()
    {
        await Save(Plan(1, "Tuition", 1000));
        var check = await Check(Rows(400));
        var before = Rows(Everything);
        var left = Directory.CreateDirectory(Path.Combine(_pc.Root, "left")).FullName;
        var seen = new List<int>();

        var saved = await Import(check, saved: new Now(done =>
        {
            seen.Add(done);

            if (done == 350)
            {
                foreach (var file in Directory.GetFiles(Path.GetDirectoryName(_pc.DatabasePath)!))
                {
                    using var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var to = File.Create(Path.Combine(left, Path.GetFileName(file)));

                    // Windows keeps the index of the log closed. A new one is made when the app starts.
                    if (!file.EndsWith("-shm", StringComparison.Ordinal))
                    {
                        from.CopyTo(to);
                    }
                }

                File.Delete(Path.Combine(left, "school.db-shm"));
            }
        }));

        Assert.True(saved.IsSuccess);
        Assert.Equal([50, 100, 150, 200, 250, 300, 350, 400], seen);
        using var connection = new DbConnectionFactory(Path.Combine(left, "school.db"), _pc.Key).Open();
        Assert.Equal(before, Dapper.SqlMapper.Query<string>(connection, Everything));
        Assert.Equal("ok", Dapper.SqlMapper.ExecuteScalar<string>(connection, "PRAGMA integrity_check;"));
        Assert.NotEqual(before, Rows(Everything));
    }

    [Fact]
    public async Task An_error_in_the_last_step_leaves_nothing_of_it()
    {
        var check = await Check(Rows(60));
        var before = Rows(Everything);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Import(check, saved: new Now(_ => throw new InvalidOperationException())));
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAsync<OperationCanceledException>(() => new ImportStudentsAction(_students, _clock).RunAsync(
            Principal, check, false, saved: new Now(_ => stop.Cancel()), stop: stop.Token));
        _pc.Execute("CREATE TRIGGER stop_it BEFORE INSERT ON import_batch BEGIN SELECT RAISE(ABORT, 'no'); END;");
        await Assert.ThrowsAnyAsync<Exception>(() => Import(check));

        Assert.Equal(before, Rows(Everything));
    }

    // TEST-116
    [Fact]
    public async Task The_same_file_again_reports_every_row_as_already_there()
    {
        var rows = Rows(50);
        Assert.Equal(50, (await Import(await Check(rows))).Value);
        var before = Rows(Everything);

        var again = await Check(rows);

        Assert.Empty(again.Ready);
        Assert.Empty(again.Possible);
        Assert.Equal(50, again.Problems.Count);
        Assert.Equal("This student is already in the app: Pupil P0, admission no. 5001.", Assert.Single(again.Problems[0].Reasons));
        Assert.All(again.Problems, one => Assert.StartsWith("This student is already in the app: ", Assert.Single(one.Reasons), StringComparison.Ordinal));
        Assert.Equal("No row is ready to import.", (await Import(again, withPossible: true)).Error?.Message);
        Assert.Equal(before, Rows(Everything));
    }

    [Fact]
    public async Task An_imported_student_is_the_same_as_one_admitted_by_hand()
    {
        await Save(
            Plan(1, "Tuition", 1000),
            Plan(1, "Admission", 2000) with { Timing = new FeeTiming(FeeFrequency.Once, 10), NewStudentsOnly = true });
        await Rate(1800, 0);
        On("2026-08-20");
        var hand = (await new AdmitStudentAction(_students, new NoPhotos(), _clock).RunAsync(
            Principal,
            new Admission(
                new StudentDetails("Qamar Zaidi", "क़मर ज़ैदी", Date("2016-03-05"), Gender.Male, Date("2026-06-15"), "OBC", "B+", null, "12 Station Road", "City School"),
                [new ParentDetails(ParentRelation.Mother, "Lata", "9876500001")],
                11))).Value.StudentId!.Value;
        await Dues(hand, 3000);

        var row = new Dictionary<StudentColumn, SheetCell>
        {
            [StudentColumn.AdmissionNo] = new("0042"),
            [StudentColumn.FullName] = new(" Qamar  Zaidi"),
            [StudentColumn.NameHindi] = new("क\u093Cमर ज\u093Cैदी"),
            [StudentColumn.BirthDate] = new("05/03/2016", CellKind.Date),
            [StudentColumn.Gender] = new("male"),
            [StudentColumn.Class] = new(Class(1).ToUpperInvariant()),
            [StudentColumn.Section] = new("q"),
            [StudentColumn.AdmissionDate] = new("15 Jun 2026"),
            [StudentColumn.MotherName] = new("Lata"),
            [StudentColumn.MotherPhone] = new("+91 98765-00001"),
            [StudentColumn.PreviousDues] = new("₹3,000"),
            [StudentColumn.Category] = new("OBC"),
            [StudentColumn.BloodGroup] = new("B+"),
            [StudentColumn.Address] = new("12 Station Road"),
            [StudentColumn.PreviousSchool] = new("City School"),
        };
        var check = await Check([row]);

        // The one admitted by hand is found, and staff say that it is another child.
        Assert.Empty(check.Ready);
        Assert.Equal(2, Assert.Single(check.Possible).Problem.Reasons.Count);
        Assert.Equal(1, (await Import(check, withPossible: true)).Value);
        var imported = Number("SELECT id FROM student WHERE admission_no = '0042';");

        foreach (var sql in new[]
        {
            "SELECT full_name || name_hindi || date_of_birth || gender || category || blood_group || address || previous_school || admission_date || status || (search_text LIKE '%9876500001%') FROM student WHERE id = {0};",
            "SELECT relation || full_name || phone || phone_digits || is_primary FROM guardian WHERE student_id = {0};",
            "SELECT class_section_id || joined_on || is_new_admission || academic_year_id FROM enrolment WHERE student_id = {0};",
            "SELECT fee_head_id || source || period_label || due_date || '|' || gross_paise || '|' || gst_paise || '|' || net_paise || '|' || (enrolment_id IS NULL) FROM charge WHERE student_id = {0} ORDER BY due_date, fee_head_id;",
        })
        {
            var one = Rows(string.Format(CultureInfo.InvariantCulture, sql, hand));
            Assert.NotEmpty(one);
            Assert.Equal(one, Rows(string.Format(CultureInfo.InvariantCulture, sql, imported)));
        }
    }

    [Fact]
    public async Task Fees_of_other_students_are_not_touched()
    {
        await Save(Plan(1, "Tuition", 1000));
        await Admit("2026-04-01");
        _pc.Execute("UPDATE charge SET cancelled_at = '2026-04-01T09:00:00Z', cancelled_by = 1, cancel_reason = 'Test' WHERE id = (SELECT max(id) FROM charge);");
        const string Theirs = "SELECT id || '|' || due_date || '|' || net_paise || '|' || row_version || ifnull(cancelled_at, '') FROM charge WHERE id <= 100000 AND student_id NOT IN (SELECT id FROM student WHERE admission_no LIKE '50%') ORDER BY id;";
        var before = Rows(Theirs);

        Assert.Equal(20, (await Import(await Check(Rows(20)))).Value);

        Assert.Equal(before, Rows(Theirs));

        // Only every second one is in the class with a fee.
        Assert.Equal(10 * 12, Number("SELECT count(*) FROM charge c JOIN student s ON s.id = c.student_id WHERE s.admission_no LIKE '50%' AND c.source = 'PLAN';"));
    }

    // DEC-74
    [Fact]
    public async Task New_numbers_go_on_after_the_highest_imported_one_that_has_only_digits()
    {
        var rows = Rows(3);
        rows[0][StudentColumn.AdmissionNo] = new("0950");
        rows[1][StudentColumn.AdmissionNo] = new("A/99999");
        rows[2][StudentColumn.AdmissionNo] = new("71");
        var check = await Check(rows);

        Assert.Equal("0951", check.NextNumber(false));
        Assert.True((await Import(check)).IsSuccess);
        Assert.Equal("0951", (await TryAdmit("2026-04-01")).Value.AdmissionNo);

        // It never goes back.
        rows = Rows(1);
        rows[0][StudentColumn.AdmissionNo] = new("12");
        rows[0][StudentColumn.FullName] = new("Pupil Other");
        rows[0][StudentColumn.NameHindi] = new("");
        rows[0][StudentColumn.FatherPhone] = new("9876512345");
        check = await Check(rows);
        Assert.Equal("0952", check.NextNumber(false));
        Assert.Empty(check.Left(false).SelectMany(one => one.Reasons));
        Assert.True((await Import(check)).IsSuccess);
        Assert.Equal("0952", (await TryAdmit("2026-04-01")).Value.AdmissionNo);
        Assert.Equal(["0950", "A/99999", "71", "12"], Rows("SELECT admission_no FROM student WHERE full_name LIKE 'Pupil%' ORDER BY id;"));
    }

    // DEC-76
    [Fact]
    public async Task The_number_of_a_row_with_a_problem_is_not_given_to_another_student()
    {
        var rows = Rows(4);
        rows[1][StudentColumn.AdmissionNo] = new("7003");
        rows[1][StudentColumn.FullName] = new("");
        rows[2][StudentColumn.AdmissionNo] = new("1234567890123456");
        rows[3][StudentColumn.AdmissionNo] = new("9.8E+09");
        var check = await Check(rows);

        Assert.Equal("7004", check.NextNumber(false));
        Assert.Equal(1, (await Import(check)).Value);
        Assert.Equal("7004", (await TryAdmit("2026-04-01")).Value.AdmissionNo);
        rows[1][StudentColumn.FullName] = new("Pupil P1");
        Assert.Equal(1, (await Import(await Check([rows[1]]))).Value);
    }

    // TEST-248. Pupil P0 is the youngest, because each later row is born a day earlier.
    [Fact]
    public async Task Ticked_groups_with_the_same_phone_get_the_sibling_discount_on_the_first_fees()
    {
        await Save(Plan(1, "Tuition", 1000), Plan(2, "Tuition", 1000));
        await Discount();
        On("2026-08-20");
        var rows = Rows(6);
        SamePhone(rows, "9111111111", 0, 1, 2);
        SamePhone(rows, "9222222222", 3, 4);
        var check = await Check(rows);

        Assert.Equal([("9222222222", 2), ("9111111111", 3)], check.Groups(false).Select(group => (group.Phone, group.Count)));
        Assert.Equal(6, (await Import(check, linked: ["9111111111"])).Value);

        // All their fees are new, so those due already have the discount too (RULE-02).
        Assert.Equal(
            ["P0 Pupil|2000", "P1 Pupil|1000", "P2 Pupil|0", "P3 Pupil|0", "P4 Pupil|0", "Pupil P5|0"],
            Rows("SELECT DISTINCT s.full_name || '|' || (c.sibling_discount_paise / 10) FROM charge c JOIN student s ON s.id = c.student_id WHERE c.source = 'PLAN' AND s.full_name LIKE 'P%' ORDER BY 1;"));
        Assert.Equal(3, Number("SELECT count(*) FROM student WHERE family_id IS NOT NULL;"));
        Assert.Equal(3, Number("SELECT count(*) FROM audit_log WHERE action = 'LINK' AND entity = 'student';"));
    }

    [Fact]
    public async Task A_group_takes_in_the_students_of_the_school_and_overlapping_groups_are_one_family()
    {
        await Save(Plan(1, "Tuition", 1000), Plan(2, "Tuition", 1000));
        await Discount();
        var older = await Admit("2026-04-01", born: "2016-05-01");
        var sister = await Admit("2026-04-01", 11, "2017-05-01", older);
        var gone = await Admit("2026-04-01", born: "2017-06-01");
        _pc.Execute($"UPDATE student SET status = 'LEFT', left_on = '2026-04-01' WHERE id = {gone};");
        _pc.Execute($"UPDATE guardian SET phone = '9333333333', phone_digits = '9333333333' WHERE student_id = {sister};");
        On("2026-10-10");
        var rows = Rows(4);
        SamePhone(rows, "9876500000", 0, 1);
        rows[1][StudentColumn.MotherPhone] = rows[2][StudentColumn.MotherPhone] = new("9444444444");
        var check = await Check(rows);
        var groups = check.Groups(false);

        Assert.Equal(["9444444444", "9876500000"], groups.Select(group => group.Phone));
        Assert.Equal([older, sister], groups[1].InSchool.Select(one => one.Id));
        Assert.Null(check.Plan(false, ["9000000003"]));
        var family = Assert.Single(check.Plan(false, ["9444444444", "9876500000"])!.Families);
        Assert.Equal([2, 3, 4], family.Rows);
        Assert.Equal([older, sister], family.StudentIds);

        Assert.Equal(4, (await Import(check, linked: ["9444444444", "9876500000"])).Value);
        Assert.Equal(5, Number($"SELECT count(*) FROM student WHERE family_id = (SELECT family_id FROM student WHERE id = {older});"));

        // Three older children came, so the two of the school are 4th and 5th from November.
        Assert.Equal((12_000 - (5 * 200), (7 * 900) + (5 * 800)), (Total(older), Total(sister)));
    }

    [Fact]
    public async Task A_group_that_changed_after_the_check_is_not_linked()
    {
        var rows = Rows(2);
        SamePhone(rows, "9876500000", 0, 1);
        var check = await Check(rows);
        await TryAdmit("2026-04-01");

        Assert.Equal(ImportStudentsAction.Changed, (await Import(check, linked: ["9876500000"])).Error?.Message);
        Assert.Equal(2, (await Import(check)).Value);
        Assert.Equal(0, Number("SELECT count(*) FROM student WHERE family_id IS NOT NULL;"));
    }

    // TEST-252
    [Fact]
    public async Task Names_that_cannot_be_printed_are_reported()
    {
        var rows = Rows(6);
        rows[0][StudentColumn.FullName] = new("Jos\u00E9 P0");
        rows[1][StudentColumn.FatherName] = new("मोहन राव");
        rows[2][StudentColumn.FullName] = new("ਗੁਰਪ੍ਰੀਤ");
        rows[3][StudentColumn.NameHindi] = new("علی");
        rows[4][StudentColumn.MotherName] = new("Lata 😀");
        var check = await Check(rows);

        Assert.Equal([2, 3, 7], check.Ready.Select(one => one.Row));
        Assert.Equal(
            [$"Full name: {StudentMessages.WrongLetters}", $"Name in Hindi: {StudentMessages.WrongLetters}", $"Mother's name: {StudentMessages.WrongLetters}"],
            check.Problems.SelectMany(one => one.Reasons));
    }

    [Fact]
    public async Task A_change_after_the_check_stops_the_import()
    {
        var check = await Check(Rows(5));
        await TryAdmit("2026-04-01");
        _pc.Execute("UPDATE student SET admission_no = '5003' WHERE full_name = 'Asha Rao';");
        var before = Rows(Everything);

        Assert.Equal(ImportStudentsAction.Changed, (await Import(check)).Error?.Message);

        // Another student who may be the same one is a change too.
        _pc.Execute("UPDATE student SET admission_no = 'X', full_name = 'PUPIL P2', date_of_birth = (SELECT '2014-12-30') WHERE full_name = 'Asha Rao';");
        Assert.Equal(ImportStudentsAction.Changed, (await Import(check, withPossible: true)).Error?.Message);
        Assert.Equal(before, Rows(Everything));
    }

    [Fact]
    public async Task Only_those_who_may_admit_students_import_and_only_after_setup()
    {
        var check = await Check(Rows(2));
        Assert.True((await new ImportStudentsAction(_students, _clock).RunAsync(Clerk, check, false, stop: TestContext.Current.CancellationToken)).IsSuccess);

        foreach (var role in new[] { Role.Accountant, Role.Receptionist, Role.Teacher })
        {
            var user = new CurrentUser(1, "System", role);
            Assert.Equal(AppErrorKind.Permission, (await new CheckImportAction(_sheets, _students, _clock).RunAsync(user, "none.xlsx")).Error?.Kind);
            Assert.Equal(AppErrorKind.Permission, (await new ImportStudentsAction(_students, _clock).RunAsync(user, check, false, stop: TestContext.Current.CancellationToken)).Error?.Kind);
            Assert.Equal(AppErrorKind.Permission, (await new SaveStudentSheetAction(_sheets, _students).RunAsync(user, "none.xlsx")).Error?.Kind);
        }

        _pc.Execute("UPDATE app_setting SET value = '' WHERE key = 'fees.start_date';");
        Assert.Equal(
            CreateChargesAction.FinishSetup,
            (await new CheckImportAction(_sheets, _students, _clock).RunAsync(Principal, "none.xlsx")).Error?.Message);
    }

    [Fact]
    public async Task The_empty_sheet_offers_the_classes_of_the_school()
    {
        var path = Path.Combine(_pc.Root, "empty.xlsx");
        Assert.True((await new SaveStudentSheetAction(_sheets, _students).RunAsync(Clerk, path)).IsSuccess);
        Assert.Equal(StudentTemplate.IsEmpty, _sheets.Read(path).Error?.Message);
        var choices = _students.ReadChoices().Value;
        Assert.Equal(Date("2026-04-01"), choices.FeesStart);
        Assert.Contains("Q", choices.Classes.Single(one => one.Class == Class(1)).Sections);
    }

    // The acceptance: 2 minutes on the Windows 11 PC. Half of that here.
    [Fact]
    public async Task Five_thousand_rows_are_checked_and_saved_within_a_minute()
    {
        await Save(Plan(1, "Tuition", 1000), Plan(2, "Tuition", 1200), Plan(1, "Exam", 500));
        await Discount();
        var rows = Rows(5000);

        for (var i = 0; i < 3000; i += 3)
        {
            SamePhone(rows, $"{8000000000 + i}", i, i + 1, i + 2);
        }

        var path = Written(rows);
        var watch = Stopwatch.StartNew();

        var check = (await new CheckImportAction(_sheets, _students, _clock).RunAsync(Principal, path)).Value;
        var checkedAfter = watch.Elapsed;
        var saved = await Import(check, linked: check.Groups(false).Select(group => group.Phone).ToList());

        TestContext.Current.TestOutputHelper?.WriteLine($"checked in {checkedAfter.TotalSeconds:0.0} s, all in {watch.Elapsed.TotalSeconds:0.0} s");
        Assert.Equal(5000, saved.Value);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 60);
        Assert.Equal(2500, Number("SELECT count(*) FROM charge WHERE source = 'PREVIOUS_DUES';"));
        Assert.Equal(1000, Number("SELECT count(DISTINCT family_id) FROM student WHERE family_id IS NOT NULL;"));
    }

    private string Class(long id) => Rows($"SELECT name FROM class_level WHERE id = {id};").Single();

    // Good rows with the numbers from 5001, in the two classes of FeeTests.
    private List<Dictionary<StudentColumn, SheetCell>> Rows(int count)
    {
        var (first, second) = (Class(1), Class(2));
        return Enumerable.Range(0, count).Select(i => new Dictionary<StudentColumn, SheetCell>
        {
            [StudentColumn.AdmissionNo] = new($"{5001 + i}"),
            [StudentColumn.FullName] = new($"Pupil P{i}"),
            [StudentColumn.NameHindi] = new("छात्र"),
            [StudentColumn.BirthDate] = new(new DateOnly(2015, 1, 1).AddDays(-i).ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture)),
            [StudentColumn.Gender] = new(i % 2 == 0 ? "Male" : "Female"),
            [StudentColumn.Class] = new(i % 2 == 0 ? first : second),
            [StudentColumn.Section] = new("Q"),
            [StudentColumn.AdmissionDate] = new("01/04/2024"),
            [StudentColumn.FatherName] = new($"Father {i}"),
            [StudentColumn.FatherPhone] = new($"{9000000000 + i}"),
            [StudentColumn.MotherName] = new($"Mother {i}"),
            [StudentColumn.PreviousDues] = new(i % 2 == 0 ? "3000" : ""),
        }).ToList();
    }

    private static void SamePhone(List<Dictionary<StudentColumn, SheetCell>> rows, string phone, params int[] which)
    {
        foreach (var i in which)
        {
            rows[i][StudentColumn.FatherPhone] = new(phone);

            // The same phone and first name would be a possible duplicate.
            rows[i][StudentColumn.FullName] = new($"P{i} Pupil");
            rows[i][StudentColumn.NameHindi] = new("");
        }
    }

    // 10 % for the 2nd child and 20 % for later ones.
    private async Task Discount()
    {
        var read = _setup.ReadSiblingDiscount().Value;
        Assert.True((await new SaveSiblingDiscountAction(_setup).RunAsync(
            Principal, read with { SecondChild = 1000, LaterChildren = 2000 })).Value.Saved);
    }

    private string Written(List<Dictionary<StudentColumn, SheetCell>> rows)
    {
        var path = Path.Combine(_pc.Root, "students.xlsx");
        var written = _sheets.Write(
            path, _students.ReadChoices().Value, rows.Select((cells, i) => new ProblemRow(new SheetRow(i + 2, cells), [])).ToList());
        Assert.True(written.IsSuccess, written.Error?.Message);
        return path;
    }

    private async Task<ImportCheck> Check(List<Dictionary<StudentColumn, SheetCell>> rows)
    {
        var check = await new CheckImportAction(_sheets, _students, _clock).RunAsync(Principal, Written(rows));
        Assert.True(check.IsSuccess, check.Error?.Message);
        return check.Value;
    }

    private Task<Result<int>> Import(
        ImportCheck check, bool withPossible = false, IProgress<int>? saved = null, IReadOnlyCollection<string>? linked = null) =>
        new ImportStudentsAction(_students, _clock).RunAsync(Principal, check, withPossible, linked, saved);

    // Progress<T> tells later. This one tells at once.
    private sealed class Now(Action<int> tell) : IProgress<int>
    {
        public void Report(int value) => tell(value);
    }
}
