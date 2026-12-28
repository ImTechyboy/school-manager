using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>Changing class or section, leaving and coming back. The fees are saved together with the rest.</summary>
public sealed partial class StudentRepository : IStudentMoves
{
    private const string NotFound = "This student was not found.";

    public Result ChangeSection(SectionChange change, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(user);

        return Move(change.StudentId, change.RowVersion, user, (unit, student, now) =>
        {
            if (student.Status != "ACTIVE")
            {
                return "This student has left.";
            }

            if (CurrentEnrolment(unit, change.StudentId) is not { } enrolment)
            {
                return "This student is not in a class this year.";
            }

            if (enrolment.SectionId == change.SectionId)
            {
                return ChangeSectionAction.SameSection;
            }

            // A finalised result belongs to its section: moving the student would make the new section look finalised (BUG-397).
            if (Query<long>(unit, "SELECT count(*) FROM final_result WHERE enrolment_id = @Id AND finalised_at IS NOT NULL;", new { enrolment.Id }).Single() > 0)
            {
                return ChangeSectionAction.ResultsFinalised;
            }

            // A student must not join a section whose results are finalised: that one would have no result (BUG-419).
            if (Query<long>(
                unit,
                "SELECT count(*) FROM final_result f JOIN enrolment e ON e.id = f.enrolment_id WHERE e.class_section_id = @SectionId AND f.finalised_at IS NOT NULL;",
                new { change.SectionId }).Single() > 0)
            {
                return ChangeSectionAction.NewSectionFinalised;
            }

            var section = Query<(long ClassId, long? StreamId)>(
                    unit,
                    """
                    SELECT s.class_level_id, s.stream_id FROM class_section s
                    JOIN class_level l ON l.id = s.class_level_id
                    WHERE s.id = @SectionId AND s.academic_year_id = @YearId AND l.is_active = 1;
                    """,
                    new { change.SectionId, enrolment.YearId })
                .ToList();

            if (section is not [var next])
            {
                return ChangeSectionAction.NoSection;
            }

            // Another class has its own optional subjects. Another section of the same class keeps them.
            var sameSubjects = next.ClassId == enrolment.ClassId && next.StreamId == enrolment.StreamId;
            var subjects = (change.OptionalSubjectIds ?? []).Distinct().ToList();

            if (!sameSubjects && !AreOptional(unit, subjects, enrolment.YearId, next.ClassId, next.StreamId))
            {
                return "Choose optional subjects of this class.";
            }

            var rollNo = Query<long?>(unit, "SELECT roll_no FROM enrolment WHERE id = @Id;", new { enrolment.Id }).Single();
            Execute(
                unit,
                """
                UPDATE enrolment SET class_section_id = @SectionId, roll_no = NULL, updated_at = @now, updated_by = @user,
                    row_version = row_version + 1
                WHERE id = @Id;
                """,
                new { change.SectionId, now, user = user.Id, enrolment.Id });
            unit.History.Add(user, new HistoryEntry(
                "EDIT", "enrolment", enrolment.Id,
                OldValues: Place(enrolment.SectionId, rollNo),
                NewValues: Place(change.SectionId!.Value, null, rollNo is not null)));

            if (!sameSubjects)
            {
                ChangeSubjects(unit, user, change.StudentId, subjects, now);
            }

            return null;
        });
    }

    public Result MarkLeft(Leaving leaving, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(leaving);
        ArgumentNullException.ThrowIfNull(user);

        return Move(leaving.StudentId, leaving.RowVersion, user, (unit, student, now) => Depart(unit, user, student, leaving, now));
    }

    // The student's own row and class are closed on the day. The fees follow in Move.
    private static string? Depart(UnitOfWork unit, CurrentUser user, Standing student, Leaving leaving, string now)
    {
        if (student.Status != "ACTIVE")
        {
            return "This student has already left.";
        }

        var day = leaving.LeftOn!.Value;
        var enrolment = CurrentEnrolment(unit, leaving.StudentId);

        if (day < Day(enrolment?.JoinedOn ?? student.Admitted))
        {
            return MarkLeftAction.TooEarly;
        }

        Execute(
            unit,
            "UPDATE student SET status = 'LEFT', left_on = @day, left_reason = @Reason WHERE id = @StudentId;",
            new { day = Date(day), leaving.Reason, leaving.StudentId });

        if (enrolment is not null)
        {
            Leave(unit, user, enrolment.Id, Date(day), now);
        }

        unit.History.Add(user, new HistoryEntry(
            "LEFT", "student", leaving.StudentId, leaving.Reason, NewValues: new { leftOn = Date(day) }));
        return null;
    }

    public Result TakeBack(Returning returning, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(returning);
        ArgumentNullException.ThrowIfNull(user);
        var back = returning.BackOn!.Value;

        return Move(
            returning.StudentId, returning.RowVersion, user,
            (unit, student, now) =>
            {
                if (student.Status != "LEFT")
                {
                    return "This student has not left.";
                }

                if (CurrentEnrolment(unit, returning.StudentId) is not { LeftOn: not null } enrolment)
                {
                    return TakeBackAction.OtherYear;
                }

                if (back <= Day(student.LeftOn!))
                {
                    return TakeBackAction.TooEarly;
                }

                if (Count(
                    unit, "SELECT count(*) FROM class_level WHERE id = @ClassId AND is_active = 1;", new { enrolment.ClassId }) == 0)
                {
                    return TakeBackAction.HiddenClass;
                }

                // The roll number may have gone to someone else meanwhile.
                Execute(
                    unit,
                    """
                    UPDATE enrolment SET roll_no = NULL WHERE id = @Id AND EXISTS (
                        SELECT 1 FROM enrolment other WHERE other.class_section_id = enrolment.class_section_id
                            AND other.roll_no = enrolment.roll_no AND other.left_on IS NULL);
                    """,
                    new { enrolment.Id });
                Leave(unit, user, enrolment.Id, null, now);
                Execute(
                    unit,
                    "UPDATE student SET status = 'ACTIVE', left_on = NULL, left_reason = NULL WHERE id = @StudentId;",
                    new { returning.StudentId });
                unit.History.Add(user, new HistoryEntry(
                    "BACK", "student", returning.StudentId,
                    OldValues: new { leftOn = student.LeftOn, reason = student.LeftReason },
                    NewValues: new { backOn = Date(back) }));
                return null;
            },
            back);
    }

    // The step says why it cannot be done, or null. The fees come last, when everything else is in place.
    private Result Move(
        long studentId, long rowVersion, CurrentUser user, Func<UnitOfWork, Standing, string, string?> step,
        DateOnly? back = null) => _work.Run(work =>
    {
        var done = MoveIn((UnitOfWork)work, studentId, rowVersion, user, step, back);

        if (done.IsSuccess)
        {
            work.Commit();
        }

        return done;
    });

    // The same, inside a save that someone else commits, so that more can be saved with it.
    private Result<bool> MoveIn(
        UnitOfWork unit, long studentId, long rowVersion, CurrentUser user,
        Func<UnitOfWork, Standing, string, string?> step, DateOnly? back = null)
    {
        var now = Now();
        var found = Query<Standing>(
                unit,
                """
                SELECT row_version AS Version, status AS Status, admission_date AS Admitted, left_on AS LeftOn,
                    left_reason AS LeftReason
                FROM student WHERE id = @studentId;
                """,
                new { studentId })
            .ToList();

        if (found is not [var student])
        {
            return Refuse<bool>(NotFound);
        }

        if (student.Version != rowVersion)
        {
            return Refuse<bool>(ConcurrentChange.Message);
        }

        if (step(unit, student, now) is { } refused)
        {
            return Refuse<bool>(refused);
        }

        Execute(
            unit,
            "UPDATE student SET updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @studentId;",
            new { now, user = user.Id, studentId });
        var fees = back is { } day
            ? ChargeRepository.FitAfterReturn(unit, clock, user, studentId, Day(student.LeftOn!), day)
            : ChargeRepository.Fit(unit, clock, user, studentId);

        return fees.IsSuccess ? Result.Success(true) : Result.Failure<bool>(fees.Error!);
    }

    private static void Leave(UnitOfWork unit, CurrentUser user, long enrolmentId, string? leftOn, string now) => Execute(
        unit,
        """
        UPDATE enrolment SET left_on = @leftOn, updated_at = @now, updated_by = @user, row_version = row_version + 1
        WHERE id = @enrolmentId;
        """,
        new { leftOn, now, user = user.Id, enrolmentId });

    private static Dictionary<string, object?> Place(long classSectionId, long? rollNo, bool lostRollNo = false)
    {
        var values = new Dictionary<string, object?> { [nameof(classSectionId)] = classSectionId };

        if (rollNo is not null || lostRollNo)
        {
            values[nameof(rollNo)] = rollNo;
        }

        return values;
    }

    private sealed class Standing
    {
        public long Version { get; set; }

        public string Status { get; set; } = "";

        public string Admitted { get; set; } = "";

        public string? LeftOn { get; set; }

        public string? LeftReason { get; set; }
    }
}
