using SchoolManager.Application.Exams;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.ReportCards;

/// <summary>Prints report cards on A4, on the printer chosen for this PC.</summary>
public sealed class ReportCardPrinter(IPrinterService printing, bool practice = false) : IReportCardPaper
{
    public TestPrint Print(IReadOnlyList<ReportCardData> cards, string printer)
    {
        ArgumentNullException.ThrowIfNull(cards);

        var result = printing.Print(new ReportCard(cards, practice), printer);

        return new(result.Printed, result.Message);
    }
}
