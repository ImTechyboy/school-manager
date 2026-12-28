using System.Text.Json;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Data.Repositories;

/// <summary>UI-13: many students from one file, all together or none.</summary>
public sealed partial class StudentRepository : IImportStore
{
    private const int TellEvery = 50;

    public Result<ImportFacts> ReadFacts() => _work.Run(work => Facts((UnitOfWork)work));

    public Result<SheetChoices> ReadChoices() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        return Result.Success(new SheetChoices(
            Sections(unit, null).Where(section => section.InUse).GroupBy(section => section.GroupName)
                .Select(group => (group.Key, (IReadOnlyList<string>)group.Select(section => section.Name).ToList())).ToList(),
            unit.Settings.Get(Settings.FeesStartDate)));
    });

    public Result<int> Import(
        StudentFile file, Func<ImportFacts, Result<ImportPlan>> choose, CurrentUser user, IProgress<int>? saved,
        CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(choose);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var facts = Facts(unit);

            if (!facts.IsSuccess)
            {
                return Result.Failure<int>(facts.Error!);
            }

            var chosen = choose(facts.Value);

            if (!chosen.IsSuccess)
            {
                return Result.Failure<int>(chosen.Error!);
            }

            var students = chosen.Value.Students;
            var ids = new Dictionary<int, long>();
            var year = CurrentYear(unit)!.Value;
            var now = Now();
            var lastEnrolment = Query<long>(unit, "SELECT coalesce(max(id), 0) FROM enrolment;").Single();
            var done = 0;

            foreach (var student in students)
            {
                var (id, _) = AddStudent(
                    unit, user, student.Admission, student.AdmissionNo, year, student.Admission.ClassSectionId!.Value, [], now);
                ids[student.Row] = id;
                var dues = student.PreviousDues == Money.Zero
                    ? Result.Success(true)
                    : ChargeRepository.WritePreviousDues(unit, clock, user, id, student.PreviousDues);

                if (!dues.IsSuccess)
                {
                    return Result.Failure<int>(dues.Error!);
                }

                if (++done % TellEvery == 0)
                {
                    saved?.Report(done);
                    stop.ThrowIfCancellationRequested();
                }
            }

            // Before the fees are made, so that the first ones have the discount already (DEC-75).
            var inSchool = new List<long>();

            foreach (var family in chosen.Value.Families)
            {
                stop.ThrowIfCancellationRequested();
                Join(unit, user, [.. family.Rows.Select(row => ids[row]), .. family.StudentIds], now);
                inSchool.AddRange(family.StudentIds);
            }

            var fees = ChargeRepository.MakeForNew(unit, clock, user, lastEnrolment);

            if (!fees.IsSuccess)
            {
                return Result.Failure<int>(fees.Error!);
            }

            if (inSchool.Count > 0)
            {
                // A new younger or older child can change the place of those who were here before.
                DiscountRepository.Follow(
                    unit, clock, user, "c.student_id IN (SELECT value FROM json_each(@inSchool))",
                    new { inSchool = JsonSerializer.Serialize(inSchool) });
            }

            // A number of the school's own is never given to another student (DEC-74).
            unit.Numbers.StartAfter("ADMISSION", "ALL", ImportCheck.HighestNumber(file));
            var batch = Insert(
                unit,
                """
                INSERT INTO import_batch (kind, file_name, file_sha256, rows_total, rows_added, rows_skipped, created_at, created_by)
                VALUES ('STUDENTS', @Name, @Sha256, @total, @added, @total - @added, @now, @user) RETURNING id;
                """,
                new { file.Name, file.Sha256, total = file.Rows.Count, added = students.Count, now, user = user.Id });
            unit.History.Add(user, new HistoryEntry(
                "ADD", "import_batch", batch,
                NewValues: new { kind = "STUDENTS", fileName = file.Name, rows = file.Rows.Count, added = students.Count }));
            stop.ThrowIfCancellationRequested();
            unit.Commit();
            return Result.Success(students.Count);
        });
    }

    private static Result<ImportFacts> Facts(UnitOfWork unit)
    {
        if (CurrentYear(unit) is not { } year)
        {
            return Refuse<ImportFacts>(NoYear);
        }

        if (unit.Settings.Get(Settings.FeesStartDate) is null)
        {
            return Refuse<ImportFacts>(CreateChargesAction.FinishSetup);
        }

        var phones = Query<(long Id, string Phone)>(
                unit, "SELECT student_id, phone_digits FROM guardian WHERE phone_digits IS NOT NULL;")
            .ToLookup(row => row.Id, row => row.Phone);
        var students = Query<(long Id, string AdmissionNo, string Name, string? Hindi, string Birth, string? Srn, long? FamilyId, long IsActive)>(
                unit,
                """
                SELECT id, admission_no, full_name, name_hindi, date_of_birth, srn_apaar_id, family_id, status = 'ACTIVE'
                FROM student ORDER BY id;
                """)
            .Select(row => new KnownStudent(
                row.AdmissionNo, row.Name, row.Hindi, Day(row.Birth), row.Srn, phones[row.Id].Distinct().ToList(), row.Id,
                row.FamilyId, row.IsActive == 1))
            .ToList();
        var next = Query<(long Next, long Digits)>(
                unit, "SELECT next_number, min_digits FROM number_series WHERE series = 'ADMISSION' AND scope = 'ALL';")
            .DefaultIfEmpty((1, 4)).Single();
        var houses = Query<(long Id, string Name, string Colour, long Active)>(unit, "SELECT id, name, colour, is_active FROM house ORDER BY id;")
            .Select(row => new HouseChoice(row.Id, row.Name, HouseStore.Colour(row.Colour), row.Active == 1))
            .ToList();
        return Result.Success(new ImportFacts(Sections(unit, null), year.End, students, next.Next, (int)next.Digits) { Houses = houses });
    }
}
