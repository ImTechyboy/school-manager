using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.Receipts;

/// <summary>Prints a saved receipt or refund voucher in the layout chosen for this PC.</summary>
public sealed class ReceiptPrinter(IPrinterService printing, bool practice = false) : IReceiptPaper
{
    public TestPrint Print(ReceiptPrint receipt, ReceiptLayout layout, string printer)
    {
        ArgumentNullException.ThrowIfNull(receipt);

        return Print(
            new ReceiptModel(
                receipt.Saved, receipt.Logo, receipt.Duplicate, receipt.Status == ReceiptStatus.Cancelled,
                Practice: practice, Bounced: receipt.Status == ReceiptStatus.Bounced),
            layout,
            printer);
    }

    public TestPrint PrintRefund(RefundPrint refund, ReceiptLayout layout, string printer)
    {
        ArgumentNullException.ThrowIfNull(refund);

        return Print(new RefundVoucher(refund.Saved, refund.Logo, refund.Duplicate) { Practice = practice }, layout, printer);
    }

    private TestPrint Print(ReceiptModel model, ReceiptLayout layout, string printer)
    {
        var result = layout == ReceiptLayout.Thermal
            ? printing.PrintStrip(new ReceiptThermal(model).Draw(), printer)
            : printing.Print(new ReceiptA4(model), printer);

        return new(result.Printed, result.Message);
    }
}
