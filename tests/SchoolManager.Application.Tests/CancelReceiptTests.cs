using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Application.Tests;

/// <summary>TASK-034: "the same day" is the PC's own day, whatever the saved time is in UTC (RULE-28).</summary>
public sealed class CancelReceiptTests
{
    private static readonly CurrentUser Accountant = new(1, "Ravi", Role.Accountant);
    private static readonly CurrentUser Head = new(2, "Head", Role.Principal);
    private static readonly TimeZoneInfo India = TimeZoneInfo.CreateCustomTimeZone("IST", new TimeSpan(5, 30, 0), "IST", "IST");

    // 11:59:59 PM and midnight in India.
    [Theory]
    [InlineData("2026-12-25T18:29:59Z", "2026-12-25", true)]
    [InlineData("2026-12-25T18:29:59Z", "2026-12-26", false)]
    [InlineData("2026-12-25T18:30:00Z", "2026-12-26", true)]
    [InlineData("2026-12-25T18:30:00Z", "2026-12-25", false)]
    public void The_accountants_day_ends_at_midnight(string madeAt, string today, bool may)
    {
        var receipt = Made(madeAt);
        var day = DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(may ? null : CancelReceiptAction.OnlyToday, CancelReceiptAction.Refusal(Accountant, receipt, day, India));
        Assert.Null(CancelReceiptAction.Refusal(Head, receipt, day, India));
    }

    [Theory]
    [InlineData(Role.Admin)]
    [InlineData(Role.AdmissionClerk)]
    [InlineData(Role.Receptionist)]
    [InlineData(Role.Teacher)]
    public void Nobody_else_cancels(Role role) => Assert.NotNull(CancelReceiptAction.Refusal(
        new CurrentUser(3, "Other", role), Made("2026-12-25T10:00:00Z"), new DateOnly(2026, 12, 25), India));

    [Fact]
    public void The_warning_uses_Indian_commas() => Assert.Equal(
        "₹1,04,000 will become unpaid again. The receipt stays on record.",
        CancelReceiptAction.Warning(Money.FromRupees(104000)));

    // DEC-81: fees after the student left are not owed again.
    [Theory]
    [InlineData(1000, "₹2,000 will become unpaid again. ₹1,000 was for fees after the student left, and is not owed. The receipt stays on record.", "The receipt is cancelled. ₹2,000 is unpaid again.")]
    [InlineData(3000, "₹3,000 was for fees after the student left, and is not owed. The receipt stays on record.", "The receipt is cancelled.")]
    public void The_warning_knows_a_student_who_left(long after, string warning, string done)
    {
        Assert.Equal(warning, CancelReceiptAction.Warning(Money.FromRupees(3000), Money.FromRupees(after)));
        Assert.Equal(done, CancelReceiptAction.Done(Money.FromRupees(3000), Money.FromRupees(after)));
    }

    // BUG-185
    [Fact]
    public void Receipt_numbers_sort_by_year_and_then_by_number()
    {
        string[] numbers = ["2026-27/10000", "2027-28/0001", "2026-27/0002", "2026-27/9999"];

        Assert.Equal(
            ["2026-27/0002", "2026-27/9999", "2026-27/10000", "2027-28/0001"], numbers.OrderBy(ReceiptNumber.Order));
        Assert.Equal(
            ["2027-28/0001", "2026-27/10000", "2026-27/9999", "2026-27/0002"], numbers.OrderByDescending(ReceiptNumber.Order));
    }

    private static CancelFacts Made(string at) => new(
        ReceiptStatus.Valid, IsRefunded: false,
        DateTimeOffset.Parse(at, System.Globalization.CultureInfo.InvariantCulture), DayClosed: false);
}
