using SchoolManager.Application.Common;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>The students of the quick search (UI-09).</summary>
public sealed partial class StudentRepository
{
    /// <summary>
    /// The student with exactly this admission number comes first, then names that start with the typed
    /// text, then those where every word starts a name or number, and then the rest. A student who left
    /// comes after the others of the same kind.
    /// </summary>
    internal static SearchGroup<StudentRow> Best(UnitOfWork unit, IReadOnlyList<string> words, long? teacherId, int most)
    {
        var values = new Dictionary<string, object?>
        {
            ["teacherId"] = teacherId,
            ["text"] = string.Join(' ', words),
            ["most"] = most,
        };

        for (var i = 0; i < words.Count; i++)
        {
            values[$"word{i}"] = words[i];
        }

        string Each(string test) => string.Join(" AND ", words.Select((_, i) => test.Replace("@word", $"@word{i}", StringComparison.Ordinal)));

        // The class of every student is looked up only for a teacher. For the others, only the few that are shown need it.
        var found = Query<(long Id, long All)>(
                unit,
                $"""
                SELECT s.id, count(*) OVER () FROM student s {(teacherId is null ? "" : LatestEnrolment)}
                WHERE {Each("instr(s.search_text, @word) > 0")} {(teacherId is null ? "" : $"AND {Seen}")}
                ORDER BY lower(s.admission_no) <> @text, instr(s.search_text, @text) <> 1,
                    NOT ({Each("instr(' ' || s.search_text, ' ' || @word) > 0")}),
                    s.status <> 'ACTIVE', s.full_name COLLATE NOCASE, s.id
                LIMIT @most;
                """,
                values)
            .ToList();

        if (found.Count == 0)
        {
            return SearchGroup<StudentRow>.None;
        }

        var rows = Query<ListRow>(
                unit,
                $"""
                {ListColumns}
                WHERE s.id IN ({string.Join(", ", found.Select(one => one.Id))});
                """)
            .ToDictionary(row => row.Id);

        return new SearchGroup<StudentRow>(
            found.Select(one => rows[one.Id]).Select(row => new StudentRow(
                row.Id, row.AdmissionNo, row.Name, row.Hindi, row.Class ?? "", 0, row.RollNo, row.Parent, row.Phone,
                StatusOf(row.Status))).ToList(),
            (int)found[0].All - found.Count);
    }
}
