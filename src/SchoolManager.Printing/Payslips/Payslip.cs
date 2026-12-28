using QuestPDF.Drawing.Exceptions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Payroll;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.Payslips;

/// <summary>
/// Payslips on A4, two on a page with a dotted line to cut along (UI_GUIDE.md section 10). Each one is drawn from the snapshot that was
/// kept when the run was finalised, so it prints the same for ever (TBL-72).
/// </summary>
public sealed class Payslip : IDocument
{
    public const int OnAPage = 2;

    private const int Margin = 10;
    private const int CutHeight = 5;
    private const int LogoHeight = 14;
    private const int LogoWidth = 20;
    private const float SlipHeight = (297 - (2 * Margin) - ((OnAPage - 1) * CutHeight)) / (float)OnAPage;

    private readonly IReadOnlyList<PayslipPrint> _slips;
    private readonly bool _practice;

    /// <param name="practice">True in Practice mode: every slip says so, as they are cut apart (RULE-43).</param>
    public Payslip(IReadOnlyList<PayslipPrint> slips, bool practice = false)
    {
        ArgumentNullException.ThrowIfNull(slips);
        PrintFonts.Register();
        _slips = slips;
        _practice = practice;
    }

    public DocumentMetadata GetMetadata() => new() { Title = "Payslips" };

    public DocumentSettings GetSettings() => DocumentSettings.Default;

    public void Compose(IDocumentContainer document)
    {
        foreach (var two in _slips.Chunk(OnAPage))
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(Margin, Unit.Millimetre);
                page.PageColor(PrintTheme.Paper);
                page.DefaultTextStyle(t => t.FontFamily(PrintFonts.Latin, PrintFonts.Hindi).FontSize(10).FontColor(PrintTheme.Ink));
                page.Content().Column(column =>
                {
                    for (var i = 0; i < two.Length; i++)
                    {
                        if (i > 0)
                        {
                            column.Item().Height(CutHeight, Unit.Millimetre).AlignMiddle()
                                .LineHorizontal(1).LineColor(PrintTheme.Ink).LineDashPattern([2, 3]);
                        }

                        // Many lines make the letters smaller, never the slip higher.
                        var print = two[i];
                        column.Item().Height(SlipHeight, Unit.Millimetre).PaddingVertical(2, Unit.Millimetre)
                            .ScaleToFit().Column(one => Slip(one, print.Snapshot, Picture(print.Logo)));
                    }
                });
            });
        }
    }

    // The school's logo, ready to draw. A picture that cannot be read never stops a payslip.
    private static Image? Picture(byte[]? logo)
    {
        try
        {
            return logo is { Length: > 0 } ? Image.FromBinaryData(logo) : null;
        }
        catch (DocumentComposeException)
        {
            return null;
        }
    }

    private void Slip(ColumnDescriptor slip, PayslipSnapshot snapshot, Image? logo)
    {
        var school = snapshot.School;

        if (_practice)
        {
            slip.Item().AlignCenter().Text(PrintTheme.Practice).FontSize(14).Bold();
        }

        // The small logo stands at the top left, and the same room on the right keeps the name in the middle.
        slip.Item().Row(top =>
        {
            var left = top.ConstantItem(logo is null ? 0 : LogoWidth, Unit.Millimetre);

            if (logo is not null)
            {
                left.MaxHeight(LogoHeight, Unit.Millimetre).AlignLeft().Image(logo).FitArea();
            }

            top.RelativeItem().Column(name =>
            {
                name.Item().AlignCenter().Text(school.Name).FontSize(14).Bold();

                if (!string.IsNullOrWhiteSpace(school.NameHindi))
                {
                    name.Item().AlignCenter().Text(school.NameHindi).FontSize(12);
                }

                var address = string.Join(" • ", new[] { school.Address, school.Phone.Length > 0 ? $"Phone {school.Phone}" : "" }
                    .Where(part => part.Length > 0));

                if (address.Length > 0)
                {
                    name.Item().AlignCenter().Text(address).FontSize(9);
                }
            });

            top.ConstantItem(logo is null ? 0 : LogoWidth, Unit.Millimetre);
        });

        slip.Item().PaddingVertical(2, Unit.Millimetre).LineHorizontal(1).LineColor(PrintTheme.Ink);
        Pair(slip, text => text.Span($"Payslip for {PayrollRules.MonthName(snapshot.Year, snapshot.Month)}").FontSize(12).Bold(), $"Payslip no. {snapshot.Number}");
        Pair(slip, text => text.Span($"Name: {snapshot.Name}"), $"Staff no. {snapshot.StaffNo}");
        Pair(
            slip, text => text.Span($"Job: {snapshot.Designation}"),
            $"Paid for {snapshot.PayableHalfDays / 2.0:0.#} of {snapshot.DaysInMonth} days");
        slip.Item().PaddingTop(2, Unit.Millimetre);

        var earnings = snapshot.Lines.Where(line => line.Kind == PartKind.Earning).ToList();
        var deductions = snapshot.Lines.Where(line => line.Kind == PartKind.Deduction).ToList();

        slip.Item().Row(row =>
        {
            row.Spacing(8);
            row.RelativeItem().Element(side => Side(side, "Earnings", earnings, snapshot.Earnings));
            row.RelativeItem().Element(side => Side(side, "Deductions", deductions, snapshot.Deductions));
        });

        slip.Item().PaddingTop(3, Unit.Millimetre).Text(text =>
        {
            text.Span("Net pay: ");
            text.Span(IndianFormat.Rupees(snapshot.Net)).FontSize(14).Bold();
        });
        slip.Item().PaddingTop(2, Unit.Millimetre).Text($"Made final on {IndianFormat.Date(snapshot.FinalisedOn)}.").FontSize(8);
        slip.Item().PaddingTop(7, Unit.Millimetre).Row(row =>
        {
            row.RelativeItem().Text("Received by ______________");
            row.RelativeItem().AlignRight().Text($"{school.SignatureLabel} ______________");
        });
    }

    private static void Side(IContainer side, string title, List<PayslipLine> lines, Money total) => side.Column(column =>
    {
        column.Item().BorderBottom(1).PaddingBottom(1).Text(title).Bold();

        foreach (var line in lines)
        {
            column.Item().Row(row =>
            {
                row.RelativeItem().Text(line.Name);
                row.AutoItem().AlignRight().Text(IndianFormat.Rupees(line.Amount));
            });
        }

        column.Item().BorderTop(1).PaddingTop(1).Row(row =>
        {
            row.RelativeItem().Text("Total").Bold();
            row.AutoItem().AlignRight().Text(IndianFormat.Rupees(total)).Bold();
        });
    });

    private static void Pair(ColumnDescriptor slip, Action<TextDescriptor> left, string right) => slip.Item().Row(row =>
    {
        row.Spacing(10);
        row.RelativeItem().Text(left);
        row.AutoItem().MaxWidth(80, Unit.Millimetre).AlignRight().Text(right);
    });
}

/// <summary>Prints the payslips, or saves them as a PDF.</summary>
public sealed class PayslipPrinter(IPrinterService printing, bool practice = false) : IPayslipPaper
{
    public const string NotSaved = "The PDF could not be saved. If it is open, close it, then try again.";

    public IReadOnlyList<string> Printers() => printing.Printers();

    public TestPrint Print(IReadOnlyList<PayslipPrint> slips, string printer)
    {
        var result = printing.Print(new Payslip(slips, practice), printer);
        return new(result.Printed, result.Message);
    }

    public Result SavePdf(IReadOnlyList<PayslipPrint> slips, string path)
    {
        try
        {
            File.WriteAllBytes(path, new Payslip(slips, practice).GeneratePdf());
            return Result.Success();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Result.Failure(new AppError(AppErrorKind.Outside, NotSaved));
        }
    }
}
