using System.Globalization;
using System.Text.Json;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

public sealed partial class StudentRepository
{
    /// <summary>The finalised results of a student, newest year first, with every paper from the saved working (TBL-60, UI-11).</summary>
    private static List<StudentResult> ResultsOf(UnitOfWork unit, long studentId) =>
        [.. Query<(string Year, string Class, long? Percent, string? Grade, string Outcome, string Suggestion, string? Decision, string Detail)>(
            unit,
            $"""
            SELECT y.label, {GroupName} || ' ' || c.name, f.percent_x100, f.grade, f.outcome, f.suggestion, f.decision, f.detail_json
            FROM final_result f JOIN enrolment e ON e.id = f.enrolment_id JOIN academic_year y ON y.id = e.academic_year_id
            JOIN class_section c ON c.id = e.class_section_id
            JOIN class_level l ON l.id = c.class_level_id LEFT JOIN stream t ON t.id = c.stream_id
            WHERE e.student_id = @studentId AND f.finalised_at IS NOT NULL ORDER BY y.start_date DESC, e.id DESC;
            """,
            new { studentId })
            .Select(row => new StudentResult(
                row.Year,
                row.Class,
                row.Percent is { } percent ? $"{(percent / 100m).ToString("0.00", CultureInfo.InvariantCulture)}%" : null,
                row.Grade,
                row.Outcome switch { "PASS" => "Pass", "FAIL" => "Fail", _ => "No result" },
                (row.Decision ?? row.Suggestion) switch { "PROMOTE" => "Promote", "REPEAT" => "Repeat", _ => null },
                Papers(row.Detail)))];

    private static List<ResultPaperLine> Papers(string detail)
    {
        var lines = new List<ResultPaperLine>();
        using var document = JsonDocument.Parse(detail);

        foreach (var subject in document.RootElement.GetProperty("subjects").EnumerateArray())
        {
            foreach (var paper in subject.GetProperty("papers").EnumerateArray())
            {
                var max = paper.GetProperty("maxX100").GetInt32();
                var marks = paper.GetProperty("marksX100").GetInt32();
                var grace = paper.GetProperty("graceX100").GetInt32();
                var text = paper.GetProperty("status").GetString() switch
                {
                    "Absent" => "Absent",
                    "Medical" => "Medical",
                    _ => $"{Number(marks + grace)} of {Number(max)}{(grace > 0 ? $" (with {Number(grace)} grace)" : string.Empty)}",
                };
                var percent = paper.GetProperty("percentX100");

                lines.Add(new ResultPaperLine(
                    subject.GetProperty("subject").GetString()!,
                    paper.GetProperty("exam").GetString()!,
                    text,
                    percent.ValueKind == JsonValueKind.Number ? $"{(percent.GetInt32() / 100m).ToString("0.00", CultureInfo.InvariantCulture)}%" : null,
                    paper.GetProperty("counted").GetBoolean()));
            }
        }

        return lines;
    }

    private static string Number(int x100) => (x100 / 100m).ToString("0.##", CultureInfo.InvariantCulture);
}
