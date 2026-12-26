using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Application.Tests;

/// <summary>TASK-036: who refunds, and what the page starts with (RULE-06).</summary>
public sealed class RefundRulesTests
{
    // TEST-103
    [Fact]
    public async Task Only_the_principal_refunds()
    {
        foreach (var role in Enum.GetValues<Role>())
        {
            var store = new Store();
            var user = new CurrentUser(1, "Someone", role);
            var refund = new RefundMoney(Guid.NewGuid(), 5, [new(1, Money.FromRupees(500))], PaymentMode.Cash, "Asked");

            var saved = await new RefundAction(store).RunAsync(user, refund);
            var read = await new ReadRefundAction(store).RunAsync(user, 5);

            var may = role == Role.Principal;
            Assert.Equal((may, may, may ? 2 : 0), (saved.IsSuccess, read.IsSuccess, store.Calls));
            Assert.Equal(may ? null : AppErrorKind.Permission, saved.Error?.Kind);
            Assert.Equal(may ? null : RefundRules.OnlyPrincipal, RefundRules.Refusal(user, ReceiptStatus.Valid, Money.FromRupees(1)));
        }
    }

    [Theory]
    [InlineData(PaymentMode.Cash, PaymentMode.Cash)]
    [InlineData(PaymentMode.Upi, PaymentMode.Upi)]
    [InlineData(PaymentMode.Bank, PaymentMode.Bank)]
    [InlineData(PaymentMode.Card, PaymentMode.Bank)]
    [InlineData(PaymentMode.Cheque, PaymentMode.Bank)]
    public void The_mode_starts_on_the_way_it_was_paid(PaymentMode paidBy, PaymentMode starts) =>
        Assert.Equal(starts, RefundRules.StartsOn(paidBy));

    private sealed class Store : IRefundStore
    {
        public int Calls { get; private set; }

        public Result<RefundDetails> ReadRefund(long receiptId, CurrentUser user)
        {
            Calls++;
            return Result.Success(new RefundDetails(
                new ReceiptRow(5, "2026-27/0005", new(2026, 12, 24), "Asha", "", Money.Zero, PaymentMode.Cash, ReceiptStatus.Valid, "Ravi", Money.Zero),
                [], null, false));
        }

        public Result<SavedRefund> Save(RefundMoney refund, CurrentUser user)
        {
            Calls++;
            return Result.Success(new SavedRefund(1, "2026-27/R-0001", null!));
        }
    }
}
