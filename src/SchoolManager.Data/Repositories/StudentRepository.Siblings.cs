using SchoolManager.Application.Common;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>Brothers and sisters are the students of one family (TBL-19, DEC-75).</summary>
public sealed partial class StudentRepository : ISiblingStore
{
    private const int MostChoices = 50;

    private const string GroupChanged = "The brothers and sisters were changed by someone else. Look at the list again.";

    // The student @studentId and everyone in the same family.
    private const string InGroup =
        "(s.id = @studentId OR (s.family_id IS NOT NULL AND s.family_id IS (SELECT family_id FROM student WHERE id = @studentId)))";

    public Result<IReadOnlyList<SiblingChoice>> FindToLink(long studentId, string? text) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var words = StudentSearch.Words(text);
        var values = new Dictionary<string, object?> { ["studentId"] = studentId };

        for (var i = 0; i < words.Count; i++)
        {
            values[$"word{i}"] = words[i];
        }

        const string SamePhone = """
            s.id IN (SELECT o.student_id FROM guardian g JOIN guardian o ON o.phone_digits = g.phone_digits
                WHERE g.student_id = @studentId)
            """;
        var fits = words.Count == 0 ? "" : string.Concat(words.Select((_, i) => $" AND instr(s.search_text, @word{i}) > 0"));
        var near = Summaries(unit, $"WHERE NOT {InGroup} AND {SamePhone}{fits}", values);
        var others = words.Count == 0
            ? []
            : Summaries(unit, $"WHERE NOT {InGroup} AND NOT {SamePhone}{fits}", values);

        return Result.Success<IReadOnlyList<SiblingChoice>>(
            near.Select(one => new SiblingChoice(one, true)).Concat(others.Select(one => new SiblingChoice(one, false)))
                .Take(MostChoices).ToList());
    });

    public Result<SiblingLink> Link(long studentId, long otherId, IReadOnlyCollection<long>? agreed, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var own = Group(unit, studentId);
            var others = Group(unit, otherId);

            if (own.Count == 0 || others.Count == 0 || own.Any(one => one.Id == otherId))
            {
                return Refuse<SiblingLink>(GroupChanged);
            }

            var everyone = own.Concat(others).OrderBy(one => one.DateOfBirth).ThenBy(one => one.Id).ToList();
            var ids = everyone.Select(one => one.Id).ToList();

            // Staff say yes to the names they saw, and not to others who came since.
            if (own.Count > 1 && others.Count > 1 && (agreed is null || !ids.ToHashSet().SetEquals(agreed)))
            {
                return Result.Success(new SiblingLink(false, everyone));
            }

            Join(unit, user, ids, Now());
            DiscountRepository.Follow(unit, clock, user, "c.student_id IN @ids", new { ids });
            work.Commit();
            return Result.Success(new SiblingLink(true, everyone));
        });
    }

    public Result Remove(long studentId, long siblingId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var group = Members(unit, [studentId]);

            if (siblingId == studentId || group.All(one => one.Id != siblingId))
            {
                return Refuse<bool>(GroupChanged);
            }

            var now = Now();
            var rest = group.Where(one => one.Id != siblingId).ToList();

            foreach (var member in group)
            {
                // One student alone is no longer a group.
                var isOut = member.Id == siblingId || rest.Count == 1;

                if (isOut)
                {
                    SetFamily(unit, user, member.Id, null, now);
                }

                TellGroup(unit, user, "UNLINK", member, group, isOut ? null : member.FamilyId, isOut ? [] : rest);
            }

            // The discount stops with the next unbilled fee, whatever fees.sibling_leaves says (DEC-75).
            DiscountRepository.Follow(
                unit, clock, user, "c.student_id IN @ids", new { ids = group.Select(one => one.Id).ToList() });
            work.Commit();
            return Result.Success(true);
        });
    }

    private static List<StudentSummary> Group(UnitOfWork unit, long studentId) =>
        Summaries(unit, $"WHERE {InGroup}", new { studentId });

    private static List<Member> Members(UnitOfWork unit, IReadOnlyCollection<long> ids) =>
        Query<(long Id, long? FamilyId, string Name, string AdmissionNo)>(
                unit,
                """
                SELECT id, family_id, full_name, admission_no FROM student
                WHERE id IN @ids OR family_id IN (SELECT family_id FROM student WHERE id IN @ids)
                ORDER BY date_of_birth, id;
                """,
                new { ids })
            .Select(row => new Member(row.Id, row.FamilyId, $"{row.Name} ({row.AdmissionNo})"))
            .ToList();

    /// <summary>
    /// Makes one family of these students, with the families they are in. Every one of them gets a row in the
    /// history. The fees are for the caller.
    /// </summary>
    /// <param name="saving">A student who is being saved gets one new version for the whole save, and not one more.</param>
    /// <returns>False if they were one family already.</returns>
    private static bool Join(UnitOfWork unit, CurrentUser user, IReadOnlyList<long> ids, string now, long? saving = null)
    {
        var members = Members(unit, ids);
        var families = members.Select(one => one.FamilyId).Distinct().ToList();

        if (members.Count < 2 || families is [not null])
        {
            return false;
        }

        var family = families.FirstOrDefault(one => one is not null) ?? NewFamily(unit, user, ids[0], now);

        foreach (var member in members)
        {
            if (member.FamilyId != family)
            {
                SetFamily(unit, user, member.Id, family, now, member.Id == saving);
            }

            var before = member.FamilyId is null ? [] : members.Where(one => one.FamilyId == member.FamilyId).ToList();
            TellGroup(unit, user, "LINK", member, before, family, members);
        }

        return true;
    }

    private static void SetFamily(UnitOfWork unit, CurrentUser user, long id, long? family, string now, bool isSaving = false) =>
        Execute(
            unit,
            isSaving
                ? "UPDATE student SET family_id = @family WHERE id = @id;"
                : """
                  UPDATE student SET family_id = @family, updated_at = @now, updated_by = @user, row_version = row_version + 1
                  WHERE id = @id;
                  """,
            new { id, family, now, user = user.Id });

    private static void TellGroup(
        UnitOfWork unit, CurrentUser user, string action, Member member, IEnumerable<Member> before, long? family,
        IEnumerable<Member> after)
    {
        unit.History.Add(user, new HistoryEntry(
            action, "student", member.Id,
            OldValues: new { familyId = member.FamilyId, siblings = Names(before) },
            NewValues: new { familyId = family, siblings = Names(after) }));

        string Names(IEnumerable<Member> group) => string.Join(", ", group.Where(one => one.Id != member.Id).Select(one => one.Name));
    }

    private sealed record Member(long Id, long? FamilyId, string Name);
}
