using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Domain.Amounts;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.Reports;

/// <summary>
/// The one layout of every report and printed list (UI_GUIDE.md section 10): the headings on every page, no row
/// cut in half, the totals at the end, and "Page 2 of 5" with the date printed. A4, and lying on its side when
/// there are more than 7 columns.
/// </summary>
public sealed class TableReport : IDocument
{
    public const int MostUpright = 7;

    private readonly ReportTable _table;
    private readonly bool _practice;

    /// <param name="practice">True in Practice mode: every page says so (RULE-43).</param>
    public TableReport(ReportTable table, bool practice = false)
    {
        ArgumentNullException.ThrowIfNull(table);
        PrintFonts.Register();
        _table = table;
        _practice = practice;
    }

    public DocumentMetadata GetMetadata() => new() { Title = _table.Title };

    public DocumentSettings GetSettings() => DocumentSettings.Default;

    public void Compose(IDocumentContainer document) => document.Page(page =>
    {
        page.Size(_table.Columns.Count > MostUpright ? PageSizes.A4.Landscape() : PageSizes.A4);
        page.Margin(10, Unit.Millimetre);
        page.PageColor(PrintTheme.Paper);
        page.DefaultTextStyle(t => t.FontFamily(PrintFonts.Latin, PrintFonts.Hindi).FontSize(9).FontColor(PrintTheme.Ink));
        page.Header().PaddingBottom(3, Unit.Millimetre).Column(Top);
        page.Content().Column(column =>
        {
            column.Item().Table(Rows);
            column.Item().PaddingTop(4, Unit.Millimetre).Column(End);
        });
        page.Footer().PaddingTop(3, Unit.Millimetre).Row(row =>
        {
            row.RelativeItem().Text($"Printed {IndianFormat.Date(_table.Head.Today)}").FontSize(8);
            row.RelativeItem().AlignRight().Text(text =>
            {
                text.DefaultTextStyle(t => t.FontSize(8));
                text.Span("Page ");
                text.CurrentPageNumber();
                text.Span(" of ");
                text.TotalPages();
            });
        });
    });

    private void Top(ColumnDescriptor top)
    {
        if (_practice)
        {
            top.Item().Text(PrintTheme.Practice).FontSize(13).Bold();
        }

        top.Item().Text(_table.Head.School).FontSize(13).Bold();
        top.Item().Text(text =>
        {
            text.Span(_table.Title).FontSize(11).Bold();
            text.Span($"   {_table.About}").FontSize(10);
        });
    }

    private void Rows(TableDescriptor table)
    {
        table.ColumnsDefinition(columns =>
        {
            foreach (var column in _table.Columns)
            {
                columns.RelativeColumn((float)column.Width);
            }
        });

        table.Header(head =>
        {
            foreach (var column in _table.Columns)
            {
                Side(head.Cell().BorderTop(1).BorderBottom(1).BorderColor(PrintTheme.Ink).ShowEntire(), column)
                    .Text(column.Heading).SemiBold();
            }
        });

        foreach (var row in _table.Rows)
        {
            for (var at = 0; at < _table.Columns.Count; at++)
            {
                Side(table.Cell().BorderBottom(0.5f).BorderColor(PrintTheme.Ink).ShowEntire(), _table.Columns[at])
                    .Text(ReportTable.Words(row.Cells[at]));
            }
        }

        for (var at = 0; at < _table.Totals.Count; at++)
        {
            Side(table.Cell().BorderBottom(1).BorderColor(PrintTheme.Ink).ShowEntire(), _table.Columns[at])
                .Text(ReportTable.Words(_table.Totals[at])).Bold();
        }
    }

    private void End(ColumnDescriptor end)
    {
        if (_table.Rows.Count == 0)
        {
            end.Item().Text(ReportTable.NoRows).FontSize(10);
        }

        if (_table.Sums.Count > 0)
        {
            end.Item().ShowEntire().Width(80, Unit.Millimetre).Column(sums =>
            {
                foreach (var sum in _table.Sums)
                {
                    sums.Item().PaddingVertical(1).Row(row =>
                    {
                        row.RelativeItem().Text(sum.Label).FontSize(10);
                        row.AutoItem().Text(IndianFormat.Rupees(sum.Amount)).FontSize(10).SemiBold();
                    });
                }
            });
        }

        foreach (var note in _table.Notes)
        {
            end.Item().PaddingTop(2, Unit.Millimetre).Text(note);
        }
    }

    private static IContainer Side(IContainer cell, ReportColumn column)
    {
        // A narrow column, such as a day of a register, has little room and is centred.
        if (column.Tight)
        {
            return cell.PaddingVertical(2).PaddingHorizontal(0.5f).AlignCenter();
        }

        var inside = cell.PaddingVertical(2).PaddingHorizontal(3);
        return column.IsNumber ? inside.AlignRight() : inside;
    }
}

/// <summary>Prints any report, or saves it as a PDF or an Excel file.</summary>
public sealed class ReportFiles(IPrinterService printing, bool practice = false) : IReportPaper
{
    public const string NotSaved = "The PDF could not be saved. If it is open, close it, then try again.";

    public IReadOnlyList<string> Printers() => printing.Printers();

    public TestPrint Print(ReportTable table, string printer)
    {
        var result = printing.Print(new TableReport(table, practice), printer);
        return new(result.Printed, result.Message);
    }

    public Result SavePdf(ReportTable table, string path)
    {
        try
        {
            File.WriteAllBytes(path, new TableReport(table, practice).GeneratePdf());
            return Result.Success();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Result.Failure(new AppError(AppErrorKind.Outside, NotSaved));
        }
    }

    public Result SaveExcel(ReportTable table, string path) => ExcelExport.Save(path, table, practice);
}
