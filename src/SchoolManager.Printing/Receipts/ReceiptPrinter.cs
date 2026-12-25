using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.Receipts;

/// <summary>Prints a saved receipt in the layout chosen for this PC.</summary>
public sealed class ReceiptPrinter(IPrinterService printing) : IReceiptPaper
{
    public TestPrint Print(ReceiptPrint receipt, ReceiptLayout layout, string printer)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        var model = new ReceiptModel(
            receipt.Saved, receipt.Logo, receipt.Duplicate, receipt.Status == ReceiptStatus.Cancelled,
            Bounced: receipt.Status == ReceiptStatus.Bounced);
        var result = layout == ReceiptLayout.Thermal
            ? printing.PrintStrip(new ReceiptThermal(model).Draw(), printer)
            : printing.Print(new ReceiptA4(model), printer);

        return new(result.Printed, result.Message);
    }
}
