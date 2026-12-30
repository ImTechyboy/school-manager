using System.Diagnostics;
using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-110, TEST-111 and the rules of TASK-040.</summary>
public sealed class StudentProfileTests : IDisposable
{
    private const string By = "'2026-04-01T09:00:00Z', 1";
    private static readonly CurrentUser Principal = new(1, "System", Role.Principal);

    private readonly TestPc _pc = new("Sunrise School");
    private readonly MovingClock _clock = new();
    private readonly StudentRepository _store;
    private readonly ChargeRepository _charges;
    private readonly FeeSetupStore _setup;

    // Sections 11 and 13 are Class 1's, and 12 is Class 2's. The year is April 2026 to March 2027.
    public StudentProfileTests()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 1, start_date = '2026-04-01', end_date = '2027-03-31';");
        _pc.Execute("UPDATE enrolment SET left_on = joined_on;");
        _pc.Execute($"INSERT INTO class_section (id, academic_year_id, class_level_id, name, created_at, created_by) VALUES (11, 1, 1, 'Q', {By}), (12, 1, 2, 'Q', {By}), (13, 1, 1, 'R', {By});");
        _pc.Execute("UPDATE app_setting SET value = '2026-04-01' WHERE key = 'fees.start_date';");
        _pc.Execute("UPDATE app_setting SET value = 'ON' WHERE key = 'security.teacher_logins';");
        _pc.Execute(
            $"""
            INSERT INTO subject (id, name, kind, created_at, created_by) VALUES (71, 'Sanskrit', 'MAIN', {By}), (72, 'French', 'MAIN', {By});
            INSERT INTO class_subject (id, academic_year_id, class_level_id, subject_id, is_optional, sort_order, created_at, created_by)
            VALUES (81, 1, 1, 71, 1, 1, {By}), (82, 1, 2, 72, 1, 1, {By});
            """);
        _store = new StudentRepository(_pc.Database, _clock);
        _charges = new ChargeRepository(_pc.Database, _clock);
        _setup = new FeeSetupStore(_pc.Database, _clock);
    }

    public void Dispose() => _pc.Dispose();

    // TEST-110
    [Theory]
    [InlineData(Role.Principal, true, true, true)]
    [InlineData(Role.Admin, false, true, true)]
    [InlineData(Role.Accountant, true, true, false)]
    [InlineData(Role.AdmissionClerk, false, true, false)]
    [InlineData(Role.Receptionist, false, false, false)]
    [InlineData(Role.Teacher, false, false, false)]
    public async Task Each_role_gets_only_its_own_parts_of_a_profile(Role role, bool money, bool files, bool history)
    {
        await Fees();
        var id = await Admit("Asha Rao", documents: true);
        await new OptOutAction(_charges).RunAsync(Principal, id, Tuition, "Staff child");
        var user = role == Role.Teacher ? Teacher(11) : new CurrentUser(1, "Test", role);

        var profile = (await new ReadProfileAction(_store).RunAsync(user, id)).Value;

        Assert.Equal("Asha Rao", profile.Student.FullName);
        Assert.Equal(money, profile.Money is not null);
        Assert.Equal((files, files), (profile.Photo is not null, profile.Documents is not null));
        Assert.Equal(history, profile.History is not null);
        Assert.Equal(role != Role.Teacher, profile.Siblings is not null);

        // The history must not tell an admin what the student owes.
        var words = (profile.History ?? []).SelectMany(line => line.Details.Append(line.What)).ToList();
        Assert.Equal(money && history, words.Any(word => word.Contains('₹')));
        Assert.Equal(money && history, words.Any(word => word.Contains("fee", StringComparison.OrdinalIgnoreCase)));

        var document = await new ReadDocumentAction(_store).RunAsync(user, id, Number("SELECT max(id) FROM student_document;"));
        Assert.Equal(files, document.IsSuccess);
    }

    [Fact]
    public async Task The_quick_view_reads_no_fees_and_no_history()
    {
        var id = await Admit("Asha Rao");

        var quick = (await new ReadProfileAction(_store).RunAsync(Principal, id, quick: true)).Value;

        Assert.Null(quick.Money);
        Assert.Null(quick.History);
        Assert.Equal(11, quick.Place!.SectionId);
    }

    [Fact]
    public async Task A_teacher_sees_only_their_own_classes()
    {
        var own = await Admit("Own Student", section: 11);
        var taught = await Admit("Taught Student", section: 13);
        var other = await Admit("Other Student", section: 12);
        var teacher = Teacher(11);
        _pc.Execute($"INSERT INTO section_teacher (class_section_id, staff_id, created_at, created_by) SELECT 13, staff_id, {By} FROM app_user WHERE id = {teacher.Id};");

        var list = (await new ReadStudentsAction(_store).RunAsync(teacher, new StudentFilter())).Value;
        var sections = (await new ReadStudentsAction(_store).SectionsAsync(teacher)).Value;
        var refused = await new ReadProfileAction(_store).RunAsync(teacher, other);
        var unlinked = (await new ReadStudentsAction(_store).RunAsync(new CurrentUser(1, "x", Role.Teacher), new StudentFilter())).Value;

        Assert.Equal([own, taught], list.Rows.Select(row => row.Id));
        Assert.Equal([11, 13], sections.Select(section => section.Id));
        Assert.Equal("This student was not found.", refused.Error?.Message);
        Assert.Empty(unlinked.Rows);
        Assert.False(unlinked.Any);
    }

    // TEST-111
    [Fact]
    public async Task The_second_of_two_people_who_save_one_student_is_told()
    {
        var id = await Admit("Asha Rao");
        var editor = new EditStudentAction(_store, new Photos(), _clock);
        var first = (await editor.ReadAsync(Principal, id)).Value;
        var second = (await editor.ReadAsync(Principal, id)).Value;

        var saved = await editor.RunAsync(Principal, Change(first, "Asha R"));
        var late = await editor.RunAsync(Principal, Change(second, "Usha Rao"));
        var move = await new ChangeSectionAction(_store).RunAsync(Principal, new SectionChange(id, second.RowVersion, 12));
        var leave = await Leave(id, "2026-04-01", version: second.RowVersion);
        var back = await new TakeBackAction(_store, _clock).RunAsync(Principal, new Returning(id, second.RowVersion, _clock.Today));

        Assert.True(saved.IsSuccess);
        Assert.All([late, move, leave, back], result => Assert.Equal(ConcurrentChange.Message, result.Error?.Message));
        Assert.Equal("Asha R", Text($"SELECT full_name FROM student WHERE id = {id};"));
        Assert.Equal(11, Number($"SELECT class_section_id FROM enrolment WHERE student_id = {id};"));
    }

    [Fact]
    public async Task The_list_finds_by_class_section_status_and_any_part_of_a_name_number_or_phone()
    {
        var asha = await Admit("Asha Rao", phone: "9000000001", hindi: "आशा राव");
        var binu = await Admit("Binu Shah", phone: "9000000002", section: 13);
        var cinu = await Admit("Cinu Shah", phone: "9000000003", section: 12);
        Assert.True((await Leave(cinu, "2026-04-01")).IsSuccess);

        Assert.Equal([asha, binu], await Found(new StudentFilter()));
        Assert.Equal([binu], await Found(new StudentFilter(SectionId: 13)));
        Assert.Equal([asha, binu], await Found(new StudentFilter(ClassId: 1)));
        Assert.Equal([cinu], await Found(new StudentFilter(Status: StudentStatus.Left, Text: "SHAH")));
        Assert.Equal([binu, cinu], await Found(new StudentFilter(Status: null, Text: "shah")));
        Assert.Equal([asha], await Found(new StudentFilter(Text: "राव आशा")));
        Assert.Equal([asha], await Found(new StudentFilter(Text: "+91 90000-00001")));
        Assert.Equal([asha], await Found(new StudentFilter(Text: "90000 00001")));
        Assert.Empty(await Found(new StudentFilter(Text: "100%_")));
        var none = (await new ReadStudentsAction(_store).RunAsync(Principal, new StudentFilter(Text: "nobody"))).Value;
        Assert.True(none.Any);
        Assert.Empty(none.Rows);
    }

    [Fact]
    public void Five_thousand_students_are_listed_quickly()
    {
        _pc.Execute(
            $"""
            WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 5000)
            INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, created_at, created_by)
            SELECT 10000 + i, 'B' || i, 'Student ' || i, 'student ' || i || ' b' || i, '2016-01-01', 'FEMALE', '2026-04-01', {By} FROM n;
            INSERT INTO enrolment (student_id, academic_year_id, class_section_id, joined_on, roll_no, created_at, created_by)
            SELECT id, 1, 11, '2026-04-01', id, {By} FROM student WHERE id > 10000;
            INSERT INTO guardian (student_id, relation, full_name, phone, phone_digits, is_primary, created_at, created_by)
            SELECT id, 'FATHER', 'Parent ' || id, '9000000000', '9000000000', 1, {By} FROM student WHERE id > 10000;
            """);
        var watch = Stopwatch.StartNew();

        var all = _store.List(new StudentFilter(ClassId: 1, SectionId: 11), null).Value.Rows;
        var one = _store.List(new StudentFilter(Text: "STUDENT 4999"), null).Value.Rows;

        Assert.Equal(5000, all.Count);
        Assert.Equal("Student 1", all[0].Name);
        Assert.Equal("Student 4999", Assert.Single(one).Name);
        // A generous limit: a slow build server must not fail it, but a query for each student would.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"It took {watch.Elapsed}.");
    }

    // DEC-61, DEC-64
    [Fact]
    public async Task Another_class_changes_the_later_fees_and_empties_the_roll_number_and_old_subjects()
    {
        await Fees();
        var id = await Admit("Asha Rao", subjects: [81]);
        _pc.Execute($"UPDATE enrolment SET roll_no = 7 WHERE student_id = {id};");
        _clock.Today = new DateOnly(2026, 8, 20);

        var wrong = await Section(id, 12, 81);
        var moved = await Section(id, 12, 82);

        Assert.Equal("Choose optional subjects of this class.", wrong.Error?.Message);
        Assert.True(moved.IsSuccess, moved.Error?.Message);
        var profile = _store.Profile(id, new ProfileScope(null, true, true, true, true)).Value;
        Assert.Equal((12, null), (profile.Place!.SectionId, profile.Place.RollNo));
        Assert.Equal("French", Assert.Single(profile.OptionalSubjects).Name);
        var live = profile.Money!.Fees.Where(fee => fee.CancelReason is null).ToList();
        Assert.Equal(12, live.Count);
        Assert.Equal(5, live.Count(fee => fee.Net == Money.FromRupees(1000)));
        Assert.Equal(7, live.Count(fee => fee.Net == Money.FromRupees(2000)));
        var line = profile.History!.First(one => one.What == "Class or section changed");
        Assert.Contains(line.Details, detail => detail.StartsWith("Class: ", StringComparison.Ordinal) && detail.EndsWith("Q", StringComparison.Ordinal));
        Assert.Contains("Roll number: 7 → empty", line.Details);
    }

    [Fact]
    public async Task Another_section_of_the_same_class_keeps_the_subjects_and_the_fees()
    {
        await Fees();
        var id = await Admit("Asha Rao", subjects: [81]);

        var same = await Section(id, 11);
        var none = await new ChangeSectionAction(_store).RunAsync(Principal, new SectionChange(id, Version(id), null));
        var unknown = await Section(id, 999);
        var moved = await Section(id, 13);

        Assert.Equal(ChangeSectionAction.SameSection, same.Error?.Message);
        Assert.Equal([ChangeSectionAction.NoSection, ChangeSectionAction.NoSection], [none.Error?.Message, unknown.Error?.Message]);
        Assert.True(moved.IsSuccess);
        Assert.Equal(1, Number("SELECT count(*) FROM student_subject WHERE class_subject_id = 81;"));
        Assert.Equal(12, Number($"SELECT count(*) FROM charge WHERE student_id = {id};"));
    }

    // RULE-24 and RULE-36
    [Fact]
    public async Task Leaving_cancels_the_later_unpaid_fees_as_the_screen_said_it_would()
    {
        await Fees();
        var id = await Admit("Asha Rao");
        _clock.Today = new DateOnly(2027, 1, 20);
        var day = new DateOnly(2026, 12, 15);
        var shown = MoneyOf(id).Fees.Where(fee => fee.IsCancelledByLeaving(day)).Select(fee => fee.Id).ToList();

        var left = await Leave(id, "2026-12-15", "  Moved   to Pune ");

        Assert.True(left.IsSuccess, left.Error?.Message);
        var profile = _store.Profile(id, new ProfileScope(null, true, true, true, true)).Value;
        Assert.Equal((StudentStatus.Left, day, "Moved to Pune"), (profile.Status, profile.LeftOn, profile.LeftReason));
        Assert.Equal(day, profile.Place!.LeftOn);
        Assert.Equal(3, shown.Count);
        Assert.Equal(shown, profile.Money!.Fees.Where(fee => fee.CancelReason == "Left school").Select(fee => fee.Id));
        Assert.Contains(profile.History!, line => line is { What: "Marked as left", Reason: "Moved to Pune" });
        Assert.Equal("This student has already left.", (await Leave(id, "2026-12-16")).Error?.Message);
        Assert.Equal("This student has left.", (await Section(id, 12)).Error?.Message);
        Assert.Equal(1, Number($"SELECT count(*) FROM student WHERE id = {id};"));
    }

    [Theory]
    [InlineData(null, "Moved", MarkLeftAction.NoDate)]
    [InlineData("2026-08-21", "Moved", MarkLeftAction.Future)]
    [InlineData("2026-08-20", " ", MarkLeftAction.NoReason)]
    [InlineData("2026-08-09", "Moved", MarkLeftAction.TooEarly)]
    public async Task A_wrong_leaving_is_refused(string? day, string reason, string message)
    {
        _clock.Today = new DateOnly(2026, 8, 10);
        var id = await Admit("Asha Rao");
        _clock.Today = new DateOnly(2026, 8, 20);

        var refused = await new MarkLeftAction(_store, _clock).RunAsync(
            Principal, new Leaving(id, Version(id), day is null ? null : Date(day), reason));

        Assert.Equal(message, refused.Error?.Message);
        Assert.Equal("ACTIVE", Text($"SELECT status FROM student WHERE id = {id};"));
    }

    [Fact]
    public async Task A_student_who_comes_back_owes_from_the_month_of_that_day_and_loses_a_taken_roll_number()
    {
        await Fees();
        var id = await Admit("Asha Rao");
        _pc.Execute($"UPDATE enrolment SET roll_no = 7 WHERE student_id = {id};");
        _clock.Today = new DateOnly(2026, 6, 20);
        Assert.True((await Leave(id, "2026-06-20")).IsSuccess);
        var other = await Admit("Binu Shah");
        _pc.Execute($"UPDATE enrolment SET roll_no = 7 WHERE student_id = {other};");
        _clock.Today = new DateOnly(2026, 9, 15);

        var early = await Back(id, "2026-06-20");
        var future = await Back(id, "2026-09-16");
        var back = await Back(id, "2026-09-15");

        Assert.Equal([TakeBackAction.TooEarly, TakeBackAction.Future], [early.Error?.Message, future.Error?.Message]);
        Assert.True(back.IsSuccess, back.Error?.Message);
        var profile = _store.Profile(id, new ProfileScope(null, true, true, true, true)).Value;
        Assert.Equal((StudentStatus.Active, null, null), (profile.Status, profile.LeftOn, profile.Place!.LeftOn));
        Assert.Null(profile.Place.RollNo);
        // April to June were billed. July and August were missed. September is due on the day of the return.
        Assert.Equal(
            ["2026-04-10", "2026-05-10", "2026-06-10", "2026-09-15", "2026-10-10"],
            Live(id).Take(5));
        Assert.Equal(10, Live(id).Count);
        Assert.Contains(profile.History!, line => line.What == "Taken back");
        Assert.Equal("This student has not left.", (await Back(id, "2026-09-15")).Error?.Message);
    }

    [Fact]
    public async Task Marking_the_wrong_student_as_left_can_be_undone_without_losing_a_fee()
    {
        await Fees();
        var id = await Admit("Asha Rao");
        _clock.Today = new DateOnly(2026, 9, 15);
        Assert.True((await Leave(id, "2026-06-20")).IsSuccess);
        Assert.Equal(3, Live(id).Count);

        Assert.True((await Back(id, "2026-06-21")).IsSuccess);

        // July to September are due today, and nobody pays a month twice.
        Assert.Equal(12, Live(id).Count);
        Assert.Equal(3, Live(id).Count(day => day == "2026-09-15"));
        Assert.Equal(12, Number($"SELECT count(DISTINCT period_label) FROM charge WHERE student_id = {id} AND cancelled_at IS NULL;"));
    }

    // TEST-243 (DEC-68, BUG-116): back on the day after leaving means that the student never left.
    [Theory]
    [InlineData(true)]  // June to August were made on 15 September, by a corrected admission date
    [InlineData(false)] // the student changed class after September was billed at 1,000
    public async Task Undoing_a_leaving_leaves_every_fee_as_it_was(bool correction)
    {
        await Fees();
        _clock.Today = new DateOnly(2026, 9, 1);
        var id = await Admit("Asha Rao");
        _clock.Today = new DateOnly(2026, 9, 15);

        if (correction)
        {
            await Correct(id, new DateOnly(2026, 6, 1));
        }
        else
        {
            Assert.True((await Section(id, 12)).IsSuccess);
        }

        var before = Owed(id);
        Assert.True((await Leave(id, "2026-09-05")).IsSuccess);
        Assert.NotEqual(before, Owed(id));
        Assert.True((await Back(id, "2026-09-06")).IsSuccess);

        Assert.Equal(before, Owed(id));
        var history = _store.Profile(id, new ProfileScope(null, true, true, true, true)).Value.History!;
        Assert.Contains(history, line => line.What == "Fees put back");
    }

    // BUG-116, case 3: a billed fee stays owed after an opt-out, and a wrong leaving does not lose it.
    [Fact]
    public async Task Undoing_a_leaving_keeps_a_billed_fee_of_a_type_not_paid_any_more()
    {
        await Fees();
        _clock.Today = new DateOnly(2026, 9, 1);
        var id = await Admit("Asha Rao");
        _clock.Today = new DateOnly(2026, 9, 15);
        Assert.True((await new OptOutAction(_charges).RunAsync(Principal, id, Tuition, "Staff child")).IsSuccess);
        var before = Owed(id);

        Assert.True((await Leave(id, "2026-09-05")).IsSuccess);
        Assert.Equal("", Owed(id));
        Assert.True((await Back(id, "2026-09-06")).IsSuccess);

        Assert.Equal("September 100000", before);
        Assert.Equal(before, Owed(id));
    }

    // TEST-243, the third student: the months attended stay owed, though a correction made them due later.
    [Fact]
    public async Task Leaving_keeps_the_months_that_only_a_correction_made_due_later()
    {
        await Fees();
        _clock.Today = new DateOnly(2026, 9, 1);
        var id = await Admit("Asha Rao");
        _clock.Today = new DateOnly(2026, 9, 15);
        await Correct(id, new DateOnly(2026, 6, 1));
        var day = new DateOnly(2026, 9, 5);
        var shown = MoneyOf(id).Fees.Where(fee => fee.IsCancelledByLeaving(day)).Select(fee => fee.Id).ToList();

        Assert.True((await Leave(id, "2026-09-05")).IsSuccess);

        Assert.Equal("August 100000,July 100000,June 100000", Owed(id));
        Assert.Equal(shown, MoneyOf(id).Fees.Where(fee => fee.CancelReason == "Left school").Select(fee => fee.Id));
    }

    [Fact]
    public async Task A_student_who_left_in_an_earlier_year_is_not_taken_back_here()
    {
        var id = await Admit("Asha Rao");
        Assert.True((await Leave(id, "2026-04-01")).IsSuccess);
        _pc.Execute("UPDATE academic_year SET is_current = 0;");
        _pc.Execute($"INSERT INTO academic_year (label, start_date, end_date, is_current, created_at, created_by) VALUES ('2027-28', '2027-04-01', '2028-03-31', 1, {By});");
        _clock.Today = new DateOnly(2027, 4, 5);

        var refused = await Back(id, "2027-04-05");
        var profile = _store.Profile(id, new ProfileScope(null, true, true, true, true)).Value;

        Assert.Equal(TakeBackAction.OtherYear, refused.Error?.Message);
        Assert.False(profile.Place!.IsThisYear);
        Assert.Empty(profile.Money!.CanOptOut);
        Assert.Equal([id], await Found(new StudentFilter(Status: StudentStatus.Left, Text: "Asha Rao")));
    }

    [Fact]
    public async Task A_hidden_class_takes_nobody_back()
    {
        var id = await Admit("Asha Rao");
        Assert.True((await Leave(id, "2026-04-01")).IsSuccess);
        _pc.Execute("UPDATE class_level SET is_active = 0 WHERE id = 1;");
        _clock.Today = new DateOnly(2026, 4, 5);

        Assert.Equal(TakeBackAction.HiddenClass, (await Back(id, "2026-04-05")).Error?.Message);
        Assert.Equal("LEFT", Text($"SELECT status FROM student WHERE id = {id};"));
    }

    [Theory]
    [InlineData(Role.Principal, true, true, true)]
    [InlineData(Role.Admin, true, true, true)]
    [InlineData(Role.Accountant, false, false, false)]
    [InlineData(Role.AdmissionClerk, true, true, false)]
    [InlineData(Role.Receptionist, false, false, false)]
    [InlineData(Role.Teacher, false, false, false)]
    public async Task Each_role_may_move_a_student_only_as_the_table_says(Role role, bool section, bool leave, bool back)
    {
        var id = await Admit("Asha Rao");
        var user = new CurrentUser(1, "Test", role);

        var moved = await new ChangeSectionAction(_store).RunAsync(user, new SectionChange(id, Version(id), 13));
        var left = await new MarkLeftAction(_store, _clock).RunAsync(user, new Leaving(id, Version(id), _clock.Today, "x"));
        await Leave(id, "2026-04-01");
        _clock.Today = _clock.Today.AddDays(1);
        var returned = await new TakeBackAction(_store, _clock).RunAsync(user, new Returning(id, Version(id), _clock.Today));

        Assert.Equal((section, leave, back), (moved.IsSuccess, left.IsSuccess, returned.IsSuccess));
        Assert.All(
            new[] { moved, left, returned }.Where(result => !result.IsSuccess),
            result => Assert.Equal(AppErrorKind.Permission, result.Error!.Kind));
    }

    [Fact]
    public async Task The_fees_tab_shows_dues_receipts_discounts_and_opt_outs()
    {
        await Fees();
        var id = await Admit("Asha Rao");
        _clock.Today = new DateOnly(2026, 6, 15);
        Receipt(1, id, "2026-04-10", 1000);
        Receipt(2, id, "2026-05-10", 400);
        _pc.Execute($"UPDATE charge SET adjusted_paise = 20000 WHERE student_id = {id} AND due_date = '2026-07-10';");
        _pc.Execute($"INSERT INTO charge_adjustment (charge_id, kind, amount_paise, reason, approved_by, created_at, created_by) SELECT id, 'DISCOUNT', 20000, 'Merit', 1, {By} FROM charge WHERE student_id = {id} AND due_date = '2026-07-10';");

        var before = MoneyOf(id);
        Assert.True((await new OptOutAction(_charges).RunAsync(Principal, id, Tuition, "Staff child")).IsSuccess);
        var after = MoneyOf(id);

        Assert.Equal(
            [FeeStatus.Paid, FeeStatus.Overdue, FeeStatus.Overdue, FeeStatus.NotDueYet],
            before.Fees.Take(4).Select(fee => fee.StatusOn(_clock.Today)));
        Assert.Equal(FeeStatus.PartPaid, before.Fees[1].StatusOn(new DateOnly(2026, 5, 10)));

        // A fee due today can be paid now, so it is "due today" and not "not due yet"; the day before it is not due yet.
        Assert.Equal(
            [FeeStatus.DueToday, FeeStatus.NotDueYet],
            [before.Fees[3].StatusOn(before.Fees[3].DueOn), before.Fees[3].StatusOn(before.Fees[3].DueOn.AddDays(-1))]);
        Assert.Equal(Money.FromRupees(600), before.Fees[1].Unpaid);
        Assert.Equal((Money.FromRupees(800), Money.FromRupees(200)), (before.Fees[3].Net, before.Fees[3].Discount));
        Assert.False(before.Fees[1].IsCancelledByLeaving(new DateOnly(2026, 4, 1)));
        Assert.Equal(["P2", "P1"], before.Receipts.Select(receipt => receipt.Number));
        Assert.Equal(("Cash", "Valid"), (before.Receipts[0].Mode, before.Receipts[0].Status));
        Assert.Equal("Merit", Assert.Single(before.Discounts).Reason);
        Assert.Equal("Tuition", Assert.Single(before.CanOptOut).Name);
        Assert.Empty(before.OptOuts);
        Assert.Empty(after.CanOptOut);
        Assert.Equal("Staff child", Assert.Single(after.OptOuts).Reason);
        Assert.Equal(FeeStatus.Cancelled, after.Fees[^1].StatusOn(_clock.Today));
        Assert.Equal(Money.Zero, after.Fees[^1].Unpaid);
    }

    // TEST-110, DEC-102: what the Previous dues and Remove fine buttons need.
    [Fact]
    public async Task The_fees_tab_shows_previous_dues_and_marks_late_fines()
    {
        await Fees();
        var id = await Admit("Asha Rao");
        Assert.Equal(new PreviousDues(Money.Zero, false), MoneyOf(id).Previous);

        Assert.True((await new PreviousDuesAction(_charges).RunAsync(Principal, id, Money.FromRupees(3000), Money.Zero)).IsSuccess);
        _pc.Execute("UPDATE app_setting SET value = 'FIXED' WHERE key = 'fees.fine_type';");
        _pc.Execute("UPDATE app_setting SET value = '5000' WHERE key = 'fees.fine_amount_paise';");
        _clock.Today = new DateOnly(2026, 5, 1);
        var money = MoneyOf(id);

        Assert.Equal(new PreviousDues(Money.FromRupees(3000), false), money.Previous);
        var fine = Assert.Single(money.Fees, fee => fee.IsLateFine);
        Assert.Equal((new DateOnly(2026, 4, 10), Money.FromRupees(50)), (fine.DueOn, fine.Unpaid));

        var removed = await new RemoveFineAction(new LateFineRepository(_pc.Database, _clock))
            .RunAsync(Principal, id, fine.DueOn, Money.FromRupees(20), "Was ill");
        Assert.True(removed.IsSuccess, removed.Error?.Message);
        Assert.Equal(Money.FromRupees(30), Assert.Single(MoneyOf(id).Fees, fee => fee.IsLateFine).Unpaid);

        _pc.Execute($"UPDATE charge SET adjusted_paise = 100 WHERE student_id = {id} AND source = 'PREVIOUS_DUES';");
        Assert.False(MoneyOf(id).Previous.IsPaidTowards);
        Receipt(1, id, "2026-05-10", 1000);
        _pc.Execute($"INSERT INTO receipt_line (receipt_id, line_no, charge_id, head_name, period_label, amount_paise) SELECT 701, 2, id, 'Previous dues', period_label, 100 FROM charge WHERE student_id = {id} AND source = 'PREVIOUS_DUES';");
        Assert.True(MoneyOf(id).Previous.IsPaidTowards);
    }

    // BUG-230: only a daily fine of a fee that is still unpaid grows again after it is removed.
    [Theory]
    [InlineData("DAILY", true)]
    [InlineData("FIXED", false)]
    public async Task The_fees_tab_knows_which_late_fine_grows_again(string type, bool grows)
    {
        await Fees();
        var id = await Admit("Asha Rao");
        _pc.Execute($"UPDATE app_setting SET value = '{type}' WHERE key = 'fees.fine_type';");
        _pc.Execute("UPDATE app_setting SET value = '1000' WHERE key = 'fees.fine_amount_paise';");
        _clock.Today = new DateOnly(2026, 5, 1);
        var fine = Assert.Single(MoneyOf(id).Fees, fee => fee.IsLateFine);
        Assert.Equal(grows, fine.GrowsTomorrow);

        Assert.True((await new RemoveFineAction(new LateFineRepository(_pc.Database, _clock))
            .RunAsync(Principal, id, fine.DueOn, fine.Unpaid, "Was ill")).IsSuccess);

        Assert.Equal(grows, Assert.Single(MoneyOf(id).Fees, fee => fee.IsLateFine).GrowsTomorrow);
    }

    [Fact]
    public async Task The_history_is_in_plain_words()
    {
        await Fees();
        var id = await Admit("Asha Rao");
        var editor = new EditStudentAction(_store, new Photos(), _clock);
        var saved = (await editor.ReadAsync(Principal, id)).Value;
        await editor.RunAsync(Principal, Change(saved, "Asha R") with
        {
            Parents = [saved.Parents[0] with { Phone = "9111111111" }],
        });
        await new OptOutAction(_charges).RunAsync(Principal, id, Tuition, "Staff child");

        var history = (await new ReadProfileAction(_store).RunAsync(Principal, id)).Value.History!;

        Assert.Contains(history, line => line.What == "Student admitted" && line.Details.Contains("Gender: Female")
            && line.Details.Contains("Date of birth: 1 May 2016"));
        Assert.Contains(history, line => line.Details.Contains("Name: Asha Rao → Asha R"));
        Assert.Contains(history, line => line is { What: "Parent's details changed" } && line.Details.Contains("Phone: 9876500000 → 9111111111"));
        Assert.Contains(history, line => line is { What: "Opted out of a fee", Reason: "Staff child" } && line.Details.Contains("Fee: Tuition"));
        Assert.Contains(history, line => line.What == "Fees made" && line.Details.Contains("Total: ₹12,000"));
        Assert.Contains(history, line => line is { What: "Put in a class" } && line.Details.Any(detail => detail.StartsWith("Class: ", StringComparison.Ordinal)));
        Assert.DoesNotContain(history, line => line.What == "Changed");
        Assert.Equal("Student admitted", history[^1].What);
    }

    [Fact]
    public async Task A_document_is_read_only_with_its_own_student()
    {
        var id = await Admit("Asha Rao", documents: true);
        var other = await Admit("Binu Shah");
        var document = Assert.Single((await new ReadProfileAction(_store).RunAsync(Principal, id)).Value.Documents!);

        var read = await new ReadDocumentAction(_store).RunAsync(Principal, id, document.Id);
        var wrong = await new ReadDocumentAction(_store).RunAsync(Principal, other, document.Id);

        Assert.Equal(("birth.pdf", 9), (read.Value.FileName, read.Value.Content.Length));
        Assert.False(document.IsPicture);
        Assert.Equal("This document was not found.", wrong.Error?.Message);
        Assert.Null((await new ReadProfileAction(_store).RunAsync(Principal, other)).Value.Photo);
    }

    private long Tuition => Number("SELECT id FROM fee_head WHERE name = 'Tuition';");

    // 1,000 a month in Class 1 and 2,000 in Class 2, due on the 10th.
    private async Task Fees()
    {
        FeePlan Plan(long classId, long rupees) => new(
            new FeePlanKey(classId, null, Tuition), new FeeTiming(FeeFrequency.Monthly, 10), false, Money.FromRupees(rupees));

        var saved = await new SaveFeeAmountsAction(_setup).RunAsync(
            Principal, new FeeAmountChanges([Plan(1, 1000), Plan(2, 2000)], _setup.ReadAmounts().Value.Plans));
        Assert.True(saved.IsSuccess, saved.Error?.Message);
    }

    private async Task<long> Admit(
        string name, string phone = "9876500000", string? hindi = null, long section = 11, bool documents = false,
        long[]? subjects = null)
    {
        var admitted = await new AdmitStudentAction(_store, new Photos(), _clock).RunAsync(
            Principal,
            new Admission(
                new StudentDetails(name, hindi, new DateOnly(2016, 5, 1), Gender.Female, _clock.Today),
                [new ParentDetails(ParentRelation.Father, "Mohan", phone)],
                section, subjects, null, documents ? [1] : null,
                documents ? [new DocumentFile("Birth certificate", "birth.pdf", "%PDF-1.7 "u8.ToArray())] : null),
            continueAnyway: true);
        Assert.True(admitted.IsSuccess, admitted.Error?.Message);
        return admitted.Value.StudentId!.Value;
    }

    private Task<Result> Leave(long id, string day, string reason = "Moved", long? version = null) =>
        new MarkLeftAction(_store, _clock).RunAsync(Principal, new Leaving(id, version ?? Version(id), Date(day), reason));

    private Task<Result> Back(long id, string day) =>
        new TakeBackAction(_store, _clock).RunAsync(Principal, new Returning(id, Version(id), Date(day)));

    private async Task Correct(long id, DateOnly admitted)
    {
        var editor = new EditStudentAction(_store, new Photos(), _clock);
        var saved = (await editor.ReadAsync(Principal, id)).Value;
        var edited = await editor.RunAsync(Principal, new StudentChange(
            saved.Id, saved.RowVersion, saved.Student with { AdmissionDate = admitted }, saved.Parents));
        Assert.True(edited.IsSuccess, edited.Error?.Message);
    }

    // Every fee that is not cancelled, with its amount.
    private string Owed(long id) => Text(
        $"SELECT ifnull(group_concat(period_label || ' ' || net_paise), '') FROM (SELECT * FROM charge WHERE student_id = {id} AND cancelled_at IS NULL ORDER BY period_label);");

    private Task<Result> Section(long id, long section, params long[] subjects) =>
        new ChangeSectionAction(_store).RunAsync(Principal, new SectionChange(id, Version(id), section, subjects));

    private static StudentChange Change(StudentRecord saved, string name) =>
        new(saved.Id, saved.RowVersion, saved.Student with { FullName = name }, saved.Parents);

    private StudentMoney MoneyOf(long id) =>
        _store.Profile(id, new ProfileScope(null, false, false, true, false)).Value.Money!;

    // Students of the seeded data are left out by the class, the name or the status of each question.
    private async Task<long[]> Found(StudentFilter filter) =>
        (await new ReadStudentsAction(_store).RunAsync(Principal, filter)).Value.Rows
            .Where(row => row.ClassName.EndsWith('Q') || row.ClassName.EndsWith('R')).Select(row => row.Id).ToArray();

    private CurrentUser Teacher(long section)
    {
        _pc.Execute(
            $"""
            INSERT INTO staff (id, staff_no, full_name, designation, joined_on, created_at, created_by)
            VALUES (501, 'T501', 'Teacher', 'Teacher', '2020-04-01', {By});
            """);
        _pc.Execute($"UPDATE class_section SET class_teacher_id = 501 WHERE id = {section};");
        _pc.Execute($"INSERT INTO app_user (id, username, display_name, role, staff_id, password_hash, created_at, created_by) VALUES (601, 'teacher', 'Teacher', 'TEACHER', 501, 'x', {By});");
        return new CurrentUser(601, "Teacher", Role.Teacher);
    }

    private void Receipt(int id, long student, string dueOn, long rupees)
    {
        _pc.Execute(
            $$"""
            INSERT INTO receipt (id, receipt_no, financial_year_id, academic_year_id, student_id, receipt_date, total_paise,
                balance_after_paise, mode, split_mode, status, print_snapshot_json, request_id, created_at, created_by)
            VALUES ({{700 + id}}, 'P{{id}}', 1, 1, {{student}}, '2026-06-0{{id}}', {{rupees * 100}}, 0, 'CASH', 'A', 'VALID', '{}', 'p-{{id}}', {{By}});
            """);
        _pc.Execute(
            $"""
            INSERT INTO receipt_line (receipt_id, line_no, charge_id, head_name, period_label, amount_paise)
            SELECT {700 + id}, 1, id, 'Fee', period_label, {rupees * 100} FROM charge WHERE student_id = {student} AND due_date = '{dueOn}';
            """);
    }

    private List<string> Live(long student)
    {
        using var connection = _pc.Database.Open();
        return connection.Query<string>(
            $"SELECT due_date FROM charge WHERE student_id = {student} AND cancelled_at IS NULL ORDER BY due_date;").ToList();
    }

    private long Version(long id) => Number($"SELECT row_version FROM student WHERE id = {id};");

    private long Number(string sql) => _pc.Read<long>(sql);

    private string Text(string sql) => _pc.Read<string>(sql);

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private sealed class MovingClock : IClock
    {
        public DateOnly Today { get; set; } = new(2026, 4, 1);

        public DateTimeOffset UtcNow => new(Today.ToDateTime(new TimeOnly(6, 0)), TimeSpan.Zero);
    }

    private sealed class Photos : IPhotoShrinker
    {
        public Result<byte[]> Shrink(byte[] photo) => Result.Success<byte[]>([0xFF, 0xD8, 0xFF, 0xE0]);
    }
}
