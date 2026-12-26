using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Licence;

namespace SchoolManager.Application.Fees;

/// <summary>What the printing needs besides the saved receipt.</summary>
/// <param name="Logo">Null if the school has none.</param>
/// <param name="Duplicate">True for every print after the first.</param>
/// <param name="Status">The paper says so if the receipt is cancelled, or if its cheque bounced (DEC-76).</param>
public sealed record ReceiptPrint(
    ReceiptSnapshot Saved, byte[]? Logo, bool Duplicate, ReceiptStatus Status = ReceiptStatus.Valid);

public interface IReceiptPaper
{
    /// <summary>Slow, so it is not called on the screen's thread. A printer problem is in the answer.</summary>
    TestPrint Print(ReceiptPrint receipt, ReceiptLayout layout, string printer);

    /// <summary>The same for a refund voucher.</summary>
    TestPrint PrintRefund(RefundPrint refund, ReceiptLayout layout, string printer);
}

/// <summary>Prints a saved receipt on this PC's printer (step 7 of RULE-27).</summary>
public sealed class PrintReceiptAction(IReceiptStore store, IPcSettings pc, IReceiptPaper paper) : IAction
{
    public const string NoPrinter = "No printer is chosen for this PC. Choose one in Settings, under Printing.";

    public static Permission Permission => new(Area.FeeCollection, Verb.Create);

    public Task<Result<TestPrint>> RunAsync(
        CurrentUser user, ReceiptSnapshot saved, bool duplicate, ReceiptStatus status = ReceiptStatus.Valid)
    {
        ArgumentNullException.ThrowIfNull(saved);

        return PrintAsync(
            user, store, pc, saved.School,
            (logo, here) => paper.Print(new ReceiptPrint(saved, logo, duplicate, status), here.Layout, here.Printer!));
    }

    internal static Task<Result<TestPrint>> PrintAsync(
        CurrentUser user, IReceiptStore store, IPcSettings pc, SchoolSnapshot school, Func<byte[]?, PcSettings, TestPrint> print) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            var here = pc.Read();

            if (string.IsNullOrWhiteSpace(here.Printer))
            {
                return Result.Success(new TestPrint(false, NoPrinter));
            }

            // A logo that cannot be read never stops a receipt.
            var logo = school.LogoId is { } id && store.Logo(id) is { IsSuccess: true, Value: var picture } ? picture : null;

            return Result.Success(print(logo, here));
        }, LicenceUse.Export); // Printing what is saved changes nothing, so it works without a key (RULE-16).
}
