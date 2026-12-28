using SchoolManager.Application.Common;
using SchoolManager.Application.IdCards;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>The students and what their ID cards show (TASK-068). It only reads.</summary>
public sealed partial class StudentRepository : IIdCardStore
{
    Result<IReadOnlyList<IdCardStudent>> IIdCardStore.List(StudentFilter filter, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var listed = List(filter, null);

        if (!listed.IsSuccess)
        {
            return Result.Failure<IReadOnlyList<IdCardStudent>>(listed.Error!);
        }

        return _work.Run(work =>
        {
            var withPhoto = Query<long>((UnitOfWork)work, "SELECT id FROM student WHERE photo_id IS NOT NULL;").ToHashSet();
            var more = Query<(long Id, string Address, long Check, string? House, string? Colour)>(
                (UnitOfWork)work,
                """
                SELECT s.id, s.id_card_address, s.id_card_address_check, h.name, h.colour
                FROM student s LEFT JOIN house h ON h.id = s.house_id;
                """).ToDictionary(row => row.Id);
            IReadOnlyList<IdCardStudent> cards =
            [
                .. listed.Value.Rows
                    .Select(row => new IdCardStudent(
                        row.Id, row.Name, row.NameHindi, row.AdmissionNo, row.ClassName, row.Parent, row.Phone, withPhoto.Contains(row.Id),
                        more.GetValueOrDefault(row.Id).House,
                        more.GetValueOrDefault(row.Id).Colour is { } colour ? HouseStore.Colour(colour) : null,
                        more.GetValueOrDefault(row.Id).Address,
                        more.GetValueOrDefault(row.Id).Check == 1))
                    .OrderBy(card => card.HasPhoto && !card.AddressCheck),
            ];

            return Result.Success(cards);
        });
    }

    Result IIdCardStore.RecordExport(CurrentUser user, string className, int cards, IdCardPageType pageType)
    {
        ArgumentNullException.ThrowIfNull(user);

        // The class and the number only: no student's name goes into the history (TASK-089).
        var done = _work.Run(work =>
        {
            work.History.Add(user, new HistoryEntry(
                "EXPORT", "id_card_export", NewValues: new { className, cards, pages = pageType == IdCardPageType.Card ? "One card on each page" : "A4 sheets of 9" }));
            work.Commit();

            return Result.Success(true);
        });

        return done.IsSuccess ? Result.Success() : Result.Failure(done.Error!);
    }

    Result<IdCardSheet> IIdCardStore.Read(IReadOnlyList<long> studentIds, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(studentIds);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (ReceiptRepository.School(unit) is not { } school)
            {
                return Refuse<IdCardSheet>(IdCardRules.NoSchool);
            }

            var year = Query<string>(unit, "SELECT label FROM academic_year WHERE is_current = 1;").FirstOrDefault() ?? string.Empty;
            var logo = school.LogoId is { } logoId
                ? Query<byte[]>(unit, "SELECT content FROM attachment WHERE id = @logoId;", new { logoId }).FirstOrDefault()
                : null;
            var cards = new List<IdCardFace>();

            foreach (var id in studentIds)
            {
                var person = Query<(string Name, string? Hindi, string AdmissionNo, string? Class, string? Parent, string? Phone, byte[]? Photo,
                    string Address, long Check, string? House, string? HouseColour)>(
                    unit,
                    """
                    SELECT s.full_name, s.name_hindi, s.admission_no, l.name || ifnull(' ' || t.name, '') || ' ' || c.name,
                        (SELECT full_name FROM guardian WHERE student_id = s.id AND is_primary = 1),
                        (SELECT phone FROM guardian WHERE student_id = s.id AND is_primary = 1),
                        (SELECT content FROM attachment WHERE id = s.photo_id),
                        s.id_card_address, s.id_card_address_check, h.name, h.colour
                    FROM student s
                    LEFT JOIN house h ON h.id = s.house_id
                    LEFT JOIN enrolment e ON e.id = (
                        SELECT n.id FROM enrolment n JOIN academic_year y ON y.id = n.academic_year_id
                        WHERE n.student_id = s.id ORDER BY y.start_date DESC LIMIT 1)
                    LEFT JOIN class_section c ON c.id = e.class_section_id
                    LEFT JOIN class_level l ON l.id = c.class_level_id
                    LEFT JOIN stream t ON t.id = c.stream_id
                    WHERE s.id = @id;
                    """,
                    new { id }).ToList();

                if (person is [var row])
                {
                    cards.Add(new IdCardFace(
                        new IdCardStudent(
                            id, row.Name, row.Hindi, row.AdmissionNo, row.Class ?? "-", row.Parent, row.Phone, row.Photo is not null,
                            row.House, row.HouseColour is { } colour ? HouseStore.Colour(colour) : null, row.Address, row.Check == 1),
                        row.Photo));
                }
            }

            return Result.Success(new IdCardSheet(school, logo, year, unit.Settings.Get(Settings.ReceiptHindi), cards, IdCardLookStore.Look(unit)));
        });
    }
}
