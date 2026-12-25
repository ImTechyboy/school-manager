using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-060, TEST-234 and the rules of TASK-022 (DEC-53).</summary>
public sealed class FeeSetupStoreTests : IDisposable
{
    private const string By = "'2026-12-25T09:00:00Z', 1";

    private static readonly CurrentUser Principal = new(1, "System", Role.Principal);
    private static readonly FeeTiming Tenth = new(FeeFrequency.Monthly, 10);

    private readonly TestPc _pc = new("Sunrise School");
    private readonly FeeSetupStore _store;
    private readonly UnitOfWorkFactory _work;

    // The test data has one student in section A of the first class. The second class gets a section too.
    public FeeSetupStoreTests()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 1;");

        // The student has left, so saving amounts makes no fees by itself. ChargeRepositoryTests covers that.
        _pc.Execute("UPDATE enrolment SET left_on = joined_on;");
        _pc.Execute($"INSERT INTO class_section (id, academic_year_id, class_level_id, name, created_at, created_by) VALUES (2, 1, 2, 'A', {By});");
        var clock = new FixedClock();
        _store = new FeeSetupStore(_pc.Database, clock);
        _work = new UnitOfWorkFactory(_pc.Database, clock);
    }

    public void Dispose() => _pc.Dispose();

    // BUG-102. Today is 8 December: the last term is due on the 10th, and the 3rd has passed.
    [Fact]
    public async Task A_due_day_that_one_class_cannot_take_never_blocks_the_page()
    {
        var tuition = Type("Tuition");
        var exam = Type("Exam");
        var tenth = new FeeTiming(FeeFrequency.Term, 10, 3);
        var third = tenth with { DueDay = 3 };
        FeePlan Term(long classId, long type, long rupees, FeeTiming timing) => Plan(classId, type, rupees) with { Timing = timing };
        await Save(Term(1, tuition, 6000, tenth), Term(2, tuition, 6000, tenth), Term(1, exam, 100, tenth));
        Charge($"p.class_level_id = 1 AND p.fee_head_id = {tuition}");

        var change = new[] { Term(1, tuition, 6500, third), Term(2, tuition, 6500, third), Term(1, exam, 100, tenth) };
        var refused = await TrySave(change);

        Assert.Contains("cannot be changed to 3 now", refused.Error?.Message, StringComparison.Ordinal);

        // One due day for each fee type, and nothing of the refused change was kept.
        var plans = _store.ReadAmounts().Value.Plans;
        Assert.All(plans, plan => Assert.Equal(tenth, plan.Timing));
        Assert.DoesNotContain(plans, plan => plan.Amount == Money.FromRupees(6500));

        // And another fee type can still be changed.
        await Save([.. plans.Select(p => p.Key.FeeTypeId == exam ? p with { Amount = Money.FromRupees(200) } : p)]);
    }

    // BUG-104. The school year ends in April, so the last due date cannot move past the 30th.
    [Fact]
    public async Task A_due_day_that_the_last_month_does_not_have_is_refused_with_the_day_to_enter()
    {
        _pc.Execute("UPDATE academic_year SET start_date = '2026-05-01', end_date = '2027-04-30';");
        var tuition = Type("Tuition");
        await Save(Plan(1, tuition, 1000));
        Charge("1 = 1");
        var store = new FeeSetupStore(_pc.Database, new FixedClock(new DateOnly(2027, 3, 31)));
        var before = store.ReadAmounts().Value.Plans;
        Task<Result<FeeSave>> Day(int day) => new SaveFeeAmountsAction(store).RunAsync(
            Principal, new FeeAmountChanges([before[0] with { Timing = Tenth with { DueDay = day } }], before), 1);

        Assert.EndsWith(" has no later due date that can move to it. Enter 30 instead.", (await Day(31)).Error?.Message, StringComparison.Ordinal);
        Assert.True((await Day(30)).Value.Saved);
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM charge WHERE due_date = '2027-04-30';"));
    }

    // TEST-060
    [Fact]
    public async Task Copying_last_year_and_changing_one_class_changes_only_that_class()
    {
        var tuition = Type("Tuition");
        var exam = Type("Exam");
        await Save(Plan(1, tuition, 1000), Plan(2, tuition, 1200), Plan(1, exam, 300), Plan(2, exam, 350));
        NextYear();
        Hide(exam);

        var copied = (await new ReadLastYearAmountsAction(_store).RunAsync(Principal)).Value;
        Assert.Equal([(1L, tuition), (2L, tuition)], copied.Select(p => (p.Key.ClassId, p.Key.FeeTypeId)));
        await Save([.. copied.Select(p => p.Key.ClassId == 2 ? p with { Amount = Money.FromRupees(1500) } : p)]);

        var now = _store.ReadAmounts().Value;
        Assert.Equal("2027-28", now.Year);
        Assert.Equal([1000L, 1500L], now.Plans.Select(p => p.Amount.Paise / 100));
        Assert.All(now.Plans, p => Assert.Equal(Tenth, p.Timing));
        Assert.Equal("2027-04-10", _pc.Read<string>("SELECT min(due_date) FROM fee_plan_due d JOIN fee_plan p ON p.id = d.fee_plan_id WHERE p.academic_year_id = 2;"));
        Assert.Equal(1000 + 1200 + 300 + 350, _pc.Read<long>("SELECT sum(amount_paise) / 1200 FROM fee_plan_due d JOIN fee_plan p ON p.id = d.fee_plan_id WHERE p.academic_year_id = 1;"));

        // Another change of one class leaves the other's rows alone.
        var history = History("fee_plan");
        await Save([.. now.Plans.Select(p => p.Key.ClassId == 1 ? p with { Amount = Money.FromRupees(1100) } : p)]);
        Assert.Equal(history + 1, History("fee_plan"));
        Assert.Equal(1, _store.ReadAmounts().Value.Plans.Single(p => p.Key.ClassId == 2).Version);
    }

    [Fact]
    public async Task Without_a_year_before_there_is_nothing_to_copy() => Assert.Equal(
        ReadLastYearAmountsAction.Nothing, (await new ReadLastYearAmountsAction(_store).RunAsync(Principal)).Error!.Message);

    // TEST-234. Today is 8 December 2026.
    [Fact]
    public async Task With_a_fee_made_only_the_amount_and_due_day_of_later_dates_change()
    {
        var tuition = Type("Tuition");
        await Save(Plan(1, tuition, 1000));
        Charge("due_date IN ('2026-11-10', '2026-12-10', '2027-01-10', '2027-02-10')");
        Pay("2027-01-10", 100);
        var plan = Plan(1, tuition, 1000);

        Assert.Equal(
            "How often Tuition is charged cannot be changed now: students of Nursery already have this fee.",
            (await TrySave(plan with { Timing = new FeeTiming(FeeFrequency.Term, 10, 4) })).Error!.Message);
        Assert.Equal(
            "Who pays Tuition cannot be changed now: students of Nursery already have this fee.",
            (await TrySave(plan with { NewStudentsOnly = true })).Error!.Message);
        Assert.Equal(
            "The amount cannot be emptied: students of Nursery already have the fee Tuition.",
            (await TrySave()).Error!.Message);

        // The 5th has passed this month, so December keeps the 10th.
        var wanted = plan with { Amount = Money.FromRupees(1200), Timing = Tenth with { DueDay = 5 } };
        var asked = (await TrySave(wanted)).Value;
        Assert.Equal(new FeeSave(false, 2), asked);
        Assert.Equal("This changes 2 unbilled fees. Billed fees stay the same.", asked.Question);
        Assert.Equal(1000, Amount("2026-12-10"));
        Assert.Equal(new FeeSave(false, 2), (await TrySave(3, wanted)).Value);
        Assert.Equal(new FeeSave(true, 2), (await TrySave(2, wanted)).Value);

        Assert.Equal(1000, Amount("2026-11-10"));
        Assert.Equal(1200, Amount("2026-12-10"));
        Assert.Equal(1200, Amount("2027-01-05"));
        Assert.Equal(1200, Amount("2027-03-05"));
        Assert.Equal(8, _pc.Read<long>("SELECT count(*) FROM fee_plan_due WHERE amount_paise = 100000;"));

        // The page shows the new values, and saving them again changes nothing.
        var read = Assert.Single(_store.ReadAmounts().Value.Plans);
        Assert.Equal((1200L, 5), (read.Amount.Paise / 100, read.Timing.DueDay));
        var history = History("fee_plan");
        await Save(read);
        Assert.Equal(history, History("fee_plan"));

        // The student's fees follow: December and February. November is billed, and January has money towards it.
        Assert.Equal(2, _pc.Read<long>("SELECT count(*) FROM charge WHERE gross_paise = 100000 AND due_date IN ('2026-11-10', '2027-01-10');"));
        Assert.Equal(2, _pc.Read<long>("SELECT count(*) FROM charge WHERE gross_paise = 120000 AND due_date IN ('2026-12-10', '2027-02-05');"));
    }

    [Fact]
    public async Task A_due_date_today_is_billed_and_stays()
    {
        var plan = Plan(1, Type("Tuition"), 1000) with { Timing = Tenth with { DueDay = 8 } };
        await Save(plan);
        Charge("due_date = '2026-12-08'");

        Assert.Equal(new FeeSave(true, 0), (await TrySave(plan with { Amount = Money.FromRupees(900) })).Value);
        Assert.Equal(1000, Amount("2026-12-08"));
        Assert.Equal(900, Amount("2027-01-08"));
    }

    [Fact]
    public async Task A_change_that_can_reach_no_date_is_refused_and_not_quietly_dropped()
    {
        var once = Plan(1, Type("Exam"), 500) with { Timing = new FeeTiming(FeeFrequency.Once, 10) };
        await Save(once);
        Charge("1 = 1");

        Assert.Equal(
            "Exam of Nursery cannot be changed now: it has no due date after today that can change.",
            (await TrySave(once with { Amount = Money.FromRupees(600) })).Error!.Message);
        Assert.Equal(500, Amount("2026-04-10"));
    }

    [Fact]
    public async Task Without_fees_everything_about_a_plan_can_change()
    {
        var tuition = Type("Tuition");
        await Save(Plan(1, tuition, 1000));

        await Save(Plan(1, tuition, 4000) with { Timing = new FeeTiming(FeeFrequency.Term, 31, 3), NewStudentsOnly = true });

        Assert.Equal(3, _pc.Read<long>("SELECT count(*) FROM fee_plan_due WHERE amount_paise = 400000;"));
        Assert.Equal("2026-04-30,2026-08-31,2026-12-31", _pc.Read<string>("SELECT group_concat(due_date) FROM (SELECT due_date FROM fee_plan_due ORDER BY due_date);"));
        Assert.True(Assert.Single(_store.ReadAmounts().Value.Plans).NewStudentsOnly);

        await Save();
        Assert.Equal(0, _pc.Read<long>("SELECT count(*) FROM fee_plan_due;"));
        Assert.Equal(3, History("fee_plan"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-100)]
    [InlineData(100050)]
    public async Task An_amount_is_whole_rupees_above_zero(long paise)
    {
        var refused = await TrySave(Plan(1, Type("Tuition"), 1) with { Amount = new Money(paise) });

        Assert.Equal(SaveFeeAmountsAction.WrongAmount, refused.Error!.Message);
        Assert.Empty(_store.ReadAmounts().Value.Plans);
    }

    [Fact]
    public async Task A_fee_type_has_one_timing_for_all_classes()
    {
        var tuition = Type("Tuition");
        var other = Plan(2, tuition, 1000) with { Timing = Tenth with { DueDay = 5 } };

        Assert.Equal(SaveFeeAmountsAction.OneTiming, (await TrySave(Plan(1, tuition, 1000), other)).Error!.Message);
        Assert.Equal(
            SaveFeeAmountsAction.WrongDay,
            (await TrySave(other with { Timing = Tenth with { DueDay = 32 } })).Error!.Message);
    }

    // A year that does not start in April, saved and read back.
    [Fact]
    public async Task A_January_year_gets_its_own_months()
    {
        _pc.Execute("UPDATE academic_year SET label = '2027', start_date = '2027-01-01', end_date = '2027-12-31';");
        await Save(Plan(1, Type("Tuition"), 1000));

        Assert.Equal("January 2027-01-10", _pc.Read<string>("SELECT period_label || ' ' || due_date FROM fee_plan_due ORDER BY due_date LIMIT 1;"));
        Assert.Equal("December 2027-12-10", _pc.Read<string>("SELECT period_label || ' ' || due_date FROM fee_plan_due ORDER BY due_date DESC LIMIT 1;"));
    }

    [Fact]
    public async Task The_grid_has_a_row_for_each_stream_with_a_section_or_amounts()
    {
        _pc.Execute($"INSERT INTO class_section (academic_year_id, class_level_id, stream_id, name, created_at, created_by) VALUES (1, 14, 1, 'A', {By}), (1, 14, 1, 'B', {By}), (1, 14, 2, 'A', {By});");
        await Save(Plan(14, Type("Tuition"), 2000), Plan(14, Type("Tuition"), 2500) with { Key = new FeePlanKey(14, 1, Type("Tuition")) });

        var read = _store.ReadAmounts().Value;
        Assert.Equal(["Nursery", "LKG", "Class 11", "Class 11 Science", "Class 11 Commerce"], read.Classes.Select(c => c.Name));
        Assert.Equal([2000L, 2500L], read.Plans.Select(p => p.Amount.Paise / 100));

        // Previous dues, transport and the fines have no column.
        Assert.Equal(["Tuition", "Exam", "Computer"], read.Types.Select(t => t.Name));
    }

    [Fact]
    public async Task Someone_elses_change_is_not_overwritten()
    {
        var tuition = Type("Tuition");
        await Save(Plan(1, tuition, 1000));
        var read = _store.ReadAmounts().Value.Plans;
        await Save(Plan(1, tuition, 1100));

        var late = await new SaveFeeAmountsAction(_store).RunAsync(Principal, new FeeAmountChanges([Plan(1, tuition, 900)], read));
        var types = _store.ReadTypes().Value;
        Assert.True((await SaveTypes([.. types.Where(t => t.CanChange).Reverse()])).Value.Saved);
        var lateTypes = await SaveTypes([.. types.Where(t => t.CanChange)]);
        var discount = _store.ReadSiblingDiscount().Value;
        var save = new SaveSiblingDiscountAction(_store);
        Assert.True((await save.RunAsync(Principal, discount with { SecondChild = 1000 })).Value.Saved);
        var lateDiscount = await save.RunAsync(Principal, discount with { SecondChild = 500 });

        Assert.Equal(ConcurrentChange.Message, late.Error!.Message);
        Assert.Equal(ConcurrentChange.Message, lateTypes.Error!.Message);
        Assert.Equal(ConcurrentChange.Message, lateDiscount.Error!.Message);
        Assert.Equal(1100, _store.ReadAmounts().Value.Plans.Single().Amount.Paise / 100);
    }

    // Reordering, swapped names and a new type, with the fixed types keeping their places.
    [Fact]
    public async Task Fee_types_are_ordered_renamed_and_added_and_the_fixed_ones_stay()
    {
        await Save(Plan(1, Type("Tuition"), 1000));
        Charge("1 = 1");
        var types = _store.ReadTypes().Value.Where(t => t.CanChange).ToList();
        FeeType Of(string name) => types.Single(t => t.Name == name);

        // Moving and renaming change no fee, so nothing is asked.
        var saved = await SaveTypes(
            Of("Transport"),
            Of("Tuition") with { Name = "Exam" },
            Of("Exam") with { Name = " Tuition " },
            new FeeType(null, "Books", "किताबें", FeeKind.Regular, 1250, false, true),
            Of("Computer"));

        Assert.Equal(new FeeSave(true, 0), saved.Value);
        var after = _store.ReadTypes().Value;
        Assert.Equal(
            ["Previous dues", "Transport", "Exam", "Tuition", "Books", "Computer", "Late fine", "Bounce charge"],
            after.Select(t => t.Name));
        Assert.Equal(Of("Tuition").Id, after[2].Id);
        Assert.Equal(("किताबें", 1250, false), (after[4].HindiName, after[4].GstBasisPoints, after[4].SiblingDiscount));
        Assert.Equal(1, after[5].Version - Of("Computer").Version);
        Assert.Equal(1, after[0].Version);
        Assert.Equal(12, _pc.Read<long>("SELECT count(*) FROM charge WHERE gross_paise = 100000;"));

        // Nothing changed, so nothing is written.
        var history = History("fee_head");
        await SaveTypes([.. after.Where(t => t.CanChange)]);
        Assert.Equal(history, History("fee_head"));
    }

    [Fact]
    public async Task A_new_gst_rate_asks_about_unbilled_fees()
    {
        await Save(Plan(1, Type("Tuition"), 1000));
        Charge("1 = 1");
        List<FeeType> Changed(Func<FeeType, FeeType> change) =>
            [.. _store.ReadTypes().Value.Where(t => t.CanChange).Select(t => t.Name == "Tuition" ? change(t) : t)];

        // December to March are still to come.
        Assert.Equal(new FeeSave(false, 4), (await SaveTypes([.. Changed(t => t with { GstBasisPoints = 1800 })])).Value);
        Assert.Equal(0, _pc.Read<long>("SELECT sum(gst_rate_bp) FROM fee_head;"));
        var agreed = await new SaveFeeTypesAction(_store).RunAsync(Principal, Changed(t => t with { GstBasisPoints = 1800 }), 4);
        Assert.True(agreed.Value.Saved);
        Assert.Equal(1800, _pc.Read<long>("SELECT sum(gst_rate_bp) FROM fee_head;"));

        // Nobody has a sibling discount, so taking the mark away changes no fee and asks nothing.
        Assert.Equal(new FeeSave(true, 0), (await SaveTypes([.. Changed(t => t with { SiblingDiscount = false })])).Value);
    }

    [Fact]
    public async Task Fee_types_that_cannot_be_saved_are_refused_with_a_reason()
    {
        await Save(Plan(1, Type("Exam"), 500));
        var types = _store.ReadTypes().Value.Where(t => t.CanChange).ToList();
        FeeType[] With(string name, Func<FeeType, FeeType> change) => [.. types.Select(t => t.Name == name ? change(t) : t)];
        var fresh = new FeeType(null, "x", null, FeeKind.Regular, 0, true, true);

        async Task Refused(string message, params FeeType[] list) =>
            Assert.Equal(message, (await SaveTypes(list)).Error!.Message);

        await Refused("Exam cannot be hidden: classes pay it. Empty its class amounts first.", With("Exam", t => t with { Used = false }));
        await Refused("Transport cannot be hidden.", With("Transport", t => t with { Used = false }));
        await Refused("There is already a fee type called late FINE.", [.. types, fresh with { Name = "late FINE" }]);
        await Refused("There is already a fee type called tuition.", [.. types, fresh with { Name = "tuition" }]);
        await Refused("Enter the fee type's name.", [.. types, fresh with { Name = " \u200B " }]);
        await Refused(SaveFeeTypesAction.WrongPercent, With("Exam", t => t with { GstBasisPoints = 10001 }));
        await Refused(ConcurrentChange.Message, [.. types.Skip(1)]);
        Assert.Equal(7, _store.ReadTypes().Value.Count);

        // Once emptied, it can be hidden, and it comes back.
        await Save();
        Assert.True((await SaveTypes(With("Exam", t => t with { Used = false }))).Value.Saved);
        Assert.DoesNotContain(_store.ReadAmounts().Value.Types, t => t.Name == "Exam");
    }

    // The youngest of three: Asha (the test student) is the 1st child, then two more.
    [Fact]
    public async Task The_sibling_discount_counts_the_fees_of_the_children_it_changes()
    {
        await Save(Plan(1, Type("Tuition"), 1000));
        _pc.Execute($"INSERT INTO family (id, label, created_at, created_by) VALUES (1, 'Verma', {By});");
        _pc.Execute("UPDATE student SET family_id = 1;");
        _pc.Execute("UPDATE enrolment SET left_on = NULL;");

        foreach (var (id, born) in new[] { (2, "2017-01-01"), (3, "2016-01-01"), (4, "2018-01-01") })
        {
            _pc.Execute($"INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, family_id, created_at, created_by) VALUES ({id}, 'A{id}', 'Child {id}', 'c', '{born}', 'MALE', '2026-04-01', 1, {By});");
            _pc.Execute($"INSERT INTO enrolment (id, student_id, academic_year_id, class_section_id, joined_on, created_at, created_by) VALUES ({id}, {id}, 1, 1, '2026-04-01', {By});");
        }

        // Child 3 is the 2nd, with one unbilled fee. Children 2 and 4 are the 3rd and 4th, with two and three.
        Charge("due_date = '2027-01-10'", student: 1);
        Charge("due_date = '2027-01-10'", student: 3);
        Charge("due_date IN ('2027-01-10', '2027-02-10')", student: 2);
        Charge("due_date > '2027-01-01'", student: 4);
        var read = _store.ReadSiblingDiscount().Value;
        var save = new SaveSiblingDiscountAction(_store);

        Assert.Equal(new FeeSave(false, 1), (await save.RunAsync(Principal, read with { SecondChild = 1000 })).Value);
        Assert.Equal(new FeeSave(false, 5), (await save.RunAsync(Principal, read with { LaterChildren = 2000 })).Value);
        var both = read with { SecondChild = 1000, LaterChildren = 2000, OlderChildLeaves = SiblingLeaves.StopNextMonth };
        Assert.Equal(new FeeSave(true, 6), (await save.RunAsync(Principal, both, 6)).Value);

        var after = _store.ReadSiblingDiscount().Value;
        Assert.Equal((1000, 2000, SiblingLeaves.StopNextMonth), (after.SecondChild, after.LaterChildren, after.OlderChildLeaves));
        Assert.Equal(2, History("sibling_discount_rule"));
        Assert.Equal(1, History("app_setting"));
        Assert.Equal(SaveFeeTypesAction.WrongPercent, (await save.RunAsync(Principal, after with { SecondChild = 10001 })).Error!.Message);

        // No discount any more: the row stays, with 0.
        Assert.True((await save.RunAsync(Principal, after with { SecondChild = 0 }, 1)).Value.Saved);
        Assert.Equal(0, _store.ReadSiblingDiscount().Value.SecondChild);
    }

    [Fact]
    public async Task The_late_fine_and_the_other_rules_are_saved_with_their_history()
    {
        var save = new SaveLateFineAction(_work);
        var fine = new LateFineSettings(FineType.Daily, Money.FromRupees(10), 5, Money.FromRupees(200));

        Assert.Equal(SaveLateFineAction.NoAmount, (await save.RunAsync(Principal, fine with { Amount = Money.Zero })).Error!.Message);
        Assert.Equal(IndianFormat.WholeRupeesMessage, (await save.RunAsync(Principal, fine with { Maximum = new Money(50) })).Error!.Message);
        Assert.Equal(0, History("app_setting"));
        Assert.True((await save.RunAsync(Principal, fine)).IsSuccess);
        Assert.Equal(fine, (await new ReadLateFineAction(_work).RunAsync(Principal)).Value);
        Assert.Equal(4, History("app_setting"));

        var rules = new OtherFeeRules(MidYearJoiner.FullYear, Money.FromRupees(2000), Money.FromRupees(250));
        Assert.True((await new SaveOtherFeeRulesAction(_work).RunAsync(Principal, rules)).IsSuccess);
        Assert.Equal(rules, (await new ReadOtherFeeRulesAction(_work).RunAsync(Principal)).Value);
        Assert.Equal(7, History("app_setting"));
    }

    [Theory]
    [InlineData(Role.Accountant, true)]
    [InlineData(Role.Admin, false)]
    [InlineData(Role.AdmissionClerk, false)]
    [InlineData(Role.Receptionist, false)]
    [InlineData(Role.Teacher, false)]
    public async Task Only_the_principal_changes_fee_setup_and_the_accountant_sees_it(Role role, bool sees)
    {
        var user = new CurrentUser(1, "Test", role);
        var discount = _store.ReadSiblingDiscount().Value;

        Assert.Equal(sees, (await new ReadFeeTypesAction(_store).RunAsync(user)).IsSuccess);
        Assert.Equal(sees, (await new ReadFeeAmountsAction(_store).RunAsync(user)).IsSuccess);
        Assert.Equal(sees, (await new ReadSiblingDiscountAction(_store).RunAsync(user)).IsSuccess);
        Assert.Equal(sees, (await new ReadLateFineAction(_work).RunAsync(user)).IsSuccess);
        Assert.Equal(sees, (await new ReadOtherFeeRulesAction(_work).RunAsync(user)).IsSuccess);
        Result[] changes =
        [
            await new SaveFeeTypesAction(_store).RunAsync(user, []),
            await new SaveFeeAmountsAction(_store).RunAsync(user, new FeeAmountChanges([], [])),
            await new SaveSiblingDiscountAction(_store).RunAsync(user, discount),
            await new SaveLateFineAction(_work).RunAsync(user, new LateFineSettings(FineType.None, Money.Zero, 0, Money.Zero)),
            await new SaveOtherFeeRulesAction(_work).RunAsync(user, new OtherFeeRules(MidYearJoiner.FullYear, Money.Zero, Money.Zero)),
        ];
        Assert.All(changes, change => Assert.Equal(AppErrorKind.Permission, change.Error!.Kind));
    }

    private static FeePlan Plan(long classId, long type, long rupees) =>
        new(new FeePlanKey(classId, null, type), Tenth, false, Money.FromRupees(rupees));

    private long Type(string name) => _store.ReadTypes().Value.Single(t => t.Name == name).Id!.Value;

    private void Hide(long type) => _pc.Execute($"UPDATE fee_head SET is_active = 0 WHERE id = {type};");

    private long History(string entity) => _pc.Read<long>($"SELECT count(*) FROM audit_log WHERE entity = '{entity}';");

    private long Amount(string dueOn) => _pc.Read<long>($"SELECT amount_paise / 100 FROM fee_plan_due WHERE due_date = '{dueOn}';");

    private void NextYear()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 0;");
        _pc.Execute($"INSERT INTO academic_year (id, label, start_date, end_date, is_current, created_at, created_by) VALUES (2, '2027-28', '2027-04-01', '2028-03-31', 1, {By});");
        _pc.Execute($"INSERT INTO class_section (academic_year_id, class_level_id, name, created_at, created_by) VALUES (2, 1, 'A', {By}), (2, 2, 'A', {By});");
    }

    // Fees as TASK-025 will make them, one for each chosen due date of the plans.
    private void Charge(string where, int student = 1) => _pc.Execute(
        $"""
        INSERT INTO charge (student_id, enrolment_id, fee_head_id, fee_plan_due_id, source, period_label, due_date, gross_paise, created_at, created_by)
        SELECT {student}, {student}, p.fee_head_id, d.id, 'PLAN', d.period_label, d.due_date, d.amount_paise, {By}
        FROM fee_plan_due d JOIN fee_plan p ON p.id = d.fee_plan_id WHERE {where};
        """);

    private void Pay(string dueOn, long rupees)
    {
        _pc.Execute(
            $$"""
            INSERT INTO receipt (id, receipt_no, financial_year_id, academic_year_id, student_id, receipt_date, total_paise,
                balance_after_paise, mode, split_mode, status, print_snapshot_json, request_id, created_at, created_by)
            VALUES (77, 'R77', 1, 1, 1, '2026-12-08', {{rupees * 100}}, 0, 'CASH', 'A', 'VALID', '{}', 'receipt-77', {{By}});
            """);
        _pc.Execute(
            $"""
            INSERT INTO receipt_line (receipt_id, line_no, charge_id, head_name, period_label, amount_paise)
            SELECT 77, 1, id, 'Tuition', period_label, {rupees * 100} FROM charge WHERE due_date = '{dueOn}';
            """);
    }

    private async Task Save(params FeePlan[] plans)
    {
        var saved = await TrySave(plans);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.True(saved.Value.Saved);
    }

    private Task<Result<FeeSave>> TrySave(params FeePlan[] plans) => TrySave(null, plans);

    private Task<Result<FeeSave>> TrySave(long? agreedTo, params FeePlan[] plans) =>
        new SaveFeeAmountsAction(_store).RunAsync(Principal, new FeeAmountChanges(plans, _store.ReadAmounts().Value.Plans), agreedTo);

    private Task<Result<FeeSave>> SaveTypes(params FeeType[] types) =>
        new SaveFeeTypesAction(_store).RunAsync(Principal, types);

    private sealed class FixedClock(DateOnly today) : IClock
    {
        public FixedClock()
            : this(new DateOnly(2026, 12, 8))
        {
        }

        public DateTimeOffset UtcNow => new(today.ToDateTime(new TimeOnly(6, 0)), TimeSpan.Zero);

        public DateOnly Today => today;
    }
}
