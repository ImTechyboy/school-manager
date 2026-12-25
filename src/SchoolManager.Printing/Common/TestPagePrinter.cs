using SchoolManager.Application.SchoolSettings;
using SchoolManager.Printing.Receipts;

namespace SchoolManager.Printing.Common;

/// <summary>
/// "Print a test page" on UI-42: the made-up receipt, as A4 or as the 80mm picture, by the layout
/// chosen for this PC.
/// </summary>
public sealed class TestPagePrinter(IPrinterService printing) : IReceiptPrinter
{
    public IReadOnlyList<string> Printers() => printing.Printers();

    public TestPrint PrintTestPage(ReceiptLayout layout, string printer)
    {
        var result = layout == ReceiptLayout.Thermal
            ? printing.PrintStrip(new SampleReceiptThermal().Draw(), printer)
            : printing.Print(new SampleReceiptA4(), printer);

        return new(result.Printed, result.Message);
    }
}
