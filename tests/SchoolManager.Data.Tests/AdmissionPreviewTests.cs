using SchoolManager.Application.Fees;
using SchoolManager.Application.Students;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TASK-041: the number and the fees that UI-12 shows before saving.</summary>
public sealed class AdmissionPreviewTests : FeeTests
{
    [Fact]
    public async Task What_is_shown_before_saving_is_exactly_what_is_saved()
    {
        await Save(
            Plan(1, "Tuition", 1000),
            Plan(1, "Exam", 500),
            Plan(1, "Admission", 2000) with { Timing = new FeeTiming(FeeFrequency.Once, 10), NewStudentsOnly = true });
        await Rate(1800, 0);
        var form = _setup.ReadSiblingDiscount().Value;
        Assert.True((await new SaveSiblingDiscountAction(_setup).RunAsync(
            Principal, form with { SecondChild = 1000, LaterChildren = 2000 })).IsSuccess);
        var older = await Admit("2026-04-01", born: "2012-05-01");
        On("2026-08-20");

        var shown = await Preview(new AdmissionPlan(11, Date("2026-08-20"), Date("2016-05-01"), [older]));
        var saved = await TryAdmit("2026-08-20", siblings: older);

        Assert.Equal(saved.Value.AdmissionNo, shown.AdmissionNo);
        Assert.True(shown.HasFeePlan);
        Assert.Contains(shown.Fees, fee => fee.SiblingDiscount > Money.Zero);
        Assert.Equal(
            Rows(
                $"""
                SELECT h.name || '|' || c.period_label || '|' || c.due_date || '|' || c.net_paise || '|' || c.sibling_discount_paise
                FROM charge c JOIN fee_head h ON h.id = c.fee_head_id WHERE c.student_id = {saved.Value.StudentId}
                ORDER BY c.due_date, h.priority, c.id;
                """),
            shown.Fees.Select(fee =>
                $"{fee.FeeType}|{fee.Period}|{fee.DueOn:yyyy-MM-dd}|{fee.Amount.Paise}|{fee.SiblingDiscount.Paise}"));
    }

    [Fact]
    public async Task Looking_saves_nothing_and_uses_no_number()
    {
        await Save(Plan(1, "Tuition", 1000));
        var older = await Admit("2026-04-01");
        const string Everything = """
            SELECT (SELECT count(*) FROM student) || '|' || (SELECT count(*) FROM enrolment) || '|' || (SELECT count(*) FROM charge)
                || '|' || (SELECT count(*) FROM audit_log) || '|' || (SELECT count(*) FROM family)
                || '|' || (SELECT group_concat(next_number) FROM number_series);
            """;
        var before = Rows(Everything);
        var plan = new AdmissionPlan(11, Date("2026-04-01"), null, [older]);

        var first = await Preview(plan);
        var second = await Preview(plan);

        Assert.Equal(first.AdmissionNo, second.AdmissionNo);
        Assert.Equal(first.AdmissionNo, (await Preview(new AdmissionPlan(null, null, null, []))).AdmissionNo);
        Assert.Equal(before, Rows(Everything));
    }

    // DEC-101 and DEC-108: the fees start in the later of the school's first month and the year's first month.
    [Theory]
    [InlineData("2026-04-01", "2026-03-31", "2026-04-01", false)]
    [InlineData("2026-04-01", "2026-04-01", null, false)]
    [InlineData("2026-04-01", "2026-07-15", null, false)]
    [InlineData("2025-08-01", "2025-07-15", "2026-04-01", true)]
    [InlineData("2025-08-01", "2026-04-10", null, false)]
    public async Task An_admission_before_the_fees_start_is_told_from_when(
        string start, string admitted, string? month, bool isYear)
    {
        await Save(Plan(1, "Tuition", 1000));
        Start(start);
        On("2026-08-20");

        var shown = await Preview(new AdmissionPlan(11, Date(admitted), null, []));

        Assert.Equal(month is null ? null : Date(month), shown.FeesStartLater);
        Assert.Equal(isYear, shown.FeesStartIsYear);

        // BUG-235: nothing is said while no section is chosen.
        Assert.Null((await Preview(new AdmissionPlan(null, Date(admitted), null, []))).FeesStartLater);
    }

    [Fact]
    public async Task A_class_without_fees_and_classes_without_a_section_are_told()
    {
        await Save(Plan(1, "Tuition", 1000));

        var none = await Preview(new AdmissionPlan(12, Date("2026-04-01"), null, []));

        Assert.False(none.HasFeePlan);
        Assert.Empty(none.Fees);
        var hidden = Rows("SELECT name FROM class_level WHERE id = 5;").Single();
        _pc.Execute("DELETE FROM class_section WHERE class_level_id IN (4, 5) AND id NOT IN (SELECT class_section_id FROM enrolment);");
        _pc.Execute("UPDATE class_level SET is_active = 0 WHERE id = 5;");
        var without = (await Preview(new AdmissionPlan(null, null, null, []))).ClassesWithoutSection;
        Assert.DoesNotContain(hidden, without);
        Assert.Contains(Rows("SELECT name FROM class_level WHERE id = 4;").Single(), without);
        Assert.DoesNotContain(Rows("SELECT name FROM class_level WHERE id = 1;").Single(), without);
    }

    [Fact]
    public async Task The_typed_birth_date_decides_the_place_among_brothers_and_sisters()
    {
        await Save(Plan(1, "Tuition", 1000));
        var form = _setup.ReadSiblingDiscount().Value;
        Assert.True((await new SaveSiblingDiscountAction(_setup).RunAsync(
            Principal, form with { SecondChild = 1000, LaterChildren = 2000 })).IsSuccess);
        var sister = await Admit("2026-04-01", born: "2014-05-01");

        var oldest = await Preview(new AdmissionPlan(11, Date("2026-04-01"), Date("2012-05-01"), [sister]));
        var younger = await Preview(new AdmissionPlan(11, Date("2026-04-01"), Date("2016-05-01"), [sister]));

        Assert.NotEmpty(oldest.Fees);
        Assert.All(oldest.Fees, fee => Assert.Equal(Money.Zero, fee.SiblingDiscount));
        Assert.All(younger.Fees, fee => Assert.Equal(Money.FromRupees(100), fee.SiblingDiscount));
    }

    [Fact]
    public async Task A_class_without_fees_is_told_for_each_stream_by_itself()
    {
        _pc.Execute($"INSERT INTO stream (id, name, created_at, created_by) VALUES (91, 'Science Q', {By}), (92, 'Commerce Q', {By});");
        _pc.Execute($"INSERT INTO class_section (id, academic_year_id, class_level_id, stream_id, name, created_at, created_by) VALUES (13, 1, 3, 91, 'Q', {By}), (14, 1, 3, 92, 'Q', {By});");
        var science = Plan(3, "Tuition", 1000);
        await Save(science with { Key = science.Key with { StreamId = 91 } });

        Assert.True((await Preview(new AdmissionPlan(13, Date("2026-04-01"), null, []))).HasFeePlan);
        Assert.False((await Preview(new AdmissionPlan(14, Date("2026-04-01"), null, []))).HasFeePlan);
    }

    [Fact]
    public async Task A_refusal_when_saving_is_told_before_saving()
    {
        var shown = await new PreviewAdmissionAction(_students).RunAsync(
            Principal, new AdmissionPlan(11, Date("2027-04-01"), null, []));

        Assert.Equal("The admission date is after the end of this school year.", shown.Error?.Message);
    }

    private async Task<AdmissionPreview> Preview(AdmissionPlan plan)
    {
        var shown = await new PreviewAdmissionAction(_students).RunAsync(Principal, plan);
        Assert.True(shown.IsSuccess, shown.Error?.Message);
        return shown.Value;
    }
}
