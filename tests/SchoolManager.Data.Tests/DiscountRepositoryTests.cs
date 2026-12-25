using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-071, TEST-072 and the rules of TASK-026.</summary>
public sealed class DiscountRepositoryTests : FeeTests
{
    private readonly DiscountRepository _discounts;
    private readonly CurrentUser _accountant;
    private readonly CurrentUser _second;

    public DiscountRepositoryTests()
    {
        _discounts = new DiscountRepository(_pc.Database, _clock);
        _accountant = Accountant(51);
        _second = Accountant(52);
        Limit(2000);
    }

    // TEST-070, saved
    [Fact]
    public async Task Sibling_and_manual_discounts_are_taken_one_after_the_other()
    {
        await Save(Plan(1, "Tuition", 1000));
        await Siblings(1000, 2000);
        var (_, second, third) = await Children();

        // One percentage for the 2nd child and one for every later one.
        Assert.Equal((12 * 900, 12 * 800), (Total(second), Total(third)));

        var given = await Give(Principal, second, 2000, null, "2026-04-01", "2026-04-30");
        Assert.True(given.Saved);
        Assert.Equal(new DiscountLine("April", Date("2026-04-10"), Money.FromRupees(900), Money.FromRupees(720)), given.Fees.Single());
        Assert.Equal((11 * 900) + 720, Total(second));
        Assert.Equal(1, Number("SELECT count(*) FROM audit_log WHERE entity = 'concession' AND reason = 'Scholarship';"));
    }

    // TEST-071
    [Fact]
    public async Task Many_small_discounts_cannot_get_past_the_limit()
    {
        await Save(Plan(1, "Tuition", 1000), Plan(1, "Exam", 500));
        var student = await Admit("2026-04-01");

        // 6 x 200 and 8 x 100 are exactly the limit, given by two people.
        Assert.True((await Give(_accountant, student, null, 200, "2026-04-01", "2026-09-30")).Saved);
        var second = await Give(_second, student, null, 100, "2026-04-01", "2026-11-30", "Exam");
        Assert.True(second.Saved);
        Assert.Equal(new LimitUse(Money.FromRupees(1200), Money.FromRupees(2000)), second.Limit);
        var total = Total(student);

        // One rupee more needs the principal, and nothing is saved until then.
        var over = await Give(_accountant, student, null, 1, "2026-12-01", "2026-12-31");
        Assert.Equal((false, true, Money.FromRupees(1)), (over.Saved, over.NeedsPrincipal, over.Given));
        Assert.Equal((total, 2), (Total(student), Number("SELECT count(*) FROM concession;")));

        var approved = await Give(_accountant, student, null, 1, "2026-12-01", "2026-12-31", approval: new Approval(Principal, "Agreed"));
        Assert.True(approved.Saved);
        Assert.Equal(total - 1, Total(student));
        Assert.Equal(1, Number("SELECT approved_by FROM charge_adjustment ORDER BY id DESC LIMIT 1;"));

        // What a principal approves or gives does not use up the accountants' limit.
        Assert.True((await Give(Principal, student, null, 500, "2026-12-01", "2026-12-31")).Saved);
        Assert.Equal(Money.FromRupees(2000), (await Form(student)).Limit.Used);

        // Another student has a limit of their own.
        Assert.True((await Give(_accountant, await Admit("2026-04-01"), null, 1000, "2026-04-01", "2026-05-31")).Saved);
    }

    [Fact]
    public async Task Two_accountants_at_once_cannot_both_use_the_last_rupees()
    {
        await Save(Plan(1, "Tuition", 1000));
        var student = await Admit("2026-04-01");
        Limit(300);

        var both = await Task.WhenAll(
            Give(_accountant, student, null, 200, "2026-04-01", "2026-04-30"),
            Give(_second, student, null, 200, "2026-05-01", "2026-05-31"));

        Assert.Single(both, one => one.Saved);
        Assert.Single(both, one => one.NeedsPrincipal);
        Assert.Equal(12_000 - 200, Total(student));
    }

    // BUG-114 and DEC-66
    [Fact]
    public async Task Every_school_year_has_its_own_limit_and_a_fee_counts_in_its_own_year()
    {
        await Save(Plan(1, "Tuition", 1000));
        var student = await Admit("2026-04-01");
        await Dues(student, 5000);
        Limit(500);
        Assert.True((await Give(_accountant, student, null, 100, "2026-04-01", "2026-05-31")).Saved);

        // The next year starts, with a fee of its own.
        _pc.Execute("UPDATE academic_year SET is_current = 0;");
        _pc.Execute($"INSERT INTO academic_year (id, label, start_date, end_date, is_current, created_at, created_by) VALUES (90, '2027-28', '2027-04-01', '2028-03-31', 1, {By});");
        _pc.Execute($"INSERT INTO class_section (id, academic_year_id, class_level_id, name, created_at, created_by) VALUES (91, 90, 2, 'Q', {By});");
        _pc.Execute($"INSERT INTO enrolment (id, student_id, academic_year_id, class_section_id, joined_on, created_at, created_by) VALUES (9100, {student}, 90, 91, '2027-04-01', {By});");
        _pc.Execute($"INSERT INTO charge (student_id, enrolment_id, fee_head_id, source, period_label, due_date, gross_paise, created_at, created_by) VALUES ({student}, 9100, {Type("Tuition")}, 'TRANSPORT', 'April', '2027-04-10', 100000, {By});");
        On("2027-04-15");
        Assert.Equal(Money.Zero, (await Form(student)).Limit.Used);

        // ₹300 is left of last year's limit, however often it is tried and whenever it is given.
        Assert.True((await Give(_accountant, student, null, 300, "2026-06-01", "2026-06-30")).Saved);

        foreach (var month in new[] { "2026-07-01", "2026-08-01" })
        {
            var over = await Give(_accountant, student, null, 1, month, month);
            Assert.Equal((false, true, Money.FromRupees(500)), (over.Saved, over.NeedsPrincipal, over.Limit.Used));
        }

        // This year's limit is still whole. One discount over both years needs room in both.
        Assert.Equal(Money.Zero, (await Form(student)).Limit.Used);
        Assert.True((await Give(_accountant, student, null, 100, "2027-04-01", "2027-04-30")).Saved);
        Assert.True((await Give(_accountant, student, null, 100, "2027-03-01", "2027-04-30")).NeedsPrincipal);

        // Previous dues have no year of their own, so they count in the year of the discount.
        var dues = (await Form(student)).Types.Single(type => type.IsPreviousDues);
        async Task<DiscountResult> OnDues(long rupees) => (await new AddDiscountAction(_discounts).RunAsync(
            _accountant,
            new NewDiscount(student, dues.Id, null, Money.FromRupees(rupees), dues.Fees[0].Month, dues.Fees[0].Month, "Help"))).Value;
        Assert.True((await OnDues(400)).Saved);
        Assert.True((await OnDues(1)).NeedsPrincipal);
        Assert.Equal(Money.FromRupees(500), (await Form(student)).Limit.Used);
    }

    // BUG-153
    [Theory]
    [InlineData("RECEPTION")]
    [InlineData("ADMIN")]
    public async Task What_an_accountant_gave_still_counts_after_a_change_of_role(string role)
    {
        await Save(Plan(1, "Tuition", 1000));
        var student = await Admit("2026-04-01");
        Limit(500);
        Assert.True((await Give(_accountant, student, null, 500, "2026-04-01", "2026-04-30")).Saved);
        _pc.Execute($"UPDATE app_user SET role = '{role}', is_active = 0 WHERE id = {_accountant.Id};");

        Assert.Equal(Money.FromRupees(500), (await Form(student)).Limit.Used);
        Assert.True((await Give(_second, student, null, 1, "2026-05-01", "2026-05-31")).NeedsPrincipal);
    }

    [Fact]
    public async Task Removed_fines_count_towards_the_limit_and_reversed_rows_do_not()
    {
        await Save(Plan(1, "Tuition", 1000));
        var student = await Admit("2026-04-01");
        Assert.True((await Give(_accountant, student, null, 1000, "2026-04-01", "2026-04-30")).Saved);
        _pc.Execute($"INSERT INTO charge (id, student_id, enrolment_id, fee_head_id, source, period_label, due_date, gross_paise, adjusted_paise, created_at, created_by) SELECT 9000, student_id, id, (SELECT id FROM fee_head WHERE kind = 'LATE_FINE'), 'LATE_FINE', 'Late fine', '2026-04-10', 10000, 9000, {By} FROM enrolment WHERE student_id = {student};");
        _pc.Execute($"INSERT INTO charge_adjustment (charge_id, kind, amount_paise, reason, approved_by, created_at, created_by) VALUES (9000, 'FINE_REMOVED', 9000, 'x', 51, {By});");
        Assert.Equal(Money.FromRupees(1090), (await Form(student)).Limit.Used);

        _pc.Execute("UPDATE charge_adjustment SET reversed_at = created_at, reversed_by = 1 WHERE charge_id <> 9000;");
        Assert.Equal(Money.FromRupees(90), (await Form(student)).Limit.Used);

        // A fee without a school year of its own counts in the year in which it was given.
        _pc.Execute("UPDATE charge SET enrolment_id = NULL WHERE id = 9000;");
        Assert.Equal(Money.FromRupees(90), (await Form(student)).Limit.Used);
        _pc.Execute("UPDATE charge_adjustment SET created_at = '2024-06-01T09:00:00Z' WHERE charge_id = 9000;");
        _pc.Execute($"INSERT INTO academic_year (id, label, start_date, end_date, is_current, created_at, created_by) VALUES (90, '2024-25', '2024-04-01', '2025-03-31', 0, {By});");
        Assert.Equal(Money.Zero, (await Form(student)).Limit.Used);
    }

    // TEST-072. The oldest leaves on 5 December, when December is not due yet.
    [Theory]
    [InlineData("KEEP_TO_YEAR_END", 4 * 900, 4 * 800)]
    [InlineData("STOP_NEXT_MONTH", 900 + (3 * 1000), 800 + (3 * 900))]
    public async Task When_the_oldest_leaves_the_discount_follows_the_schools_choice(string choice, long second, long third)
    {
        await Save(Plan(1, "Tuition", 1000));
        await Siblings(1000, 2000);
        var (oldest, b, c) = await Children();
        Choose(choice);
        On("2026-12-05");
        _pc.Execute($"UPDATE enrolment SET left_on = '2026-12-05' WHERE student_id = {oldest};");
        await Create(oldest);

        Assert.Equal((8 * 900) + second, Total(b));
        Assert.Equal((8 * 800) + third, Total(c));
        Assert.Equal(new FeesMade(0, 0), await Create(null));
        Assert.Equal(((8 * 900) + second, (8 * 800) + third), (Total(b), Total(c)));
    }

    [Fact]
    public async Task New_percentages_count_and_change_the_same_unbilled_fees()
    {
        await Save(Plan(1, "Tuition", 1000));
        await Siblings(1000, 0);
        var (oldest, second, third) = await Children();
        On("2026-10-10");
        _pc.Execute($"UPDATE enrolment SET left_on = '2026-10-10' WHERE student_id = {oldest};");
        await Create(oldest);

        // The oldest has left, but the school keeps the discount: 5 fees of each younger child (DEC-60).
        var save = new SaveSiblingDiscountAction(_setup);
        var read = _setup.ReadSiblingDiscount().Value;
        var wanted = read with { SecondChild = 1500, LaterChildren = 2000 };
        Assert.Equal(new FeeSave(false, 10), (await save.RunAsync(Principal, wanted)).Value);
        Assert.Equal(7 * 900 + 5 * 900, Total(second));
        Assert.Equal(new FeeSave(true, 10), (await save.RunAsync(Principal, wanted, 10)).Value);
        Assert.Equal(((7 * 900) + (5 * 850), (7 * 1000) + (5 * 800)), (Total(second), Total(third)));

        // The other choice changes fees too, so it asks as well.
        var stop = _setup.ReadSiblingDiscount().Value with { OlderChildLeaves = SiblingLeaves.StopNextMonth };
        Assert.Equal(new FeeSave(false, 10), (await save.RunAsync(Principal, stop)).Value);
    }

    [Fact]
    public async Task A_family_change_moves_the_discount_of_unbilled_fees_only()
    {
        await Save(Plan(1, "Tuition", 1000));
        await Siblings(1000, 2000);
        var first = await Admit("2026-04-01", born: "2014-01-01");
        On("2026-10-10");

        // An older child joins, so the first one is the 2nd child from November.
        var older = await Admit("2026-04-01", 11, "2012-01-01", first);
        Assert.Equal(((7 * 1000) + (5 * 900), 12_000), (Total(first), Total(older)));

        // The birth date was wrong: now the order turns round.
        var saved = _students.Read(older).Value;
        Assert.True((await new EditStudentAction(_students, new NoPhotos(), _clock).RunAsync(
            Principal,
            new StudentChange(older, saved.RowVersion, saved.Student with { DateOfBirth = Date("2015-01-01") }, saved.Parents))).IsSuccess);
        Assert.Equal((12_000, (7 * 1000) + (5 * 900)), (Total(first), Total(older)));
        Assert.Equal(2, Number("SELECT count(*) FROM audit_log WHERE entity = 'charge' AND reason = 'Discounts worked out again';"));
    }

    [Fact]
    public async Task The_sibling_mark_of_a_fee_type_changes_exactly_the_fees_it_counts()
    {
        await Save(Plan(1, "Tuition", 1000), Plan(1, "Exam", 100));
        await Siblings(1000, 1000);
        var (_, second, _) = await Children();
        On("2026-10-10");
        List<FeeType> Types() => [.. _setup.ReadTypes().Value.Where(type => type.CanChange)
            .Select(type => type.Name == "Exam" ? type with { SiblingDiscount = false } : type)];
        var save = new SaveFeeTypesAction(_setup);

        Assert.Equal(new FeeSave(false, 10), (await save.RunAsync(Principal, Types())).Value);
        Assert.Equal(new FeeSave(true, 10), (await save.RunAsync(Principal, Types(), 10)).Value);
        Assert.Equal((12 * 900) + (7 * 90) + (5 * 100), Total(second));
    }

    // DEC-63, and number 5 of BUG-151
    [Fact]
    public async Task A_new_amount_works_the_discounts_and_the_gst_out_again()
    {
        await Save(Plan(1, "Tuition", 1000));
        await Rate(1000, 0);
        await Siblings(1000, 0);
        var (_, student, _) = await Children();
        await Give(Principal, student, 2000, null, "2027-02-01", "2027-02-28");
        await Give(Principal, student, null, 500, "2027-03-01", "2027-03-31");
        Assert.Equal((720 + 72, 400 + 40), (Due(student, "2027-02-10"), Due(student, "2027-03-10")));
        On("2027-01-20");

        // February 1,800 - 360 = 1,440. March 1,800 - 500 = 1,300. Both and 10% GST.
        Assert.True((await TrySave(6, Plan(1, "Tuition", 2000))).Value.Saved);
        Assert.Equal((1584, 1430), (Due(student, "2027-02-10"), Due(student, "2027-03-10")));

        // A rupee discount is never more than what is left, and comes back when the fee grows again.
        Assert.True((await TrySave(6, Plan(1, "Tuition", 300))).Value.Saved);
        Assert.Equal(0, Due(student, "2027-03-10"));
        Assert.True((await TrySave(6, Plan(1, "Tuition", 1000))).Value.Saved);
        Assert.Equal((792, 440), (Due(student, "2027-02-10"), Due(student, "2027-03-10")));

        // Every fee has exactly the discounts that are not reversed.
        Assert.Equal(0, Number($"SELECT count(*) FROM charge c WHERE c.student_id = {student} AND c.adjusted_paise <> (SELECT coalesce(sum(a.amount_paise), 0) FROM charge_adjustment a WHERE a.charge_id = c.id AND a.reversed_at IS NULL);"));
    }

    [Fact]
    public async Task A_billed_fee_can_get_a_manual_discount_but_never_below_what_was_paid()
    {
        await Save(Plan(1, "Tuition", 1000));
        var student = await Admit("2026-04-01");
        Pay(student, "2026-04-10", 300);
        Pay(student, "2026-05-10", 1000);
        On("2026-06-20");

        var given = await Give(Principal, student, 10_000, null, "2026-04-01", "2026-06-30");

        // May is paid in full, so it is left out.
        Assert.Equal(["April", "June"], given.Fees.Select(fee => fee.Label));
        Assert.Equal((300, 1000, 0), (Due(student, "2026-04-10"), Due(student, "2026-05-10"), Due(student, "2026-06-10")));
        Assert.Equal(Money.FromRupees(1700), given.Given);
        Assert.Equal("There is nothing left to take off in these months.", (await TryGive(Principal, student, 1000, null, "2026-04-01", "2026-06-30")).Error?.Message);
    }

    [Fact]
    public async Task A_discount_on_a_billed_fee_keeps_its_old_gst_rate_and_older_discounts()
    {
        await Save(Plan(1, "Tuition", 1000));
        await Rate(1800, 0);
        var student = await Admit("2026-04-01");
        await Give(Principal, student, null, 100, "2026-04-01", "2026-04-30");
        On("2026-04-20");
        await Rate(0, 11);
        Assert.Equal(1062, Due(student, "2026-04-10"));

        await Give(Principal, student, 5000, null, "2026-04-01", "2026-04-30");
        Assert.Equal(450 + 81, Due(student, "2026-04-10"));
    }

    [Fact]
    public async Task Previous_dues_take_a_discount_and_it_follows_a_correction()
    {
        var student = await Admit("2024-04-01");
        await Dues(student, 5000);
        var type = Assert.Single((await Form(student)).Types);
        Assert.True(type.IsPreviousDues);
        var month = type.Fees.Single().Month;

        Assert.True((await new AddDiscountAction(_discounts).RunAsync(
            Principal, new NewDiscount(student, type.Id, 1000, null, month, month, "Old case"))).Value.Saved);
        Assert.Equal(4500, Total(student));
        await Dues(student, 300);
        Assert.Equal(270, Total(student));
        await Dues(student, 0);
        Assert.Equal((0, 0), (Total(student), Number($"SELECT count(*) FROM charge_adjustment a JOIN charge c ON c.id = a.charge_id WHERE c.student_id = {student} AND a.reversed_at IS NULL;")));
    }

    [Fact]
    public async Task A_standing_discount_moves_to_the_fees_of_a_new_class()
    {
        await Save(Plan(1, "Tuition", 1000), Plan(2, "Tuition", 2000));
        var student = await Admit("2026-04-01");
        await Give(_accountant, student, 1000, null, "2026-04-01", "2027-03-31");
        On("2026-10-20");
        _pc.Execute($"UPDATE enrolment SET class_section_id = 12 WHERE student_id = {student};");
        await Create(student);

        Assert.Equal((7 * 900) + (5 * 1800), Total(student));

        // The cancelled fees no longer count, and the new ones keep the accountant as the approver.
        Assert.Equal(Money.FromRupees((7 * 100) + (5 * 200)), (await Form(student)).Limit.Used);
    }

    [Fact]
    public async Task A_preview_saves_nothing_and_what_is_wrong_is_said()
    {
        await Save(Plan(1, "Tuition", 1000));
        var student = await Admit("2026-04-01");
        var action = new AddDiscountAction(_discounts);
        var discount = new NewDiscount(student, Type("Tuition"), 1000, null, Date("2026-04-01"), Date("2026-05-01"), " ");

        var preview = await action.PreviewAsync(_accountant, discount);
        Assert.Equal((false, false, 2), (preview.Value.Saved, preview.Value.NeedsPrincipal, preview.Value.Fees.Count));
        Assert.Equal((0, 12_000), (Number("SELECT count(*) FROM concession;"), Total(student)));

        async Task Wrong(string message, NewDiscount one) =>
            Assert.Equal(message, (await action.RunAsync(_accountant, one)).Error?.Message);
        var good = discount with { Reason = "Help" };
        await Wrong(AddDiscountAction.NoReason, discount);
        await Wrong(AddDiscountAction.NoFeeType, good with { FeeTypeId = 0 });
        await Wrong(AddDiscountAction.WrongPercent, good with { BasisPoints = 0 });
        await Wrong(AddDiscountAction.WrongPercent, good with { BasisPoints = 10_001 });
        await Wrong(AddDiscountAction.WrongPercent, good with { Amount = Money.FromRupees(5) });
        await Wrong(IndianFormat.WholeRupeesMessage, good with { BasisPoints = null, Amount = new Money(150) });
        await Wrong(AddDiscountAction.WrongMonths, good with { To = Date("2026-03-01") });
        Assert.Equal(PrincipalApproval.NotPrincipal, (await action.RunAsync(_accountant, good, new Approval(_second, "x"))).Error?.Message);
    }

    // TASK-040: leaving cancels the fees and their discounts, and coming back brings both back.
    [Fact]
    public async Task A_student_who_comes_back_has_the_discount_again()
    {
        await Save(Plan(1, "Tuition", 1000));
        On("2026-04-01");
        var student = await Admit("2026-04-01");
        await Give(Principal, student, 1000, null, "2026-04-01", "2027-03-31");
        On("2026-06-20");
        long Version() => Number($"SELECT row_version FROM student WHERE id = {student};");
        var left = await new MarkLeftAction(_students, _clock).RunAsync(
            Principal, new Leaving(student, Version(), Date("2026-06-20"), "Moved"));
        Assert.True(left.IsSuccess, left.Error?.Message);
        Assert.Equal(2700, Total(student));

        On("2026-09-15");
        var back = await new TakeBackAction(_students, _clock).RunAsync(
            Principal, new Returning(student, Version(), Date("2026-09-15")));

        // April to June, and September to March, each at 900.
        Assert.True(back.IsSuccess, back.Error?.Message);
        Assert.Equal(9000, Total(student));
        Assert.Equal((false, Money.FromRupees(1000)), ((await List(student)).Single().IsEnded, (await List(student)).Single().TakenOff));
    }

    // DEC-68: a wrong leaving is undone with the discounts too, and they count towards the limit again.
    [Fact]
    public async Task Undoing_a_leaving_puts_the_discount_of_a_billed_fee_back()
    {
        await Save(Plan(1, "Tuition", 1000));
        On("2026-04-01");
        var student = await Admit("2026-04-01");
        await Give(_accountant, student, 1000, null, "2026-04-01", "2027-03-31");
        On("2026-04-20");
        await Give(_accountant, student, null, 50, "2026-04-01", "2026-04-30");
        var before = (Total(student), Due(student, "2026-05-10"), (await Form(student)).Limit.Used);
        var given = await List(student);
        long Version() => Number($"SELECT row_version FROM student WHERE id = {student};");

        Assert.True((await new MarkLeftAction(_students, _clock).RunAsync(
            Principal, new Leaving(student, Version(), Date("2026-04-05"), "Moved"))).IsSuccess);
        Assert.Equal((0, Money.Zero), (Total(student), (await Form(student)).Limit.Used));
        Assert.True((await new TakeBackAction(_students, _clock).RunAsync(
            Principal, new Returning(student, Version(), Date("2026-04-06")))).IsSuccess);

        Assert.Equal((10_750, 900, Money.FromRupees(1250)), before);
        Assert.Equal(before, (Total(student), Due(student, "2026-05-10"), (await Form(student)).Limit.Used));
        Assert.Equal(given, await List(student));
    }

    [Fact]
    public async Task The_students_history_tells_of_the_discount_in_plain_words()
    {
        await Save(Plan(1, "Tuition", 1000));
        On("2026-04-01");
        var student = await Admit("2026-04-01");
        await Give(Principal, student, 1250, null, "2026-04-01", "2027-03-31");
        await Give(Principal, student, null, 100, "2026-04-01", "2026-04-30");
        var given = await List(student);
        Assert.True((await new EndDiscountAction(_discounts).RunAsync(Principal, given[1].Id, "Job found")).IsSuccess);
        Assert.True((await new CancelDiscountAction(_discounts).RunAsync(Principal, given[0].Id, "Wrong child")).IsSuccess);

        var history = _students.Profile(student, new ProfileScope(null, true, true, true, true)).Value.History!;

        Assert.Contains(history, line => line is { What: "Discount given", Reason: "Scholarship" }
            && line.Details.Contains("Percentage: 12.5%") && line.Details.Contains("Fee: Tuition") && line.Details.Contains("Taken off: ₹1,500"));
        Assert.Contains(history, line => line is { What: "Discount given" } && line.Details.Contains("Amount: ₹100"));
        Assert.Contains(history, line => line is { What: "Discount ended", Reason: "Job found" });
        Assert.Contains(history, line => line is { What: "Discount cancelled", Reason: "Wrong child" } && line.Details.Contains("Owed after: ₹12,000"));
        // The history must not tell an admin about money.
        var admin = await new ReadProfileAction(_students).RunAsync(new CurrentUser(1, "Test", Role.Admin), student);
        Assert.DoesNotContain(admin.Value.History!, line => line.What.StartsWith("Discount", StringComparison.Ordinal));
    }

    // TEST-242 (DEC-67): April is paid, May is billed and unpaid, and June to March are still to come.
    [Fact]
    public async Task Ending_keeps_billed_fees_and_cancelling_also_opens_the_unpaid_ones()
    {
        await Save(Plan(1, "Tuition", 1000));
        Limit(1200);
        var end = new EndDiscountAction(_discounts);
        var cancel = new CancelDiscountAction(_discounts);
        async Task<(long Student, long Discount)> Discounted()
        {
            On("2026-04-01");
            var student = await Admit("2026-04-01");
            Assert.True((await Give(_accountant, student, 1000, null, "2026-04-01", "2027-03-31")).Saved);
            Pay(student, "2026-04-10", 900);
            On("2026-05-20");
            return (student, (await List(student)).Single().Id);
        }

        var (ended, first) = await Discounted();
        var preview = (await end.PreviewAsync(_accountant, first)).Value;
        Assert.Equal((false, 10, Money.FromRupees(9900), Money.FromRupees(10_900)),
            (preview.Saved, preview.Fees.Count, preview.OwesBefore, preview.OwesAfter));
        Assert.Equal((10_800, true), (Total(ended), (await List(ended)).Single().CanEnd));
        Assert.Equal(AddDiscountAction.NoReason, (await end.RunAsync(_accountant, first, " ")).Error?.Message);

        Assert.True((await end.RunAsync(_accountant, first, "Job found")).Value.Saved);
        Assert.Equal((900, 900, 1000), (Due(ended, "2026-04-10"), Due(ended, "2026-05-10"), Due(ended, "2026-06-10")));
        Assert.Equal(Money.FromRupees(200), (await Form(ended)).Limit.Used);
        var line = (await List(ended)).Single();
        Assert.Equal((true, true, Money.FromRupees(200), "Scholarship"), (line.IsEnded, line.CanCancel, line.TakenOff, line.Reason));
        Assert.Equal("This discount has already ended.", (await end.RunAsync(_accountant, first, "x")).Error?.Message);

        // It stays ended when the fees are looked at again.
        Assert.Equal(new FeesMade(0, 0), await Create(null));
        Assert.Equal(11_800, Total(ended));

        var (mistake, second) = await Discounted();
        Assert.False((await cancel.PreviewAsync(_accountant, second)).IsSuccess);
        Assert.Equal(AppErrorKind.Permission, (await cancel.RunAsync(_accountant, second, "Wrong child")).Error?.Kind);
        Assert.Equal(10_800, Total(mistake));

        var done = (await cancel.RunAsync(Principal, second, "Wrong child")).Value;
        Assert.Equal((11, Money.FromRupees(11_000)), (done.Fees.Count, done.OwesAfter));
        Assert.Equal((900, 1000, 1000), (Due(mistake, "2026-04-10"), Due(mistake, "2026-05-10"), Due(mistake, "2026-06-10")));
        Assert.Equal(Money.FromRupees(100), (await Form(mistake)).Limit.Used);
        Assert.Equal((true, false), ((await List(mistake)).Single().IsEnded, (await List(mistake)).Single().CanCancel));
        Assert.Equal(
            "Every fee with this discount is already paid, so it cannot be cancelled.",
            (await cancel.RunAsync(Principal, second, "Again")).Error?.Message);
        Assert.Equal("This discount was not found.", (await cancel.RunAsync(Principal, 999, "x")).Error?.Message);
        Assert.Equal(1, Number($"SELECT count(*) FROM audit_log WHERE entity = 'concession' AND entity_id = {second} AND reason = 'Wrong child';"));

        // An ended discount that is still on a billed fee can be cancelled afterwards.
        Assert.True((await cancel.RunAsync(Principal, first, "Never agreed")).Value.Saved);
        Assert.Equal(1000, Due(ended, "2026-05-10"));
    }

    // DEC-68: ₹300 of ₹1,000 is paid in April, and May is paid off at the lower price.
    [Fact]
    public async Task A_mistake_on_a_part_paid_fee_is_put_right_but_a_fee_paid_off_since_stays_closed()
    {
        await Save(Plan(1, "Tuition", 1000));
        var student = await Admit("2026-04-01");
        Pay(student, "2026-04-10", 300);
        On("2026-04-15");
        await Give(Principal, student, 10_000, null, "2026-04-01", "2026-04-30");
        await Give(Principal, student, 1000, null, "2026-05-01", "2026-05-31");
        On("2026-04-16");
        Pay(student, "2026-05-10", 900);
        Assert.Equal((300, 900), (Due(student, "2026-04-10"), Due(student, "2026-05-10")));
        var given = await List(student);
        Assert.Equal([false, true], given.Select(one => one.CanCancel));

        var cancel = new CancelDiscountAction(_discounts);
        Assert.Equal(
            "Every fee with this discount is already paid, so it cannot be cancelled.",
            (await cancel.RunAsync(Principal, given[0].Id, "Mistake")).Error?.Message);
        var done = (await cancel.RunAsync(Principal, given[1].Id, "Mistake")).Value;

        Assert.Equal(Money.FromRupees(700), done.OwesAfter - done.OwesBefore);
        Assert.Equal((1000, 900), (Due(student, "2026-04-10"), Due(student, "2026-05-10")));
    }

    [Fact]
    public async Task Cancelling_takes_away_only_that_discount_and_works_the_gst_out()
    {
        await Save(Plan(1, "Tuition", 1000));
        await Rate(1800, 0);
        await Siblings(1000, 0);
        var (_, student, _) = await Children();
        await Give(Principal, student, 10_000, null, "2026-04-01", "2026-04-30");
        var mistake = (await List(student)).Single().Id;
        await Give(Principal, student, null, 100, "2026-05-01", "2026-05-31");
        await Give(Principal, student, 5000, null, "2026-05-01", "2026-05-31");
        var hundred = (await List(student)).Single(one => one.Amount is not null).Id;
        On("2026-05-20");
        Assert.Equal((0, 472), (Due(student, "2026-04-10"), Due(student, "2026-05-10")));

        // A 100% discount left nothing to pay, but nobody paid, so it can be cancelled: 900 and 18% GST.
        var cancel = new CancelDiscountAction(_discounts);
        Assert.True((await cancel.RunAsync(Principal, mistake, "Mistake")).Value.Saved);
        Assert.Equal(1062, Due(student, "2026-04-10"));

        // The other discount of May keeps its ₹400: 900 - 400 = 500 and GST.
        Assert.True((await cancel.RunAsync(Principal, hundred, "Mistake")).Value.Saved);
        Assert.Equal(590, Due(student, "2026-05-10"));
    }

    // BUG-155
    [Fact]
    public async Task Previous_dues_get_no_sibling_discount_and_keep_a_manual_one_in_a_later_year()
    {
        _pc.Execute("UPDATE fee_head SET sibling_discount_applies = 1 WHERE kind = 'PREVIOUS_DUES';");
        await Siblings(1000, 1000);
        var (_, student, _) = await Children();
        await Dues(student, 5000);
        await Dues(student, 4000);
        Assert.Equal(4000, Total(student));
        var type = (await Form(student)).Types.Single();
        var month = type.Fees.Single().Month;
        Assert.True((await new AddDiscountAction(_discounts).RunAsync(
            Principal, new NewDiscount(student, type.Id, 1000, null, month, month, "Old case"))).Value.Saved);

        _pc.Execute("UPDATE academic_year SET is_current = 0;");
        _pc.Execute($"INSERT INTO academic_year (id, label, start_date, end_date, is_current, created_at, created_by) VALUES (90, '2027-28', '2027-04-01', '2028-03-31', 1, {By});");
        On("2027-04-15");
        await Dues(student, 3000);
        Assert.Equal(2700, Total(student));
    }

    [Fact]
    public async Task An_ended_discount_stays_on_corrected_previous_dues()
    {
        var student = await Admit("2026-04-01");
        await Dues(student, 5000);
        var type = (await Form(student)).Types.Single();
        var month = type.Fees.Single().Month;
        Assert.True((await new AddDiscountAction(_discounts).RunAsync(
            Principal, new NewDiscount(student, type.Id, 1000, null, month, month, "Old case"))).Value.Saved);
        var discount = (await List(student)).Single().Id;

        Assert.Empty((await new EndDiscountAction(_discounts).RunAsync(_accountant, discount, "Over")).Value.Fees);
        await Dues(student, 3000);
        Assert.Equal(2700, Total(student));
        Assert.True((await new CancelDiscountAction(_discounts).RunAsync(Principal, discount, "Wrong")).Value.Saved);
        await Dues(student, 4000);
        Assert.Equal(4000, Total(student));
    }

    [Theory]
    [InlineData(Role.Principal, true)]
    [InlineData(Role.Accountant, true)]
    [InlineData(Role.Admin, false)]
    [InlineData(Role.AdmissionClerk, false)]
    [InlineData(Role.Receptionist, false)]
    [InlineData(Role.Teacher, false)]
    public async Task Only_the_principal_and_an_accountant_give_discounts(Role role, bool allowed)
    {
        await Save(Plan(1, "Tuition", 1000));
        var student = await Admit("2026-04-01");
        var user = new CurrentUser(1, "Test", role);
        var given = await new AddDiscountAction(_discounts).RunAsync(
            user, new NewDiscount(student, Type("Tuition"), 1000, null, Date("2026-04-01"), Date("2026-04-01"), "Help"));

        Assert.Equal(allowed, given.IsSuccess);
        Assert.Equal(allowed, (await new ReadDiscountFormAction(_discounts).RunAsync(user, student)).IsSuccess);
        var list = await new ReadDiscountsAction(_discounts).RunAsync(user, student);
        Assert.Equal(allowed, list.IsSuccess);
        var id = allowed ? list.Value.Single().Id : 1;
        Assert.Equal(role == Role.Principal, (await new CancelDiscountAction(_discounts).PreviewAsync(user, id)).IsSuccess);
        Assert.Equal(allowed, (await new EndDiscountAction(_discounts).RunAsync(user, id, "Over")).IsSuccess);
    }

    // The oldest, the 2nd and the 3rd child, all in Class 1 from April.
    private async Task<(long Oldest, long Second, long Third)> Children()
    {
        var oldest = await Admit("2026-04-01", 11, "2012-01-01");
        var second = await Admit("2026-04-01", 11, "2014-01-01", oldest);
        return (oldest, second, await Admit("2026-04-01", 11, "2016-01-01", second));
    }

    private async Task Siblings(int second, int later)
    {
        var read = _setup.ReadSiblingDiscount().Value;
        Assert.True((await new SaveSiblingDiscountAction(_setup).RunAsync(
            Principal, read with { SecondChild = second, LaterChildren = later })).Value.Saved);
    }

    private void Choose(string value) => _pc.Execute($"UPDATE app_setting SET value = '{value}' WHERE key = 'fees.sibling_leaves';");

    private void Limit(long rupees) => _pc.Execute($"UPDATE app_setting SET value = '{rupees * 100}' WHERE key = 'fees.accountant_limit_paise';");

    private CurrentUser Accountant(long id)
    {
        _pc.Execute($"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES ({id}, 'acc{id}', 'Accountant {id}', 'ACCOUNTANT', 'x', {By});");
        return new CurrentUser(id, $"Accountant {id}", Role.Accountant);
    }

    private long Due(long student, string dueOn) => Number(
        $"SELECT net_paise / 100 FROM charge WHERE student_id = {student} AND due_date = '{dueOn}' AND cancelled_at IS NULL;");

    private async Task<DiscountForm> Form(long student) =>
        (await new ReadDiscountFormAction(_discounts).RunAsync(Principal, student)).Value;

    private async Task<IReadOnlyList<GivenDiscount>> List(long student) =>
        (await new ReadDiscountsAction(_discounts).RunAsync(_accountant, student)).Value;

    private Task<Result<DiscountResult>> TryGive(
        CurrentUser user, long student, int? percent, long? rupees, string from, string to, string type = "Tuition", Approval? approval = null) =>
        new AddDiscountAction(_discounts).RunAsync(
            user,
            new NewDiscount(
                student, Type(type), percent, rupees is { } amount ? Money.FromRupees(amount) : null, Date(from), Date(to), "Scholarship"),
            approval);

    private async Task<DiscountResult> Give(
        CurrentUser user, long student, int? percent, long? rupees, string from, string to, string type = "Tuition", Approval? approval = null)
    {
        var given = await TryGive(user, student, percent, rupees, from, to, type, approval);
        Assert.True(given.IsSuccess, given.Error?.Message);
        return given.Value;
    }
}
