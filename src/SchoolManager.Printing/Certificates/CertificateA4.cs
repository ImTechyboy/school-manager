using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Certificates;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Domain.Amounts;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.Certificates;

/// <summary>
/// A Transfer, bonafide or character certificate on one A4 page (REQ-57, RULE-37). It prints only what was saved
/// when it was issued, so a duplicate matches the first print. Black on white, and every fact is in words.
/// </summary>
public sealed class CertificateA4 : IDocument
{
    private readonly CertificateSnapshot _saved;
    private readonly bool _duplicate;
    private readonly bool _practice;
    private readonly Image? _logo;

    /// <param name="logo">The school's picture, or null.</param>
    /// <param name="duplicate">True for every print after the one made at issue (RULE-37).</param>
    /// <param name="practice">True in Practice mode: the page then says so (RULE-43).</param>
    /// <param name="letterhead">The school's picture for the LETTERHEAD design. It is printed over the whole page, never stretched.</param>
    /// <param name="bodySize">Only for the check of the fit. Otherwise the largest size from 12 down to 10 pt that holds the details.</param>
    public CertificateA4(
        CertificateSnapshot saved, byte[]? logo = null, bool duplicate = false, bool practice = false, byte[]? letterhead = null,
        float? bodySize = null)
    {
        ArgumentNullException.ThrowIfNull(saved);

        PrintFonts.Register();
        _saved = saved;
        _duplicate = duplicate;
        _practice = practice;
        _logo = logo is null ? null : Image.FromBinaryData(logo);
        _letterhead = letterhead is null ? null : Image.FromBinaryData(letterhead);
        _size = bodySize ?? SizeFor(saved);
    }

    /// <summary>The text sizes tried on a letterhead, one step at a time (DEC-121).</summary>
    private static readonly float[] Sizes = [12, 11.5f, 11, 10.5f, 10];

    private readonly Image? _letterhead;
    private readonly float _size;

    private bool OnLetterhead => _saved.Design == CertificateDesign.Letterhead && _saved.Letterhead is not null;

    /// <summary>12 pt, or on a letterhead the largest size down to 10 pt that holds the details on one page. 10 if none does.</summary>
    public static float SizeFor(CertificateSnapshot saved)
    {
        ArgumentNullException.ThrowIfNull(saved);

        return saved.Design != CertificateDesign.Letterhead || saved.Letterhead is null
            ? 12
            : Sizes.Cast<float?>().FirstOrDefault(size => HoldsOnOnePage(saved, size!.Value)) ?? Sizes[^1];
    }

    /// <summary>Whether the details fit on one page in the space a letterhead leaves, at 10 pt at the smallest (DEC-121).</summary>
    public static bool Fits(CertificateSnapshot saved)
    {
        ArgumentNullException.ThrowIfNull(saved);

        return saved.Design != CertificateDesign.Letterhead || saved.Letterhead is null || HoldsOnOnePage(saved, Sizes[^1]);
    }

    // With DUPLICATE and PRACTICE on the page too, which is the most it can hold.
    private static bool HoldsOnOnePage(CertificateSnapshot saved, float size)
    {
        try
        {
            return new CertificateA4(saved, null, duplicate: true, practice: true, null, size)
                .GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = 20 }).Count() == 1;
        }
        catch (QuestPDF.Drawing.Exceptions.DocumentLayoutException)
        {
            // Not even one line fits in the space left.
            return false;
        }
    }

    /// <summary>The words at the top, and in the PDF's title.</summary>
    public string Title => _saved.Kind switch
    {
        CertificateKind.Transfer => "TRANSFER CERTIFICATE",
        CertificateKind.Bonafide => "BONAFIDE CERTIFICATE",
        _ => "CHARACTER CERTIFICATE",
    };

    public DocumentMetadata GetMetadata() => new()
    {
        Title = $"{Title} {_saved.Number}",
        CreationDate = new DateTimeOffset(_saved.IssuedOn.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
        ModifiedDate = new DateTimeOffset(_saved.IssuedOn.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
    };

    public DocumentSettings GetSettings() => DocumentSettings.Default;

    public void Compose(IDocumentContainer document) => document.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.PageColor(PrintTheme.Paper);

        if (OnLetterhead)
        {
            // Nothing is printed in the header space or the footer space: they are the margins (DEC-121).
            page.MarginHorizontal(15, Unit.Millimetre);
            page.MarginTop(_saved.Letterhead!.TopMm, Unit.Millimetre);
            page.MarginBottom(_saved.Letterhead.BottomMm, Unit.Millimetre);

            if (_letterhead is not null)
            {
                page.Background().Image(_letterhead).FitArea();
            }
        }
        else
        {
            page.Margin(Classic ? 10 : 15, Unit.Millimetre);
        }

        page.DefaultTextStyle(t => t.FontFamily(PrintFonts.Latin, PrintFonts.Hindi).FontSize(_size).FontColor(PrintTheme.Ink));

        // The ready designs differ only in the border and the title: the details and the words are the same (DEC-121).
        var content = page.Content();

        if (Classic)
        {
            content.Border(1.5f).BorderColor(PrintTheme.Ink).Padding(1.2f, Unit.Millimetre)
                .Border(0.4f).BorderColor(PrintTheme.Ink).Padding(4, Unit.Millimetre).Column(Sheet);
        }
        else
        {
            content.Column(Sheet);
        }
    });

    private bool Classic => !OnLetterhead && _saved.Design == CertificateDesign.Classic;

    private bool Modern => !OnLetterhead && _saved.Design == CertificateDesign.Modern;

    private void Sheet(ColumnDescriptor sheet)
    {
        // The letterhead has the school's name and address already.
        if (!OnLetterhead)
        {
            Header(sheet);
        }

        if (Modern)
        {
            // A heavy line under the school's name, and the title at the left.
            sheet.Item().PaddingTop(2, Unit.Millimetre).LineHorizontal(2.5f).LineColor(PrintTheme.Ink);
            sheet.Item().PaddingVertical(3, Unit.Millimetre).Text(Title).FontSize(20).Bold();
        }
        else
        {
            sheet.Item().PaddingVertical(5, Unit.Millimetre).AlignCenter().Text(Title).FontSize(20).Bold().Underline();
        }

        sheet.Item().Row(row =>
        {
            row.RelativeItem().Text($"Certificate no. {_saved.Number}");
            row.RelativeItem().AlignRight().Text($"Date {IndianFormat.Date(_saved.IssuedOn)}");
        });

        if (_duplicate)
        {
            sheet.Item().PaddingTop(3, Unit.Millimetre).AlignCenter().Text("DUPLICATE").FontSize(16).Bold();
        }

        if (_practice)
        {
            sheet.Item().PaddingTop(2, Unit.Millimetre).AlignCenter().Text(PrintTheme.Practice).FontSize(12).Bold();
        }

        sheet.Item().PaddingTop(5, Unit.Millimetre).Element(Body);
        sheet.Item().PaddingTop(5, Unit.Millimetre).Row(row =>
        {
            // A marked place for the school's seal, and room above the title for the signature.
            row.ConstantItem(24, Unit.Millimetre).Height(24, Unit.Millimetre).Border(0.5f).BorderColor(PrintTheme.Ink)
                .AlignCenter().AlignMiddle().Text("Seal");
            row.RelativeItem();
            row.ConstantItem(70, Unit.Millimetre).AlignBottom().Column(sign =>
            {
                sign.Item().Height(14, Unit.Millimetre);
                sign.Item().LineHorizontal(0.5f).LineColor(PrintTheme.Ink);
                sign.Item().AlignCenter().Text(_saved.School.SignatureLabel);
            });
        });
    }

    private void Header(ColumnDescriptor sheet) => sheet.Item().Row(row =>
    {
        if (_logo is not null)
        {
            row.ConstantItem(22, Unit.Millimetre).Height(22, Unit.Millimetre).Image(_logo).FitArea();
        }

        row.RelativeItem().Column(school =>
        {
            school.Item().AlignCenter().Text(Shown(_saved.School.NameHindi) is { } hindi ? $"{hindi} / {_saved.School.Name}" : _saved.School.Name)
                .FontSize(17).Bold();
            school.Item().AlignCenter().Text(_saved.School.Address);
            school.Item().AlignCenter().Text(Details(_saved.School));
        });
    });

    private void Body(IContainer body)
    {
        var student = _saved.Student;

        body.Column(column =>
        {
            switch (_saved.Kind)
            {
                case CertificateKind.Transfer:
                    column.Item().Element(table => Fields(table, Rows(
                        ("Name of the student", Name(student)),
                        ("Admission no.", student.AdmissionNo),
                        ("Father's name", student.Father),
                        ("Mother's name", student.Mother),
                        ("Guardian's name", student.Father is null && student.Mother is null ? student.Parent : null),
                        ("Date of birth", IndianFormat.Date(student.DateOfBirth)),
                        ("Date of birth in words", DateWords.For(student.DateOfBirth)),
                        ("Address", student.Address.Length > 0 ? student.Address : "-"),
                        ("Date of admission", IndianFormat.Date(student.AdmittedOn)),
                        ("Class at leaving", student.Class ?? "-"),
                        ("Last day in this school", _saved.LeftOn is { } day ? IndianFormat.Date(day) : "-"),
                        ("Dues", _saved.DuesPaise == 0 ? "Paid" : "Not paid"),
                        ("Reason for leaving", _saved.Reason ?? "-"),
                        ("Conduct", _saved.Conduct ?? "-"))));
                    // Nothing in the data says this yet (TASK-064), so the school fills it in by hand.
                    column.Item().PaddingTop(5, Unit.Millimetre).Text("Qualified for promotion to class: ____________________");
                    break;

                case CertificateKind.Bonafide:
                    column.Item().Text(text =>
                    {
                        text.Span("This is to certify that ");
                        text.Span(Name(student)).Bold();
                        text.Span($"{OfParent(student)}, admission no. {student.AdmissionNo}, born on {IndianFormat.Date(student.DateOfBirth)}, "
                            + $"is a bonafide student of this school and studies in {student.Class ?? "this school"}.");
                    });

                    if (_saved.Reason is { } purpose)
                    {
                        column.Item().PaddingTop(4, Unit.Millimetre).Text($"This certificate is given for: {purpose}");
                    }

                    break;

                default:
                    column.Item().Text(text =>
                    {
                        text.Span("This is to certify that ");
                        text.Span(Name(student)).Bold();
                        text.Span($"{OfParent(student)}, admission no. {student.AdmissionNo}, born on {IndianFormat.Date(student.DateOfBirth)}, "
                            + (_saved.Active
                                ? $"has studied in this school since {IndianFormat.Date(student.AdmittedOn)}"
                                    + (student.Class is null ? "." : $" and is in {student.Class}.")
                                : $"studied in this school from {IndianFormat.Date(student.AdmittedOn)}"
                                    + (student.Class is null ? "." : $" and was last in {student.Class}.")));
                    });
                    column.Item().PaddingTop(4, Unit.Millimetre).Text($"The conduct and character of the student were {Plain(_saved.Conduct)}.");
                    break;
            }
        });
    }

    // A line with nothing to say is left out.
    private static (string Label, string Value)[] Rows(params (string Label, string? Value)[] rows) =>
        [.. rows.Where(row => !string.IsNullOrWhiteSpace(row.Value)).Select(row => (row.Label, row.Value!))];

    private void Fields(IContainer table, (string Label, string Value)[] rows) => table.Table(grid =>
    {
        grid.ColumnsDefinition(columns =>
        {
            columns.ConstantColumn(55, Unit.Millimetre);
            columns.RelativeColumn();
        });

        foreach (var (label, value) in rows)
        {
            grid.Cell().BorderBottom(0.5f).BorderColor(PrintTheme.Ink).PaddingVertical(1.1f, Unit.Millimetre).Text(label).FontSize(Math.Min(11, _size)).Bold();
            grid.Cell().BorderBottom(0.5f).BorderColor(PrintTheme.Ink).PaddingVertical(1.1f, Unit.Millimetre).Text(value).FontSize(Math.Min(11, _size));
        }
    });

    // "Very good" read in the middle of a sentence.
    private static string Plain(string? conduct) =>
        string.IsNullOrEmpty(conduct) ? "-" : string.Concat(char.ToLowerInvariant(conduct[0]).ToString(), conduct.AsSpan(1));

    private string Name(CertificatePerson student) => Shown(student.NameHindi) is { } hindi ? $"{hindi} / {student.Name}" : student.Name;

    // The parents, never the guardian as a parent (BUG-323). With neither on record, the guardian looks after the child.
    private static string OfParent(CertificatePerson student) =>
        (student.Father, student.Mother) switch
        {
            ({ Length: > 0 } father, { Length: > 0 } mother) => $", child of {father} and {mother}",
            ({ Length: > 0 } father, _) => $", child of {father}",
            (_, { Length: > 0 } mother) => $", child of {mother}",
            _ => student.Parent is null ? "" : $", under the care of {student.Parent}",
        };

    private string? Shown(string? hindi) => _saved.Hindi && !string.IsNullOrWhiteSpace(hindi) ? hindi : null;

    private static string Details(SchoolSnapshot school) =>
        string.Join("   ", new[]
        {
            school.Phone.Length > 0 ? $"Phone {school.Phone}" : "",
            school.RegistrationNo is { Length: > 0 } registration ? $"Registration no. {registration}" : "",
        }.Where(part => part.Length > 0));
}
