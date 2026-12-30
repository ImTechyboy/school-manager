using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Exams;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.ReportCards;

/// <summary>
/// Report cards on A4 portrait, one student on each page with 12 mm margins (UI_GUIDE.md section 10). Marks, grades or both as the
/// class is set, then the overall result, the activities, attendance, the remark and the places to sign. Until the results are
/// finalised each page says DRAFT. Black on white, and every fact is in words, so a black-only printer loses nothing.
/// </summary>
public sealed class ReportCard : IDocument
{
    /// <summary>Room for the table before it needs a smaller type: up to 8 subjects fit in the larger one.</summary>
    private const int RoomySubjects = 8;

    private readonly IReadOnlyList<ReportCardData> _cards;
    private readonly bool _practice;
    private readonly Image? _logo;

    /// <param name="cards">One page for each card, in this order.</param>
    /// <param name="practice">True in Practice mode: every page then says so (RULE-43).</param>
    public ReportCard(IReadOnlyList<ReportCardData> cards, bool practice = false)
    {
        ArgumentNullException.ThrowIfNull(cards);

        PrintFonts.Register();
        _cards = cards;
        _practice = practice;
        _logo = cards.FirstOrDefault()?.Logo is { Length: > 0 } logo ? Image.FromBinaryData(logo) : null;
    }

    public DocumentMetadata GetMetadata() => new()
    {
        Title = _cards.Count == 0 ? "Report cards" : $"Report cards {_cards[0].Section} {_cards[0].ExamName}",
        CreationDate = DateTimeOffset.UnixEpoch,
        ModifiedDate = DateTimeOffset.UnixEpoch,
    };

    public DocumentSettings GetSettings() => DocumentSettings.Default;

    public void Compose(IDocumentContainer document)
    {
        foreach (var card in _cards)
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(12, Unit.Millimetre);
                page.PageColor(PrintTheme.Paper);
                page.DefaultTextStyle(t => t.FontFamily(PrintFonts.Latin, PrintFonts.Hindi).FontSize(10).FontColor(PrintTheme.Ink));
                page.Content().ScaleToFit().Column(sheet =>
                {
                    Header(sheet, card);
                    sheet.Item().PaddingTop(3, Unit.Millimetre).Element(inside => Student(inside, card));
                    sheet.Item().PaddingTop(3, Unit.Millimetre).Element(inside => Marks(inside, card));
                    sheet.Item().PaddingTop(2, Unit.Millimetre).Element(inside => Summary(inside, card));
                    sheet.Item().PaddingTop(3, Unit.Millimetre).Element(inside => Remark(inside, card));
                    sheet.Item().PaddingTop(12, Unit.Millimetre).Element(Signatures);
                });
            });
        }
    }

    private static string Name(ReportCardData card) =>
        card.Hindi && !string.IsNullOrWhiteSpace(card.NameHindi) ? $"{card.NameHindi} / {card.Name}" : card.Name;

    private void Header(ColumnDescriptor sheet, ReportCardData card)
    {
        sheet.Item().Row(row =>
        {
            if (_logo is not null)
            {
                row.ConstantItem(20, Unit.Millimetre).Height(20, Unit.Millimetre).Image(_logo).FitArea();
            }

            row.RelativeItem().Column(school =>
            {
                school.Item().AlignCenter().Text(card.Hindi && !string.IsNullOrWhiteSpace(card.School.NameHindi)
                    ? $"{card.School.NameHindi} / {card.School.Name}" : card.School.Name).FontSize(16).Bold();
                school.Item().AlignCenter().Text(card.School.Address).FontSize(9);

                if (card.School.Phone.Length > 0 || card.School.RegistrationNo is { Length: > 0 })
                {
                    school.Item().AlignCenter().Text(string.Join("   ", new[]
                    {
                        card.School.Phone.Length > 0 ? $"Phone {card.School.Phone}" : "",
                        card.School.RegistrationNo is { Length: > 0 } registration ? $"Registration no. {registration}" : "",
                    }.Where(part => part.Length > 0))).FontSize(9);
                }
            });
        });
        sheet.Item().PaddingTop(2, Unit.Millimetre).LineHorizontal(0.7f).LineColor(PrintTheme.Ink);
        sheet.Item().PaddingTop(1.5f, Unit.Millimetre).Row(row =>
        {
            row.RelativeItem().Text($"REPORT CARD  {card.Year}").FontSize(13).Bold();
            row.RelativeItem().AlignCenter().Text(card.ExamName).FontSize(12).Bold();

            if (card.Draft)
            {
                row.ConstantItem(34, Unit.Millimetre).Border(1).BorderColor(PrintTheme.Ink).AlignCenter().Text("DRAFT").FontSize(13).Bold();
            }
            else if (_practice)
            {
                row.ConstantItem(34, Unit.Millimetre).AlignRight().Text(PrintTheme.Practice).FontSize(11).Bold();
            }
        });

        if (card.Draft)
        {
            sheet.Item().PaddingTop(1, Unit.Millimetre).Text("The results of this class are not finalised, so this card is not final.").FontSize(8.5f);
        }

        if (card.Draft && _practice)
        {
            sheet.Item().Text(PrintTheme.Practice).FontSize(9).Bold();
        }
    }

    private static void Student(IContainer container, ReportCardData card) => container.Row(row =>
    {
        row.RelativeItem().Table(grid =>
        {
            grid.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(30, Unit.Millimetre);
                columns.RelativeColumn();
            });

            Line(grid, "Name", Name(card), bold: true);
            Line(grid, "Class", card.Section);
            Line(grid, "Roll no.", card.RollNo?.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Line(grid, "Admission no.", card.AdmissionNo);
            Line(grid, "Father's name", card.Father);
            Line(grid, "Mother's name", card.Mother);
        });
        row.ConstantItem(3, Unit.Millimetre);
        var photo = row.ConstantItem(24, Unit.Millimetre).Height(30, Unit.Millimetre);

        // The photo fills the frame, cut from the centre and not stretched (PhotoFrame).
        if (PhotoFrame.Svg(card.Photo, 24, 30, PrintTheme.Ink, 0.4f, PrintTheme.Paper) is { } svg)
        {
            photo.Svg(svg);
        }
        else
        {
            photo.Border(0.4f).BorderColor(PrintTheme.Ink).AlignCenter().AlignMiddle().Text("Photo").FontSize(8);
        }
    });

    // A line with nothing to say is left out.
    private static void Line(TableDescriptor grid, string label, string? value, bool bold = false)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        grid.Cell().PaddingVertical(0.6f, Unit.Millimetre).Text(label).FontSize(9).Bold();
        var text = grid.Cell().PaddingVertical(0.6f, Unit.Millimetre).Text(value).FontSize(10);

        if (bold)
        {
            text.Bold();
        }
    }

    private static void Marks(IContainer container, ReportCardData card)
    {
        var size = card.Subjects.Count <= RoomySubjects ? 9.5f : 8.5f;
        var pad = card.Subjects.Count <= RoomySubjects ? 1.3f : 0.7f;

        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.RelativeColumn(2.4f);

                foreach (var _ in card.Exams)
                {
                    columns.RelativeColumn(card.Style == ResultStyle.Both ? 1.9f : 1.5f);
                }

                columns.RelativeColumn(1.5f);
            });

            table.Header(header =>
            {
                header.Cell().Element(Cell).Text("Subject").FontSize(size).Bold();

                foreach (var exam in card.Exams)
                {
                    header.Cell().Element(Cell).AlignCenter().Text(exam).FontSize(size).Bold();
                }

                header.Cell().Element(Cell).AlignCenter().Text(card.Style switch
                {
                    ResultStyle.Marks => "Total %",
                    ResultStyle.Grades => "Grade",
                    _ => "Total",
                }).FontSize(size).Bold();
            });

            foreach (var subject in card.Subjects)
            {
                table.Cell().Element(Cell).Text(subject.Name).FontSize(size);

                foreach (var cell in subject.Exams)
                {
                    table.Cell().Element(Cell).AlignCenter().Text(Shown(cell)).FontSize(size);
                }

                table.Cell().Element(Cell).AlignCenter().Text(Total(subject)).FontSize(size).Bold();
            }

            if (card.Subjects.Count == 0)
            {
                table.Cell().ColumnSpan((uint)(card.Exams.Count + 2)).Element(Cell).Text("No marks are entered yet.").FontSize(size);
            }

            IContainer Cell(IContainer cell) => cell.Border(0.4f).BorderColor(PrintTheme.Ink).PaddingHorizontal(1.5f, Unit.Millimetre)
                .PaddingVertical(pad, Unit.Millimetre);
        });

        // "72 / 100  A2" for both, "A2" for grades, "72 / 100" for marks. Absent and Medical are always in words.
        string Shown(CardCell cell) => cell.Grade is null || cell.Marks is "Absent" or "Medical" or "-"
            ? cell.Marks
            : card.Style switch
            {
                ResultStyle.Marks => cell.Marks,
                ResultStyle.Grades => cell.Grade,
                _ => $"{cell.Marks}  {cell.Grade}",
            };

        string Total(CardSubject subject) => card.Style switch
        {
            ResultStyle.Marks => subject.Percent ?? "-",
            ResultStyle.Grades => subject.Grade ?? "-",
            _ => subject.Percent is null ? "-" : $"{subject.Percent}  {subject.Grade}",
        };
    }

    private static void Summary(IContainer container, ReportCardData card) => container.Column(summary =>
    {
        var overall = card.Style switch
        {
            ResultStyle.Marks => card.OverallPercent,
            ResultStyle.Grades => card.OverallGrade,
            _ => card.OverallPercent is null ? null : $"{card.OverallPercent}  Grade {card.OverallGrade}",
        };

        summary.Item().Text(text =>
        {
            text.Span("Overall: ").Bold();
            text.Span(overall ?? "-");

            if (card.Result is not null)
            {
                text.Span("      Result: ").Bold();
                text.Span(card.Result);
            }
            else if (card.Incomplete)
            {
                text.Span("      ");
                text.Span(ReportCardWords.NotAllMarks).Italic();
            }

            if (card.Decision is not null)
            {
                text.Span("      ");
                text.Span(card.Decision).Bold();
            }
        });

        if (card.Activities.Count > 0)
        {
            summary.Item().PaddingTop(1, Unit.Millimetre).Text(text =>
            {
                text.Span("Activities: ").Bold();
                text.Span(string.Join(",  ", card.Activities.Select(one => $"{one.Subject} {one.Grade}")));
            });
        }

        summary.Item().PaddingTop(1, Unit.Millimetre).Text(text =>
        {
            text.Span("Attendance: ").Bold();
            text.Span(card.Attendance);
        });
    });

    private static void Remark(IContainer container, ReportCardData card) => container.Column(remark =>
    {
        remark.Item().Text("Remarks").FontSize(9).Bold();
        remark.Item().Border(0.4f).BorderColor(PrintTheme.Ink).MinHeight(22, Unit.Millimetre).Padding(1.5f, Unit.Millimetre)
            .Text(card.Remark ?? string.Empty).FontSize(9.5f);
    });

    private static void Signatures(IContainer container) => container.Row(row =>
    {
        foreach (var label in new[] { "Class teacher", "Parent", "Principal" })
        {
            row.RelativeItem().PaddingHorizontal(4, Unit.Millimetre).Column(sign =>
            {
                sign.Item().LineHorizontal(0.5f).LineColor(PrintTheme.Ink);
                sign.Item().AlignCenter().Text(label).FontSize(9);
            });
        }
    });
}
