using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Domain.Amounts;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.Reports;

/// <summary>
/// Fee reminders for parents (RULE-15): three of the same height on an A4 page, with dotted lines to cut along
/// (UI_GUIDE.md section 10).
/// </summary>
public sealed class ReminderSlips : IDocument
{
    public const int OnAPage = 3;

    private const int Margin = 10;
    private const int CutHeight = 5;
    private const float SlipHeight = (297 - (2 * Margin) - ((OnAPage - 1) * CutHeight)) / (float)OnAPage;

    private readonly UnpaidList _list;
    private readonly IReadOnlyList<UnpaidStudent> _students;

    private readonly bool _practice;

    /// <param name="practice">True in Practice mode: every slip says so, as they are cut apart (RULE-43).</param>
    public ReminderSlips(UnpaidChoice students, bool practice = false)
    {
        ArgumentNullException.ThrowIfNull(students);
        PrintFonts.Register();
        _list = students.List;
        _students = students.Rows;
        _practice = practice;
    }

    public DocumentMetadata GetMetadata() => new() { Title = "Fee reminders" };

    public DocumentSettings GetSettings() => DocumentSettings.Default;

    public void Compose(IDocumentContainer document)
    {
        foreach (var three in _students.Chunk(OnAPage))
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(Margin, Unit.Millimetre);
                page.PageColor(PrintTheme.Paper);
                page.DefaultTextStyle(t => t.FontFamily(PrintFonts.Latin, PrintFonts.Hindi).FontSize(11).FontColor(PrintTheme.Ink));
                page.Content().Column(column =>
                {
                    for (var i = 0; i < three.Length; i++)
                    {
                        if (i > 0)
                        {
                            column.Item().Height(CutHeight, Unit.Millimetre).AlignMiddle()
                                .LineHorizontal(1).LineColor(PrintTheme.Ink).LineDashPattern([2, 3]);
                        }

                        // A very long address or name makes the slip's letters smaller, never the slip higher.
                        var student = three[i];
                        column.Item().Height(SlipHeight, Unit.Millimetre).PaddingVertical(2, Unit.Millimetre)
                            .ScaleToFit().Column(slip => Slip(slip, student));
                    }
                });
            });
        }
    }

    private void Slip(ColumnDescriptor slip, UnpaidStudent student)
    {
        var school = _list.School;

        if (_practice)
        {
            slip.Item().AlignCenter().Text(PrintTheme.Practice).FontSize(14).Bold();
        }

        slip.Item().AlignCenter().Text(school.Name).FontSize(14).Bold();

        if (Shown(school.NameHindi) is { } hindi)
        {
            slip.Item().AlignCenter().Text(hindi).FontSize(12);
        }

        var address = string.Join(" • ", new[] { school.Address, school.Phone.Length > 0 ? $"Phone {school.Phone}" : "" }
            .Where(part => part.Length > 0));

        if (address.Length > 0)
        {
            slip.Item().AlignCenter().Text(text =>
            {
                text.AlignCenter();
                text.Span(address).FontSize(9);
            });
        }

        slip.Item().PaddingVertical(2, Unit.Millimetre).LineHorizontal(1).LineColor(PrintTheme.Ink);
        Pair(slip, text => text.Span("Fee reminder").FontSize(13).Bold(), $"Date {IndianFormat.Date(_list.Today)}");
        slip.Item().PaddingTop(2, Unit.Millimetre);
        Pair(slip, text => text.Span($"Student: {Name(student)}"), Class(student));
        Pair(
            slip, text => text.Span(string.IsNullOrEmpty(student.Parent) ? "" : $"Parent: {student.Parent}"),
            $"Admission no. {student.AdmissionNo}");
        slip.Item().PaddingTop(3, Unit.Millimetre).Text(text =>
        {
            text.Span("Fees to pay: ");
            text.Span(IndianFormat.Rupees(student.Total)).FontSize(14).Bold();
        });
        slip.Item().Text(Since(student));
        slip.Item().PaddingTop(3, Unit.Millimetre)
            .Text("Please pay at the school office. If you have already paid, please bring your receipt.");
        slip.Item().PaddingTop(8, Unit.Millimetre).AlignRight().Text($"{school.SignatureLabel} ______________");
    }

    private static void Pair(ColumnDescriptor slip, Action<TextDescriptor> left, string right) => slip.Item().Row(row =>
    {
        row.Spacing(10);
        row.RelativeItem().Text(left);
        row.AutoItem().MaxWidth(70, Unit.Millimetre).AlignRight().Text(right);
    });

    private static string Since(UnpaidStudent student) => student.DaysLate switch
    {
        <= 0 => "Due today.",
        1 => $"Due since {IndianFormat.Date(student.OldestDue)} (1 day late).",
        var days => $"Due since {IndianFormat.Date(student.OldestDue)} ({IndianFormat.Count(days)} days late).",
    };

    // As on a receipt. Most classes are saved as "Class 8", but the first ones as "Nursery".
    private static string Class(UnpaidStudent student) =>
        student.ClassName.Length == 0 || student.ClassName.StartsWith("Class ", StringComparison.OrdinalIgnoreCase)
            ? student.ClassName
            : $"Class {student.ClassName}";

    private string Name(UnpaidStudent student) =>
        Shown(student.NameHindi) is { } hindi ? $"{hindi} ({student.Name})" : student.Name;

    private string? Shown(string? hindi) => _list.Hindi && !string.IsNullOrWhiteSpace(hindi) ? hindi : null;
}

/// <summary>Prints the slips, or saves them as a PDF.</summary>
public sealed class ReminderSlipsPrinter(IPrinterService printing, bool practice = false) : IReminderPaper
{
    public const string NotSaved = "The PDF could not be saved. If it is open, close it, then try again.";

    public IReadOnlyList<string> Printers() => printing.Printers();

    public TestPrint Print(UnpaidChoice students, string printer)
    {
        var result = printing.Print(new ReminderSlips(students, practice), printer);
        return new(result.Printed, result.Message);
    }

    public Result SavePdf(UnpaidChoice students, string path)
    {
        try
        {
            File.WriteAllBytes(path, new ReminderSlips(students, practice).GeneratePdf());
            return Result.Success();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Result.Failure(new AppError(AppErrorKind.Outside, NotSaved));
        }
    }
}
