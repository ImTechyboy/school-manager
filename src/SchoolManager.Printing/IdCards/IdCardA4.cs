using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolManager.Application.IdCards;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.IdCards;

/// <summary>
/// Student ID cards, 10 on an A4 page in two columns of five (REQ-57, UI-35). Each card is 85.6 x 54 mm at true size,
/// with a thin outline to cut along. Black on white. A student with no photo gets an empty box for it.
/// </summary>
public sealed class IdCardA4 : IDocument
{
    public const float CardWidthMm = 85.6f;
    public const float CardHeightMm = 54f;
    public const int Columns = 2;
    public const int Rows = 5;

    private readonly IdCardSheet _sheet;
    private readonly bool _practice;
    private readonly Image? _logo;

    public IdCardA4(IdCardSheet sheet, bool practice = false)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        PrintFonts.Register();
        _sheet = sheet;
        _practice = practice;
        _logo = sheet.Logo is null ? null : Image.FromBinaryData(sheet.Logo);
    }

    public DocumentMetadata GetMetadata() => new() { Title = "Student ID cards" };

    public DocumentSettings GetSettings() => DocumentSettings.Default;

    public void Compose(IDocumentContainer document)
    {
        var pages = _sheet.Cards.Chunk(Columns * Rows).ToList();

        if (pages.Count == 0)
        {
            pages.Add([]);
        }

        foreach (var cards in pages)
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4);

                // 2 x 85.6 and 5 x 54 mm leave 38.8 and 27 mm: the rest is the margin.
                page.MarginHorizontal(19.2f, Unit.Millimetre);
                page.MarginTop(12.5f, Unit.Millimetre);
                page.MarginBottom(12, Unit.Millimetre);
                page.PageColor(PrintTheme.Paper);
                page.DefaultTextStyle(t => t.FontFamily(PrintFonts.Latin, PrintFonts.Hindi).FontSize(8).FontColor(PrintTheme.Ink));
                page.Content().Column(grid =>
                {
                    for (var row = 0; row < Rows; row++)
                    {
                        var line = cards.Skip(row * Columns).Take(Columns).ToList();

                        if (line.Count == 0)
                        {
                            break;
                        }

                        grid.Item().Row(cells =>
                        {
                            for (var column = 0; column < Columns; column++)
                            {
                                var cell = cells.ConstantItem(CardWidthMm, Unit.Millimetre).Height(CardHeightMm, Unit.Millimetre);

                                if (column < line.Count)
                                {
                                    cell.Element(container => Card(container, line[column]));
                                }
                            }
                        });
                    }
                });
            });
        }
    }

    private void Card(IContainer card, IdCardFace face) => card
        .Border(0.4f).BorderColor(PrintTheme.Ink)
        .Padding(2.5f, Unit.Millimetre)

        // Whatever the names are, a card never grows past its place and never pushes a row onto a new page (BUG-438).
        .ScaleToFit()
        .Column(inside =>
        {
            // Two lines of the school's name and a Hindi line need about 12 mm (BUG-438).
            inside.Item().Height(14, Unit.Millimetre).Row(top =>
            {
                if (_logo is not null)
                {
                    top.ConstantItem(10, Unit.Millimetre).Height(10, Unit.Millimetre).Image(_logo).FitArea();
                    top.ConstantItem(2, Unit.Millimetre);
                }

                top.RelativeItem().AlignMiddle().Column(school =>
                {
                    school.Item().Text(_sheet.School.Name).FontSize(9).Bold().ClampLines(2);

                    if (Shown(_sheet.School.NameHindi) is { } hindi)
                    {
                        school.Item().Text(hindi).FontSize(7.5f).ClampLines(1);
                    }
                });
            });
            inside.Item().PaddingVertical(1, Unit.Millimetre).LineHorizontal(0.4f).LineColor(PrintTheme.Ink);
            inside.Item().Height(27, Unit.Millimetre).Row(middle =>
            {
                var picture = middle.ConstantItem(21, Unit.Millimetre).Height(26, Unit.Millimetre);

                if (face.Photo is { Length: > 0 } photo)
                {
                    picture.Border(0.3f).BorderColor(PrintTheme.Ink).Image(Image.FromBinaryData(photo)).FitArea();
                }
                else
                {
                    picture.Border(0.3f).BorderColor(PrintTheme.Ink).AlignCenter().AlignMiddle().Text("Photo").FontSize(7);
                }

                middle.ConstantItem(3, Unit.Millimetre);
                middle.RelativeItem().Column(details =>
                {
                    var student = face.Student;
                    details.Item().Text(student.Name).FontSize(10).Bold().ClampLines(2);

                    if (Shown(student.NameHindi) is { } hindi)
                    {
                        details.Item().Text(hindi).FontSize(9).ClampLines(1);
                    }

                    details.Item().PaddingTop(1, Unit.Millimetre).Text($"Adm. no. {student.AdmissionNo}  ·  {student.ClassName}").ClampLines(1);

                    if (!string.IsNullOrWhiteSpace(student.Parent))
                    {
                        details.Item().Text($"Parent: {student.Parent}").ClampLines(1);
                    }

                    if (!string.IsNullOrWhiteSpace(student.Phone))
                    {
                        details.Item().Text($"Phone: {student.Phone}").ClampLines(1);
                    }
                });
            });
            inside.Item().Row(bottom =>
            {
                bottom.RelativeItem().Text($"Session {_sheet.Year}").FontSize(7);

                if (_practice)
                {
                    bottom.AutoItem().Text(PrintTheme.Practice).FontSize(7).Bold();
                }

                if (_sheet.School.Phone.Length > 0)
                {
                    bottom.RelativeItem().AlignRight().Text($"Phone {_sheet.School.Phone}").FontSize(7).ClampLines(1);
                }
            });
        });

    private string? Shown(string? hindi) => _sheet.Hindi && !string.IsNullOrWhiteSpace(hindi) ? hindi : null;
}
