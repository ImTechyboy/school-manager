using System.Globalization;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Attendance;

namespace SchoolManager.Application.Reports;

/// <summary>One student's enrolment with the marks kept for it (TASK-055). The marks are as saved, before any day is left out.</summary>
/// <param name="Class">The section, such as "Class 3 A".</param>
/// <param name="Year">The school year, such as "2026-27".</param>
public sealed record AttendanceTrack(
    long EnrolmentId, long StudentId, string Name, int? RollNo, string Class, string Year, DateOnly JoinedOn, DateOnly? LeftOn,
    string? Parent, string? Phone, IReadOnlyList<DayMark> Marks);

/// <summary>What the attendance reports and the Attendance tab of a profile read.</summary>
public interface IAttendanceReads
{
    /// <summary>The school's days off, which decide what is counted.</summary>
    Result<AttendanceDayRules> Rules();

    /// <summary>
    /// The students of a class or section (all of them if both are null) who were in the school during <paramref name="period"/>,
    /// in class and roll order, with their marks in it.
    /// </summary>
    Result<IReadOnlyList<AttendanceTrack>> Tracks(ReportPeriod period, long? classId, long? sectionId);

    /// <summary>
    /// One student's enrolments, newest year first, each with all its marks. For a teacher (<paramref name="teacherId"/>) only the
    /// enrolments in their own sections, and a refusal while teacher logins are off.
    /// </summary>
    Result<IReadOnlyList<AttendanceTrack>> OfStudent(long studentId, long? teacherId);
}

/// <summary>The monthly register (UI-26) and the low attendance list, for those who may export student attendance (REQ-75).</summary>
public sealed class AttendanceReportsAction(IReportStore store, IAttendanceReads reads) : IAction
{
    /// <summary>Students below this percentage are on the low attendance list.</summary>
    public const int LowBelow = 75;

    public const string Legend = "P present, A absent, L late, H half day, V leave, - no school that day. The totals count school days only.";

    public static Permission Permission => new(Area.StudentAttendance, Verb.Export);

    public Task<Result<ReportTable>> RunAsync(CurrentUser user, ReportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () => request.Kind switch
        {
            ReportKind.MonthlyRegister => ReportSteps.With(store.Head(), head => Register(head, request)),
            ReportKind.LowAttendance => request.Period.From > request.Period.To
                ? FeeSetupAccess.Wrong<ReportTable>(ReadReceiptsAction.WrongDates)
                : ReportSteps.With(store.Head(), head => Low(head, request)),
            _ => throw new ArgumentException($"{request.Kind} is not an attendance report.", nameof(request)),
        });
    }

    /// <summary>The latest time this month came round that is not after today, so "January" asked for in December is last January.</summary>
    public static ReportPeriod MonthOf(DateOnly today, int month) =>
        ReportPeriod.Month(new DateOnly(month <= today.Month ? today.Year : today.Year - 1, month, 1));

    private Result<ReportTable> Register(ReportHead head, ReportRequest request)
    {
        var month = MonthOf(head.Today, request.Month);

        return ReportSteps.With(reads.Rules(), rules => ReportSteps.With(
            reads.Tracks(month, request.ClassId, request.SectionId), tracks => RegisterTable(head, month, rules.Calendar, tracks, request)));
    }

    private static ReportTable RegisterTable(
        ReportHead head, ReportPeriod month, SchoolCalendar calendar, IReadOnlyList<AttendanceTrack> tracks, ReportRequest request)
    {
        var days = Enumerable.Range(0, month.To.DayNumber - month.From.DayNumber + 1).Select(at => month.From.AddDays(at)).ToList();
        var oneSection = request.SectionId is not null;
        List<ReportColumn> columns = [];

        if (!oneSection)
        {
            columns.Add(new("Class", 9));
        }

        columns.Add(new("Roll", 3, true));
        columns.Add(new("Student", 12));
        columns.AddRange(days.Select(day => new ReportColumn(day.Day.ToString(CultureInfo.InvariantCulture), 1.6, false, false, Tight: true)));
        columns.AddRange(
        [
            new("P", 3.8, true, true, Tight: true), new("A", 3.8, true, true, Tight: true), new("L", 3.8, true, true, Tight: true),
            new("H", 3.8, true, true, Tight: true), new("V", 3.8, true, true, Tight: true), new("%", 3.5, true, false, Tight: true),
        ]);

        var rows = tracks.Select(track =>
        {
            var marks = track.Marks.ToDictionary(mark => mark.Day, mark => mark.Status);
            var counted = track.Marks.Where(mark => Counted(mark.Day, track, calendar)).Select(mark => mark.Status).ToList();
            var percent = AttendancePercent.Of(track.Marks, calendar, track.JoinedOn, track.LeftOn);
            List<object?> cells = [];

            if (!oneSection)
            {
                cells.Add(track.Class);
            }

            cells.Add(track.RollNo);
            cells.Add(track.Name);
            cells.AddRange(days.Select(day => (object?)Cell(day, track, calendar, marks)));
            cells.AddRange(
            [
                counted.Count(status => status == AttendanceStatus.Present), counted.Count(status => status == AttendanceStatus.Absent),
                counted.Count(status => status == AttendanceStatus.Late), counted.Count(status => status == AttendanceStatus.HalfDay),
                counted.Count(status => status == AttendanceStatus.Leave), percent is { } value ? $"{value}%" : string.Empty,
            ]);
            return new ReportRow(cells);
        }).ToList();

        var notes = new List<string> { Legend };

        if (tracks.Count > 0 && tracks.All(track => track.Marks.Count == 0))
        {
            notes.Insert(0, "Nothing was marked this month.");
        }

        if (tracks.Count > 0)
        {
            notes.Add(tracks.Count == 1 ? "1 student" : $"{IndianFormat.Count(tracks.Count)} students");
        }

        return new(
            "Monthly register", $"{About(request, tracks)}, {month.From.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}", head, columns, rows, Permission)
        {
            Notes = notes,
        };
    }

    private static string About(ReportRequest request, IReadOnlyList<AttendanceTrack> tracks) =>
        request.SectionId is not null && tracks.Count > 0 ? tracks[0].Class
        : request.ClassId is not null && tracks.Count > 0 ? tracks[0].Class[..tracks[0].Class.LastIndexOf(' ')]
        : request.SectionId is not null || request.ClassId is not null ? "One class"
        : "All classes";

    private static bool Counted(DateOnly day, AttendanceTrack track, SchoolCalendar calendar) =>
        calendar.IsSchoolDay(day, forStudents: true) && day >= track.JoinedOn && (track.LeftOn is not { } left || day <= left);

    // Nothing before the student joined or after they left. A day off shows a dash.
    private static string Cell(DateOnly day, AttendanceTrack track, SchoolCalendar calendar, Dictionary<DateOnly, AttendanceStatus> marks)
    {
        if (day < track.JoinedOn || (track.LeftOn is { } left && day > left))
        {
            return string.Empty;
        }

        if (!calendar.IsSchoolDay(day, forStudents: true))
        {
            return "-";
        }

        return marks.TryGetValue(day, out var status) ? Letter(status) : string.Empty;
    }

    private static string Letter(AttendanceStatus status) => status switch
    {
        AttendanceStatus.Present => "P",
        AttendanceStatus.Absent => "A",
        AttendanceStatus.Late => "L",
        AttendanceStatus.HalfDay => "H",
        _ => "V",
    };

    // One decimal place, so that 74.51% is not read as the 75% that the list is below.
    private static string Tenths(int? tenths) =>
        tenths is { } value ? $"{value / 10}.{value % 10}%" : string.Empty;

    private Result<ReportTable> Low(ReportHead head, ReportRequest request) => ReportSteps.With(
        reads.Rules(), rules => ReportSteps.With(reads.Tracks(request.Period, request.ClassId, null), tracks =>
        {
            var low = tracks
                .Where(track => AttendancePercent.Below(track.Marks, rules.Calendar, LowBelow, track.JoinedOn, track.LeftOn))
                .Select(track => (Track: track, Percent: AttendancePercent.Tenths(track.Marks, rules.Calendar, track.JoinedOn, track.LeftOn)))
                .OrderBy(pair => pair.Percent).ThenBy(pair => pair.Track.Class, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(pair => pair.Track.RollNo ?? int.MaxValue)
                .ToList();

            return new ReportTable(
                "Low attendance",
                $"Below {LowBelow}%, {request.Period.Words}",
                head,
                [
                    new("Class", 14), new("Roll no.", 7, true), new("Student", 20), new("School days", 10, true), new("Absent", 8, true),
                    new("Attendance", 10, true), new("Parent", 17), new("Phone", 12),
                ],
                [
                    .. low.Select(pair =>
                    {
                        var counted = pair.Track.Marks.Where(mark => Counted(mark.Day, pair.Track, rules.Calendar)).ToList();

                        return new ReportRow(
                        [
                            pair.Track.Class, pair.Track.RollNo, pair.Track.Name, counted.Count,
                            counted.Count(mark => mark.Status == AttendanceStatus.Absent), Tenths(pair.Percent), pair.Track.Parent, pair.Track.Phone,
                        ]);
                    }),
                ],
                Permission)
            {
                Notes = low.Count == 0 ? [] : [low.Count == 1 ? "1 student" : $"{IndianFormat.Count(low.Count)} students"],
            };
        }));
}

/// <summary>A month of one school year on the Attendance tab of a profile.</summary>
public sealed record AttendanceMonth(string Name, int Present, int Late, int HalfDay, int Absent, int Leave, int? Percent);

/// <summary>One school year of a student on the Attendance tab (UI-11).</summary>
public sealed record AttendanceYear(
    string Year, string Class, int? Percent, int Present, int Late, int HalfDay, int Absent, int Leave,
    IReadOnlyList<AttendanceMonth> Months, IReadOnlyList<DateOnly> AbsentOn);

/// <summary>The Attendance tab of the student profile (UI-11): each school year with its percentage, months and days absent.</summary>
public sealed class ReadStudentAttendanceAction(IAttendanceReads reads) : IAction
{
    public static Permission Permission => new(Area.StudentAttendance, Verb.View);

    public async Task<Result<IReadOnlyList<AttendanceYear>>> RunAsync(CurrentUser user, long studentId)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<IReadOnlyList<AttendanceYear>>(allowed.Error!);
        }

        // A teacher reads the students of their own classes only, as the profile does (BUG-401).
        var teacherId = TeacherScope.Id(user, allowed.Value);

        return await Task.Run(() => ReportSteps.With(
            reads.Rules(), rules => ReportSteps.With(reads.OfStudent(studentId, teacherId), tracks => Years(rules.Calendar, tracks))));
    }

    private static Result<IReadOnlyList<AttendanceYear>> Years(SchoolCalendar calendar, IReadOnlyList<AttendanceTrack> tracks) =>
        Result.Success<IReadOnlyList<AttendanceYear>>([.. tracks.Select(track =>
        {
            var counted = track.Marks
                .Where(mark => calendar.IsSchoolDay(mark.Day, forStudents: true) && mark.Day >= track.JoinedOn
                    && (track.LeftOn is not { } left || mark.Day <= left))
                .OrderBy(mark => mark.Day)
                .ToList();
            int Of(IEnumerable<DayMark> marks, AttendanceStatus status) => marks.Count(mark => mark.Status == status);

            var months = counted.GroupBy(mark => (mark.Day.Year, mark.Day.Month)).OrderBy(group => group.Key).Select(group => new AttendanceMonth(
                new DateOnly(group.Key.Year, group.Key.Month, 1).ToString("MMMM yyyy", CultureInfo.InvariantCulture),
                Of(group, AttendanceStatus.Present), Of(group, AttendanceStatus.Late), Of(group, AttendanceStatus.HalfDay),
                Of(group, AttendanceStatus.Absent), Of(group, AttendanceStatus.Leave), AttendancePercent.Of(group, calendar))).ToList();

            return new AttendanceYear(
                track.Year, track.Class, AttendancePercent.Of(counted, calendar), Of(counted, AttendanceStatus.Present),
                Of(counted, AttendanceStatus.Late), Of(counted, AttendanceStatus.HalfDay), Of(counted, AttendanceStatus.Absent),
                Of(counted, AttendanceStatus.Leave), months,
                [.. counted.Where(mark => mark.Status == AttendanceStatus.Absent).Select(mark => mark.Day)]);
        })]);
}
