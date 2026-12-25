using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-067, 068, 069, 208, 236, 237, 239 and the rules of TASK-025.</summary>
public sealed class ChargeRepositoryTests : IDisposable
{
    private const string By = "'2026-04-01T09:00:00Z', 1";

    private static readonly CurrentUser Principal = new(1, "System", Role.Principal);
    private static readonly FeeTiming Tenth = new(FeeFrequency.Monthly, 10);

    private readonly TestPc _pc = new("Sunrise School");
    private readonly MovingClock _clock = new();
    private readonly FeeSetupStore _setup;
    private readonly ChargeRepository _charges;
    private readonly StudentRepository _students;
    private int _receipt = 100;

    // Section 11 is Class 1's and section 12 is Class 2's (by id). The year is April 2026 to March 2027.
    public ChargeRepositoryTests()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 1, start_date = '2026-04-01', end_date = '2027-03-31';");
        _pc.Execute("UPDATE enrolment SET left_on = joined_on;");
        _pc.Execute($"INSERT INTO class_section (id, academic_year_id, class_level_id, name, created_at, created_by) VALUES (11, 1, 1, 'Q', {By}), (12, 1, 2, 'Q', {By});");
        Start("2026-04-01");
        _setup = new FeeSetupStore(_pc.Database, _clock);
        _charges = new ChargeRepository(_pc.Database, _clock);
        _students = new StudentRepository(_pc.Database, _clock);
    }

    public void Dispose() => _pc.Dispose();

    // TEST-067
    [Fact]
    public async Task Joining_in_August_owes_eight_months_or_all_twelve_for_the_full_year()
    {
        await Save(Plan(1, "Tuition", 1000));
        var from = await Admit("2026-08-20");
        FullYear();
        var all = await Admit("2026-08-20");

        Assert.Equal(8, Dues(from).Count);
        Assert.Equal("2026-08-20", Dues(from)[0]);
        Assert.Equal(12, Dues(all).Count);
        Assert.Equal(Enumerable.Repeat("2026-08-20", 5), Dues(all).Take(5));
        Assert.Equal("2026-09-10", Dues(all)[5]);
    }

    // TEST-068
    [Fact]
    public async Task A_higher_amount_in_October_changes_only_the_months_not_billed_yet()
    {
        await Save(Plan(1, "Tuition", 1000));
        var student = await Admit("2026-04-01");
        Pay(student, "2026-12-10", 100);
        On("2026-10-10");

        // October is due today. December has money towards it, although it is due later.
        var asked = await TrySave(null, Plan(1, "Tuition", 1200));
        Assert.Equal(new FeeSave(false, 4), asked.Value);
        Assert.Equal("This changes 4 unbilled fees. Billed fees stay the same.", asked.Value.Question);
        Assert.Equal(12_000, Total(student));

        Assert.True((await TrySave(4, Plan(1, "Tuition", 1200))).Value.Saved);
        Assert.Equal(12_800, Total(student));
        Assert.Equal(
            ["2026-11-10", "2027-01-10", "2027-02-10", "2027-03-10"],
            Rows($"SELECT due_date FROM charge WHERE student_id = {student} AND gross_paise = 120000 ORDER BY due_date;"));
    }

    // TEST-068, with the due day and a late joiner
    [Fact]
    public async Task A_new_due_day_never_comes_before_the_joining_day()
    {
        await Save(Plan(1, "Tuition", 1000));
        On("2026-10-05");
        var student = await Admit("2026-10-20");

        Assert.True((await TrySave(6, Plan(1, "Tuition", 1000) with { Timing = Tenth with { DueDay = 25 } })).Value.Saved);
        Assert.Equal("2026-10-25", Dues(student)[0]);
        Assert.True((await TrySave(6, Plan(1, "Tuition", 1000) with { Timing = Tenth with { DueDay = 15 } })).Value.Saved);
        Assert.Equal(["2026-10-20", "2026-11-15"], Dues(student).Take(2));
        Assert.Equal(new FeesMade(0, 0), await Create(student));
    }

    // TEST-208
    [Fact]
    public async Task A_school_that_starts_in_December_owes_previous_dues_and_nothing_older()
    {
        Start("2026-12-01");
        FullYear();
        await Save(Plan(1, "Tuition", 1000));
        On("2026-12-05");
        var old = await Admit("2024-04-01");
        await Dues(old, 5000);

        Assert.Equal(["2026-11-30", "2026-12-10", "2027-01-10", "2027-02-10", "2027-03-10"], Dues(old));

        On("2027-01-15");
        var joiner = await Admit("2027-01-15");
        Assert.Equal(12, Dues(joiner).Count);
        Assert.Equal("2027-01-15", Dues(joiner)[0]);
        Assert.Equal(["2027-02-10", "2027-03-10"], Dues(joiner).Skip(10));

        // The previous dues are paid first.
        using var connection = _pc.Database.Open();
        var fees = connection.Query<(long Id, string Due, long Paise, string Kind, long Priority)>(
            """
            SELECT c.id, c.due_date, c.net_paise, h.kind, h.priority FROM charge c JOIN fee_head h ON h.id = c.fee_head_id
            WHERE c.student_id = @old AND c.cancelled_at IS NULL ORDER BY c.due_date;
            """,
            new { old }).ToList();
        Assert.Equal("PREVIOUS_DUES", fees[0].Kind);
        var owed = fees.Select(fee => new DueDateFees(
            Date(fee.Due), [new FeeLine(fee.Id, new Money(fee.Paise), (int)fee.Priority)])).ToList();
        var paid = PaymentSplitter.Split(owed, Money.FromRupees(5000), SplitMode.PriorityOrder);
        Assert.Equal([new PaidLine(fees[0].Id, Money.FromRupees(5000))], paid.Where(line => line.Amount > Money.Zero));
    }

    // TEST-069
    [Fact]
    public async Task Leaving_on_15_December_cancels_only_the_unpaid_fees_after_it()
    {
        await Save(Plan(1, "Tuition", 1000));
        var student = await Admit("2026-04-01");
        Pay(student, "2027-02-10", 300);
        On("2027-01-20");
        _pc.Execute($"UPDATE enrolment SET left_on = '2026-12-15' WHERE student_id = {student};");

        // January was due already, but after the day the student left. February has money towards it.
        Assert.Equal(new FeesMade(0, 2), await Create(student));
        Assert.Equal(10, Dues(student).Count);
        Assert.Equal("2027-02-10", Dues(student)[^1]);
        Assert.Equal("2026-12-10", Dues(student)[^2]);
        Assert.Equal(
            ["2027-01-10 Left school", "2027-03-10 Left school"],
            Rows($"SELECT due_date || ' ' || cancel_reason FROM charge WHERE student_id = {student} AND cancelled_at IS NOT NULL ORDER BY due_date;"));
        Assert.Equal(new FeesMade(0, 0), await Create(student));
    }

    // TEST-236
    [Fact]
    public async Task A_fee_added_in_October_starts_after_today_for_those_who_have_fees()
    {
        await Save(Plan(1, "Tuition", 1000), Plan(2, "Tuition", 1000));
        var has = await Admit("2026-04-01");
        _pc.Execute("DELETE FROM fee_plan WHERE class_level_id = 2;");
        var none = await Admit("2026-04-01", 12);
        Assert.Empty(Dues(none));
        On("2026-10-10");

        FeePlan[] plans = [Plan(1, "Tuition", 1000), Plan(1, "Computer", 200), Plan(2, "Computer", 200)];
        var asked = await TrySave(null, plans);
        Assert.Equal(new FeeSave(false, 0, 17), asked.Value);
        Assert.Equal("This makes 17 new fees.", asked.Value.Question);
        Assert.Empty(Dues(none));

        Assert.True((await TrySave(17, plans)).Value.Saved);
        Assert.Equal(12, Dues(none).Count);
        Assert.Equal(
            ["2026-11-10", "2026-12-10", "2027-01-10", "2027-02-10", "2027-03-10"],
            Rows($"SELECT due_date FROM charge WHERE student_id = {has} AND gross_paise = 20000 ORDER BY due_date;"));

        // Changed and new fees in one question.
        var both = await TrySave(null, Plan(1, "Tuition", 1100), Plan(1, "Computer", 200), Plan(2, "Computer", 200), Plan(2, "Exam", 50));
        Assert.Equal(new FeeSave(false, 5, 5), both.Value);
        Assert.Equal(
            "This changes 5 unbilled fees. Billed fees stay the same. It also makes 5 new fees.", both.Value.Question);
    }

    // TEST-237
    [Fact]
    public async Task A_joiner_owes_the_term_they_join_in_but_not_the_ones_before()
    {
        await Save(Plan(1, "Tuition", 3000) with { Timing = new FeeTiming(FeeFrequency.Term, 10, 3) });

        Assert.Equal(["2026-05-15", "2026-08-10", "2026-12-10"], Dues(await Admit("2026-05-15")));
        Assert.Equal(["2026-09-15", "2026-12-10"], Dues(await Admit("2026-09-15")));
    }

    // TEST-239
    [Fact]
    public async Task A_corrected_admission_date_makes_missing_months_and_never_removes_a_billed_fee()
    {
        await Save(Plan(1, "Tuition", 1000));
        On("2026-10-20");
        var student = await Admit("2026-10-05");
        Assert.Equal("2026-10-10", Dues(student)[0]);

        On("2026-10-25");
        await Move(student, "2026-09-05");
        Assert.Equal(["2026-10-10", "2026-10-25", "2026-11-10"], Dues(student).Take(3));
        Assert.Equal(7, Dues(student).Count);
        Assert.Equal("Sep", Rows($"SELECT substr(period_label, 1, 3) FROM charge WHERE student_id = {student} AND due_date = '2026-10-25';").Single());

        await Move(student, "2026-11-20");
        Assert.Equal(["2026-10-10", "2026-10-25", "2026-11-20", "2026-12-10"], Dues(student).Take(4));
        Assert.Equal(7, Dues(student).Count);
    }

    // TEST-239
    [Fact]
    public async Task A_class_change_makes_only_later_fees_and_no_month_twice()
    {
        await Save(Plan(1, "Tuition", 1000), Plan(2, "Tuition", 1500), Plan(2, "Computer", 200));
        var billed = await Admit("2026-04-01");
        Pay(billed, "2026-11-10", 100);
        On("2026-10-20");
        var fresh = await Admit("2026-12-01");
        _pc.Execute($"UPDATE enrolment SET class_section_id = 12 WHERE student_id IN ({billed}, {fresh});");

        // November is billed in the old class. December to March move over, and Computer starts in November.
        Assert.Equal(new FeesMade(4 + 5, 4), await Create(billed));
        Assert.Equal(0, Number($"SELECT count(*) FROM (SELECT 1 FROM charge WHERE student_id = {billed} AND cancelled_at IS NULL GROUP BY fee_head_id, period_label HAVING count(*) > 1);"));
        Assert.Equal((8 * 1000) + (4 * 1500) + (5 * 200), Total(billed));

        // Nothing was billed, so everything is made again.
        Assert.Equal(new FeesMade(8, 4), await Create(fresh));
        Assert.Equal(4 * 1700, Total(fresh));
        Assert.Equal(new FeesMade(0, 0), await Create(null));
    }

    // TEST-240, BUG-149. The first fee was due on a joining day still to come, and its new day has passed.
    [Theory]
    [InlineData(false, 0, "2026-10-15", "2026-10-20", "2026-10-08", 6000)]
    [InlineData(true, 0, "2027-01-11", "2027-01-15", "2027-01-11", 12_000)]
    [InlineData(false, 3, "2026-05-12", "2026-05-20", "2026-05-11", 9000)]
    [InlineData(false, 0, "2027-03-12", "2027-03-20", "2027-03-05", 1000)]
    public async Task A_joining_day_corrected_to_an_earlier_one_never_loses_a_fee(
        bool fullYear, int terms, string today, string joined, string corrected, long owed)
    {
        if (fullYear)
        {
            FullYear();
        }

        await Save(terms == 0
            ? Plan(1, "Tuition", 1000)
            : Plan(1, "Tuition", 3000) with { Timing = new FeeTiming(FeeFrequency.Term, 10, terms) });
        On(today);
        var student = await Admit(joined);
        Assert.Equal(owed, Total(student));

        await Move(student, corrected);

        // Nobody is suddenly late.
        Assert.Equal((owed, today), (Total(student), Dues(student)[0]));
        Assert.Equal(new FeesMade(0, 0), await Create(student));
    }

    // DEC-64. The new class's day has passed, and the old class's has not: the month is owed once.
    [Fact]
    public async Task A_class_change_between_two_due_days_keeps_the_month()
    {
        var twentieth = Plan(2, "Tuition", 1000) with { Timing = Tenth with { DueDay = 20 } };
        await Save(Plan(1, "Tuition", 1500) with { Timing = twentieth.Timing }, twentieth);
        var student = await Admit("2026-04-01", 12);
        On("2026-10-15");
        _pc.Execute("UPDATE fee_plan_due SET due_date = substr(due_date, 1, 8) || '10' WHERE fee_plan_id IN (SELECT id FROM fee_plan WHERE class_level_id = 1);");
        _pc.Execute($"UPDATE enrolment SET class_section_id = 11 WHERE student_id = {student};");

        Assert.Equal(new FeesMade(6, 6), await Create(student));
        Assert.Equal((6 * 1000) + (6 * 1500), Total(student));
        Assert.Equal("2026-10-15", Dues(student)[6]);
    }

    // TEST-240
    [Fact]
    public async Task A_correction_to_a_new_admission_makes_the_fees_for_new_students_too()
    {
        var once = new FeeTiming(FeeFrequency.Once, 10);
        await Save(Plan(1, "Tuition", 1000), Plan(1, "Admission", 500) with { Timing = once, NewStudentsOnly = true });
        On("2026-06-20");
        var student = await Admit("2024-04-01");
        Assert.Equal(12_000, Total(student));

        await Move(student, "2026-06-05");
        Assert.Equal(12_500, Total(student));
        Assert.Equal(["2026-06-20"], Rows($"SELECT due_date FROM charge WHERE student_id = {student} AND gross_paise = 50000;"));
        Assert.Equal(new FeesMade(0, 0), await Create(student));
    }

    // TEST-240
    [Theory]
    [InlineData("2026-10-11", "2026-10-11", 12)]
    [InlineData("2026-12-20", "2026-12-20", 10)]
    [InlineData("2026-12-05", "2026-12-10", 10)]
    public async Task Undoing_an_opt_out_starts_with_the_month_running_today(string undone, string firstDue, int months)
    {
        await Save(Plan(1, "Computer", 200));
        var student = await Admit("2026-04-01");
        On("2026-10-08");
        var optOut = new OptOutAction(_charges);
        Assert.True((await optOut.RunAsync(Principal, student, Type("Computer"), "Mistake")).IsSuccess);
        Assert.Equal(6, Dues(student).Count);

        On(undone);
        Assert.True((await optOut.UndoAsync(Principal, student, Type("Computer"))).IsSuccess);
        Assert.Equal((months, firstDue), (Dues(student).Count, Dues(student)[6]));
        Assert.Equal(new FeesMade(0, 0), await Create(student));
    }

    // TEST-240. Without any other fee, the earlier months still stay away.
    [Fact]
    public async Task Undoing_an_opt_out_from_the_first_day_makes_no_earlier_term()
    {
        var student = await Admit("2026-04-01");
        var computer = Type("Computer");
        var optOut = new OptOutAction(_charges);
        Assert.True((await optOut.RunAsync(Principal, student, computer, "Mistake")).IsSuccess);
        await Save(Plan(1, "Computer", 600) with { Timing = new FeeTiming(FeeFrequency.Term, 10, 3) });
        On("2026-09-20");

        Assert.True((await optOut.UndoAsync(Principal, student, computer)).IsSuccess);
        Assert.Equal(["2026-09-20", "2026-12-10"], Dues(student));
        Assert.Equal(new FeesMade(0, 0), await Create(student));
    }

    // BUG-151
    [Fact]
    public async Task A_fee_due_today_is_billed_and_money_on_a_cancelled_receipt_does_not_count()
    {
        await Save(Plan(1, "Tuition", 1000));
        var student = await Admit("2026-04-01");
        Pay(student, "2027-01-10", 100);
        _pc.Execute("UPDATE receipt SET status = 'CANCELLED', status_reason = 'Wrong student', status_at = '2026-04-02T09:00:00Z', status_by = 1 WHERE receipt_no = 'R100';");
        On("2026-10-10");

        // November to March. October is due today.
        await Rate(1800, 5);
        Assert.Equal((7 * 1000) + (5 * 1180), Total(student));
    }

    // BUG-151
    [Fact]
    public async Task Saving_one_class_makes_no_fees_elsewhere_or_for_a_student_who_has_left()
    {
        var left = await Admit("2026-04-01");
        var other = await Admit("2026-04-01", 12);
        _pc.Execute($"UPDATE enrolment SET left_on = '2026-05-01' WHERE student_id = {left};");
        On("2026-06-01");

        // The other class has a new amount, but its student has no fees from it yet.
        await Save(Plan(1, "Exam", 100));
        _pc.Execute($"INSERT INTO fee_plan (academic_year_id, class_level_id, fee_head_id, frequency, applies_to, created_at, created_by) SELECT 1, 2, id, 'MONTHLY', 'ALL', {By} FROM fee_head WHERE name = 'Tuition';");
        _pc.Execute("INSERT INTO fee_plan_due (fee_plan_id, period_label, due_date, amount_paise) SELECT p.id, d.period_label, d.due_date, 100000 FROM fee_plan p, fee_plan_due d WHERE p.class_level_id = 2 AND d.fee_plan_id <> p.id;");
        var second = Plan(2, "Tuition", 1000);

        Assert.Equal(new FeeSave(true, 0), (await TrySave(null, second, Plan(1, "Exam", 100), Plan(1, "Tuition", 900))).Value);
        Assert.Equal((0, 0), (Total(left), Total(other)));
        Assert.Equal(new FeesMade(0, 0), await Create(left));
    }

    // BUG-151
    [Fact]
    public async Task Every_change_of_a_students_fees_is_in_the_history()
    {
        await Save(Plan(1, "Tuition", 1000));
        var student = await Admit("2026-04-01");
        Assert.Equal(["ADD"], Written());
        Assert.True((await TrySave(12, Plan(1, "Tuition", 1100))).Value.Saved);
        Assert.Equal(["ADD", "EDIT"], Written());
        _pc.Execute($"UPDATE enrolment SET left_on = '2026-12-15' WHERE student_id = {student};");
        await Create(student);
        Assert.Equal(["ADD", "EDIT", "CANCEL"], Written());

        List<string> Written() => Rows("SELECT action FROM audit_log WHERE entity = 'charge' ORDER BY id;");
    }

    [Fact]
    public async Task Admission_and_its_fees_are_saved_together_or_not_at_all()
    {
        await Save(Plan(1, "Tuition", 1000));
        Start("");
        var before = Number("SELECT count(*) FROM student;");
        var fees = Number("SELECT count(*) FROM charge;");
        var refused = await TryAdmit("2026-04-01");

        Assert.Equal(CreateChargesAction.FinishSetup, refused.Error?.Message);
        Assert.Equal((before, fees), (Number("SELECT count(*) FROM student;"), Number("SELECT count(*) FROM charge;")));

        // Something wrong with the fees also undoes the student.
        Start("2026-04-01");
        _pc.Execute("CREATE TRIGGER test_no_fee BEFORE INSERT ON charge BEGIN SELECT RAISE(ABORT, 'no'); END;");
        await Assert.ThrowsAnyAsync<Exception>(() => TryAdmit("2026-04-01"));
        Assert.Equal(before, Number("SELECT count(*) FROM student;"));
    }

    [Fact]
    public async Task Class_amounts_need_the_start_date_only_when_there_are_students()
    {
        Start("");
        await Save(Plan(1, "Tuition", 1000));
        Start("2026-04-01");
        await Admit("2026-04-01");
        Start("");

        Assert.Equal(CreateChargesAction.FinishSetup, (await TrySave(null, Plan(1, "Tuition", 1000), Plan(1, "Exam", 100))).Error?.Message);
        Assert.Equal(CreateChargesAction.FinishSetup, (await new CreateChargesAction(_charges).RunAsync(Principal)).Error?.Message);
        Assert.Single(_setup.ReadAmounts().Value.Plans);
    }

    [Theory]
    [InlineData("2026-08-31", 8, "2026-08-31")]
    [InlineData("2026-09-01", 7, "2026-09-10")]
    [InlineData("2027-03-31", 1, "2027-03-31")]
    public async Task The_month_of_joining_is_owed_whole(string joined, int months, string first)
    {
        await Save(Plan(1, "Tuition", 1000));
        var dues = Dues(await Admit(joined));

        Assert.Equal((months, first), (dues.Count, dues[0]));
    }

    [Fact]
    public async Task New_only_and_once_fees_follow_the_rule_and_a_class_without_amounts_owes_nothing()
    {
        var once = new FeeTiming(FeeFrequency.Once, 10);
        await Save(
            Plan(1, "Admission", 500) with { Timing = once, NewStudentsOnly = true },
            Plan(1, "Annual", 700) with { Timing = once });

        Assert.Equal(700, Total(await Admit("2024-04-01")));
        var joiner = await Admit("2026-11-20");
        Assert.Equal(1200, Total(joiner));
        Assert.Equal(["2026-11-20", "2026-11-20"], Dues(joiner));
        Assert.Empty(Dues(await Admit("2026-04-01", 12)));
    }

    [Fact]
    public async Task A_stream_gets_only_its_own_amounts()
    {
        var level = Number("SELECT id FROM class_level WHERE name = 'Class 11';");
        var streams = Rows("SELECT CAST(id AS TEXT) FROM stream ORDER BY id LIMIT 2;").Select(id => long.Parse(id, CultureInfo.InvariantCulture)).ToList();
        _pc.Execute($"INSERT INTO class_section (id, academic_year_id, class_level_id, stream_id, name, created_at, created_by) VALUES (21, 1, {level}, {streams[0]}, 'Q', {By}), (22, 1, {level}, {streams[1]}, 'R', {By});");
        var tuition = Plan(level, "Tuition", 2000);
        await Save(tuition with { Key = tuition.Key with { StreamId = streams[0] } });

        Assert.Equal(12, Dues(await Admit("2026-04-01", 21)).Count);
        Assert.Empty(Dues(await Admit("2026-04-01", 22)));
    }

    [Fact]
    public async Task Opting_out_cancels_only_unbilled_fees_and_can_be_undone()
    {
        await Save(Plan(1, "Tuition", 1000), Plan(1, "Computer", 200));
        var student = await Admit("2026-04-01");
        On("2026-10-20");
        var optOut = new OptOutAction(_charges);
        var computer = Type("Computer");

        Assert.Equal(OptOutAction.NoReason, (await optOut.RunAsync(Principal, student, computer, "  ")).Error?.Message);
        Assert.True((await optOut.RunAsync(Principal, student, computer, "Not in the lab")).IsSuccess);
        Assert.False((await optOut.RunAsync(Principal, student, computer, "Again")).IsSuccess);
        Assert.Equal(12_000 + (7 * 200), Total(student));
        Assert.Equal(new FeesMade(0, 0), await Create(student));

        // A later change of the amounts does not bring it back.
        Assert.True((await TrySave(null, Plan(1, "Tuition", 1000), Plan(1, "Computer", 300))).Value.Saved);
        Assert.Equal(12_000 + (7 * 200), Total(student));

        Assert.True((await optOut.UndoAsync(Principal, student, computer)).IsSuccess);
        Assert.False((await optOut.UndoAsync(Principal, student, computer)).IsSuccess);
        Assert.Equal(12_000 + (7 * 200) + (5 * 300), Total(student));
        Assert.False((await optOut.RunAsync(Principal, student, Number("SELECT id FROM fee_head WHERE kind = 'PREVIOUS_DUES';"), "x")).IsSuccess);
        Assert.Equal(2, Number("SELECT count(*) FROM audit_log WHERE entity = 'fee_opt_out';"));
    }

    [Fact]
    public async Task Previous_dues_can_be_corrected_until_money_is_paid()
    {
        var student = await Admit("2024-04-01");
        var action = new PreviousDuesAction(_charges);
        await Dues(student, 5000);
        await Dues(student, 4000);
        Assert.Equal(["2026-03-31"], Dues(student));
        Assert.Equal(4000, Total(student));

        await Dues(student, 0);
        Assert.Empty(Dues(student));
        await Dues(student, 3000);
        Assert.Equal(IndianFormat.WholeRupeesMessage, (await action.RunAsync(Principal, student, new Money(150))).Error?.Message);
        Assert.False((await action.RunAsync(Principal, student, Money.FromRupees(-5))).IsSuccess);

        Pay(student, "2026-03-31", 100);
        Assert.Equal(PreviousDuesAction.AlreadyPaid, (await action.RunAsync(Principal, student, Money.FromRupees(2000))).Error?.Message);
        Assert.Equal(PreviousDuesAction.AlreadyPaid, (await action.RunAsync(Principal, student, Money.Zero)).Error?.Message);
        Assert.Equal(3000, Total(student));
        Assert.Equal(4, Number("SELECT count(*) FROM audit_log WHERE entity = 'charge';"));
    }

    // DEC-61: whoever may import saves previous dues with the student, in one transaction.
    [Fact]
    public async Task An_import_can_save_previous_dues_inside_its_own_transaction()
    {
        var student = await Admit("2024-04-01");
        var clerk = new CurrentUser(1, "System", Role.AdmissionClerk);

        using (var unit = new UnitOfWork(_pc.Database, _clock))
        {
            Assert.True(ChargeRepository.WritePreviousDues(unit, _clock, clerk, student, Money.FromRupees(900)).IsSuccess);
        }

        Assert.Empty(Dues(student));

        using (var unit = new UnitOfWork(_pc.Database, _clock))
        {
            Assert.True(ChargeRepository.WritePreviousDues(unit, _clock, clerk, student, Money.FromRupees(900)).IsSuccess);
            unit.Commit();
        }

        Assert.Equal(900, Total(student));
    }

    [Fact]
    public async Task Gst_is_added_to_new_fees_and_a_new_rate_changes_unbilled_ones()
    {
        await Save(Plan(1, "Tuition", 1000));
        await Rate(500, 0);
        var student = await Admit("2026-04-01");
        Assert.Equal(12 * 1050, Total(student));

        On("2026-10-20");
        await Rate(1800, 5);
        Assert.Equal((7 * 1050) + (5 * 1180), Total(student));
        Assert.True((await TrySave(5, Plan(1, "Tuition", 2000))).Value.Saved);
        Assert.Equal((7 * 1050) + (5 * 2360), Total(student));
    }

    [Theory]
    [InlineData(Role.Accountant)]
    [InlineData(Role.Admin)]
    [InlineData(Role.AdmissionClerk)]
    [InlineData(Role.Receptionist)]
    [InlineData(Role.Teacher)]
    public async Task Only_the_principal_changes_what_a_student_owes(Role role)
    {
        var user = new CurrentUser(1, "Test", role);
        Result[] changes =
        [
            await new CreateChargesAction(_charges).RunAsync(user),
            await new PreviousDuesAction(_charges).RunAsync(user, 1, Money.FromRupees(10)),
            await new OptOutAction(_charges).RunAsync(user, 1, 1, "x"),
            await new OptOutAction(_charges).UndoAsync(user, 1, 1),
        ];

        Assert.All(changes, change => Assert.Equal(AppErrorKind.Permission, change.Error!.Kind));
    }

    private FeePlan Plan(long classId, string type, long rupees) =>
        new(new FeePlanKey(classId, null, Type(type)), Tenth, false, Money.FromRupees(rupees));

    // The seven fee types of a new school have no Computer, Admission or Annual, so they are added.
    private long Type(string name)
    {
        _pc.Execute($"INSERT INTO fee_head (name, kind, priority, created_at, created_by) SELECT '{name}', 'REGULAR', 50 + (SELECT count(*) FROM fee_head), {By} WHERE NOT EXISTS (SELECT 1 FROM fee_head WHERE name = '{name}');");
        return Number($"SELECT id FROM fee_head WHERE name = '{name}';");
    }

    private void On(string day) => _clock.Today = Date(day);

    private void Start(string day) => _pc.Execute($"UPDATE app_setting SET value = '{day}' WHERE key = 'fees.start_date';");

    private void FullYear() => _pc.Execute("UPDATE app_setting SET value = 'FULL_YEAR' WHERE key = 'fees.mid_year_joiner';");

    private async Task Rate(int basisPoints, long agreedTo)
    {
        var types = _setup.ReadTypes().Value.Where(type => type.CanChange)
            .Select(type => type.Name == "Tuition" ? type with { GstBasisPoints = basisPoints } : type).ToList();
        Assert.Equal(new FeeSave(true, agreedTo), (await new SaveFeeTypesAction(_setup).RunAsync(Principal, types, agreedTo)).Value);
    }

    private async Task Save(params FeePlan[] plans)
    {
        var saved = await TrySave(null, plans);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.True(saved.Value.Saved);
    }

    private Task<Result<FeeSave>> TrySave(long? agreedTo, params FeePlan[] plans) =>
        new SaveFeeAmountsAction(_setup).RunAsync(Principal, new FeeAmountChanges(plans, _setup.ReadAmounts().Value.Plans), agreedTo);

    private async Task<long> Admit(string joined, long section = 11)
    {
        var admitted = await TryAdmit(joined, section);
        Assert.True(admitted.IsSuccess, admitted.Error?.Message);
        return admitted.Value.StudentId!.Value;
    }

    private Task<Result<AdmitOutcome>> TryAdmit(string joined, long section = 11) =>
        new AdmitStudentAction(_students, new NoPhotos(), _clock).RunAsync(
            Principal,
            new Admission(
                new StudentDetails("Asha Rao", null, new DateOnly(2016, 5, 1), Gender.Female, Date(joined)),
                [new ParentDetails(ParentRelation.Father, "Mohan", "9876500000")],
                section),
            continueAnyway: true);

    private async Task Move(long student, string admitted)
    {
        var saved = _students.Read(student).Value;
        var moved = await new EditStudentAction(_students, new NoPhotos(), _clock).RunAsync(
            Principal,
            new StudentChange(student, saved.RowVersion, saved.Student with { AdmissionDate = Date(admitted) }, saved.Parents));
        Assert.True(moved.IsSuccess, moved.Error?.Message);
    }

    private async Task<FeesMade> Create(long? student)
    {
        var made = await new CreateChargesAction(_charges).RunAsync(Principal, student);
        Assert.True(made.IsSuccess, made.Error?.Message);
        return made.Value;
    }

    private async Task Dues(long student, long rupees)
    {
        var saved = await new PreviousDuesAction(_charges).RunAsync(Principal, student, Money.FromRupees(rupees));
        Assert.True(saved.IsSuccess, saved.Error?.Message);
    }

    // Money towards one fee.
    private void Pay(long student, string dueOn, long rupees)
    {
        var id = _receipt++;
        _pc.Execute(
            $$"""
            INSERT INTO receipt (id, receipt_no, financial_year_id, academic_year_id, student_id, receipt_date, total_paise,
                balance_after_paise, mode, split_mode, status, print_snapshot_json, request_id, created_at, created_by)
            VALUES ({{id}}, 'R{{id}}', 1, 1, {{student}}, '2026-04-02', {{rupees * 100}}, 0, 'CASH', 'A', 'VALID', '{}', 'r-{{id}}', {{By}});
            """);
        _pc.Execute(
            $"""
            INSERT INTO receipt_line (receipt_id, line_no, charge_id, head_name, period_label, amount_paise)
            SELECT {id}, 1, id, 'Fee', period_label, {rupees * 100} FROM charge WHERE student_id = {student} AND due_date = '{dueOn}' AND cancelled_at IS NULL;
            """);
    }

    private List<string> Dues(long student) => Rows(
        $"SELECT due_date FROM charge WHERE student_id = {student} AND cancelled_at IS NULL ORDER BY due_date;");

    private long Total(long student) => Number(
        $"SELECT coalesce(sum(net_paise), 0) / 100 FROM charge WHERE student_id = {student} AND cancelled_at IS NULL;");

    private long Number(string sql) => _pc.Read<long>(sql);

    private List<string> Rows(string sql)
    {
        using var connection = _pc.Database.Open();
        return connection.Query<string>(sql).ToList();
    }

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private sealed class MovingClock : IClock
    {
        public DateOnly Today { get; set; } = new(2026, 4, 1);

        public DateTimeOffset UtcNow => new(Today.ToDateTime(new TimeOnly(6, 0)), TimeSpan.Zero);
    }

    private sealed class NoPhotos : IPhotoShrinker
    {
        public Result<byte[]> Shrink(byte[] photo) => throw new NotSupportedException();
    }
}
