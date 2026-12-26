using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Application.Reports;

/// <summary>The Students group of UI-40, and the Students list as a report (DEC-71). None has any fee data.</summary>
public sealed class StudentReportsAction(IReportStore store, IStudentQueries students) : IAction
{
    public static Permission Permission => new(Area.StudentDetails, Verb.Export);

    public Task<Result<ReportTable>> RunAsync(CurrentUser user, ReportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () => ReportSteps.Make(store, request, head => request.Kind switch
        {
            ReportKind.ClassList => List(head, "Class list", new StudentFilter(request.ClassId, request.SectionId), []),
            ReportKind.Admissions => ReportSteps.With(store.Admitted(request.Period), rows => Admitted(head, request.Period, rows)),
            ReportKind.Left => ReportSteps.With(store.Left(request.Period), rows => Left(head, request.Period, rows)),
            ReportKind.Birthdays => ReportSteps.With(store.Birthdays(request.Month), rows => Birthdays(head, request.Month, rows)),
            _ => throw new ArgumentException($"{request.Kind} is not a student report.", nameof(request)),
        }));
    }

    /// <summary>All sections. Those who may export all students may choose any.</summary>
    internal Result<IReadOnlyList<SectionChoice>> Sections() => students.Sections(null);

    /// <summary>The students of UI-10 with its filters.</summary>
    /// <param name="order">The ids in the order of the screen.</param>
    public Task<Result<ReportTable>> ListAsync(CurrentUser user, StudentFilter filter, IReadOnlyList<long> order)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(order);

        return FeeSetupAccess.IfAllowedAsync(
            user, Permission, () => ReportSteps.With(store.Head(), head => List(head, "Students", filter, order)));
    }

    private Result<ReportTable> List(ReportHead head, string title, StudentFilter filter, IReadOnlyList<long> order) =>
        ReportSteps.With(students.Sections(teacherId: null), sections => ReportSteps.With(
            students.List(filter, teacherId: null),
            list => Table(head, title, About(filter, sections), ReportSteps.InOrder(list.Rows, row => row.Id, order), filter.Status is null)));

    private static ReportTable Table(ReportHead head, string title, string about, IReadOnlyList<StudentRow> rows, bool withStatus)
    {
        ReportColumn[] columns =
        [
            new("Class", 15), new("Roll no.", 7, true), new("Admission no.", 12), new("Student", 20), new("Name in Hindi", 17),
            new("Parent", 17), new("Phone", 12),
        ];

        return new(
            title,
            about,
            head,
            withStatus ? [.. columns, new ReportColumn("Status", 10)] : columns,
            [
                .. rows.Select(row => new ReportRow(
                [
                    row.ClassName, row.RollNo, row.AdmissionNo, row.Name, row.NameHindi, row.Parent, row.Phone,
                    .. withStatus ? [NameOf(row.Status)] : Array.Empty<object?>(),
                ])),
            ],
            Permission)
        {
            Notes = Count(rows.Count),
        };
    }

    private static string About(StudentFilter filter, IReadOnlyList<SectionChoice> sections)
    {
        var section = sections.FirstOrDefault(one => one.Id == filter.SectionId);
        var about = new List<string>
        {
            section is not null ? $"{section.GroupName} {section.Name}"
                : filter.ClassId is null ? "All classes"
                : sections.FirstOrDefault(one => one.ClassId == filter.ClassId)?.ClassName ?? "One class",
        };

        // A list of today's students needs no word for it.
        if (filter.Status is not StudentStatus.Active)
        {
            about.Add(filter.Status is { } status ? NameOf(status) : "Active and left");
        }

        ReportSteps.AddText(about, filter.Text);
        return string.Join(", ", about);
    }

    private static ReportTable Admitted(ReportHead head, ReportPeriod period, IReadOnlyList<StudentMove> rows) => new(
        "Admissions",
        period.Words,
        head,
        [
            new("Admitted on", 13), new("Admission no.", 12), new("Student", 20), new("Name in Hindi", 17), new("Class now", 15),
            new("Parent", 17), new("Phone", 12),
        ],
        [.. rows.Select(row => new ReportRow([row.On, row.AdmissionNo, row.Name, row.NameHindi, row.ClassName, row.Parent, row.Phone]))],
        Permission)
    {
        Notes = Count(rows.Count),
    };

    private static ReportTable Left(ReportHead head, ReportPeriod period, IReadOnlyList<StudentMove> rows) => new(
        "Students who left",
        period.Words,
        head,
        [
            new("Left on", 11), new("Admission no.", 11), new("Student", 18), new("Name in Hindi", 15), new("Last class", 14),
            new("Parent", 15), new("Phone", 11), new("Reason", 20),
        ],
        [
            .. rows.Select(row => new ReportRow(
            [
                row.On, row.AdmissionNo, row.Name, row.NameHindi, row.ClassName, row.Parent, row.Phone,
                row.HasPassedOut ? "Passed out" : row.Reason,
            ])),
        ],
        Permission)
    {
        Notes = Count(rows.Count),
    };

    // Of the next time this month comes, so a list made in December for January says the right age.
    private static ReportTable Birthdays(ReportHead head, int month, IReadOnlyList<StudentBirthday> rows)
    {
        var year = month < head.Today.Month ? head.Today.Year + 1 : head.Today.Year;

        return new(
            "Birthdays",
            new DateOnly(year, month, 1).ToString("MMMM yyyy", CultureInfo.InvariantCulture),
            head,
            [
                new("Birthday", 10), new("Student", 24), new("Name in Hindi", 20), new("Class", 16), new("Turns", 7, true),
                new("Phone", 13), new("Admission no.", 13),
            ],
            [
                .. rows.Select(row => new ReportRow(
                [
                    row.Born.ToString("d MMM", CultureInfo.InvariantCulture), row.Name, row.NameHindi, row.ClassName,
                    year - row.Born.Year, row.Phone, row.AdmissionNo,
                ])),
            ],
            Permission)
        {
            Notes = Count(rows.Count),
        };
    }

    private static string NameOf(StudentStatus status) => status == StudentStatus.PassedOut ? "Passed out" : status.ToString();

    private static IReadOnlyList<string> Count(int count) =>
        count == 0 ? [] : [count == 1 ? "1 student" : $"{IndianFormat.Count(count)} students"];
}
