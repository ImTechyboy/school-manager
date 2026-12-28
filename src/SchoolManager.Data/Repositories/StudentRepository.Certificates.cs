using System.Globalization;
using SchoolManager.Application.Certificates;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>
/// Transfer, bonafide and character certificates (RULE-14, RULE-37, TBL-61). They live here because a
/// Transfer Certificate marks the student as left in the same save.
/// </summary>
public sealed partial class StudentRepository : ICertificateStore
{
    private static readonly string[] Prefixes = ["TC", "BON", "CHR"];

    public Result<CertificateStudent> ReadStudent(long studentId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Query<(long Version, string Name, string AdmissionNo, string Status, string? LeftOn)>(
                    unit,
                    "SELECT row_version, full_name, admission_no, status, left_on FROM student WHERE id = @studentId;",
                    new { studentId }).ToList() is not [var row])
            {
                return Refuse<CertificateStudent>(CertificateRules.NotFound);
            }

            return Result.Success(new CertificateStudent(
                studentId, row.Version, row.Name, row.AdmissionNo, row.Status == "ACTIVE",
                OwedByToday(unit, studentId, Date(clock.Today)), LiveTransfer(unit, studentId)));
        });
    }

    public Result<SavedCertificate> Issue(IssueCertificate request, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var saved = IssueIn(unit, request, user);

            if (saved.IsSuccess)
            {
                work.Commit();
            }

            return saved;
        });
    }

    private Result<SavedCertificate> IssueIn(UnitOfWork unit, IssueCertificate request, CurrentUser user)
    {
        if (Query<Standing>(
                unit,
                """
                SELECT row_version AS Version, status AS Status, admission_date AS Admitted, left_on AS LeftOn,
                    left_reason AS LeftReason
                FROM student WHERE id = @StudentId;
                """,
                new { request.StudentId }).ToList() is not [var student])
        {
            return Refuse<SavedCertificate>(CertificateRules.NotFound);
        }

        var isTransfer = request.Kind == CertificateKind.Transfer;
        var active = student.Status == "ACTIVE";

        if (student.Version != request.RowVersion)
        {
            return Refuse<SavedCertificate>(ConcurrentChange.Message);
        }

        if (request.Kind == CertificateKind.Bonafide && !active)
        {
            return Refuse<SavedCertificate>(CertificateRules.NeedsActive);
        }

        if (isTransfer && LiveTransfer(unit, request.StudentId) is { } live)
        {
            return Refuse<SavedCertificate>(CertificateRules.HasLiveTransfer(live));
        }

        // A student who has left already has a day. The Transfer Certificate keeps it.
        var leftOn = isTransfer ? (active ? request.LeftOn!.Value : Day(student.LeftOn!)) : (DateOnly?)null;
        var name = Query<string>(unit, "SELECT full_name FROM student WHERE id = @StudentId;", new { request.StudentId }).Single();

        // The student is marked as left first, and the dues are counted after that: what is still unpaid and not
        // cancelled, whatever its date (DEC-68). A refusal commits nothing, so the student stays and no number is used.
        if (isTransfer && active)
        {
            var left = MoveIn(
                unit, request.StudentId, request.RowVersion, user,
                (inside, standing, now) => Depart(
                    inside, user, standing, new Leaving(request.StudentId, request.RowVersion, leftOn, request.Reason), now));

            if (!left.IsSuccess)
            {
                return Result.Failure<SavedCertificate>(left.Error!);
            }
        }

        var dues = isTransfer ? Owed(unit, request.StudentId) : 0;

        if (isTransfer && CertificateRules.DuesRefusal(user, name, dues, request.DuesReason) is { } refusal)
        {
            return Refuse<SavedCertificate>(refusal);
        }

        if (ReceiptRepository.School(unit) is not { } school)
        {
            return Refuse<SavedCertificate>("Finish the school's setup first.");
        }

        var number = unit.Numbers.Next(Series(request.Kind), "ALL");
        var written = $"{Prefixes[(int)request.Kind]}/{number.Number.ToString($"D{number.MinDigits}", CultureInfo.InvariantCulture)}";
        var print = new CertificateSnapshot(
            written, request.Kind, clock.Today, school, Person(unit, request.StudentId), leftOn, request.Reason,
            request.Conduct, unit.Settings.Get(Settings.ReceiptHindi), dues, active, unit.Settings.Get(Settings.CertificateDesign));

        // On a letterhead the picture and the two spaces are saved with the certificate (RULE-14). If the details do not
        // fit in the space left, nothing is saved: the student stays and no number is used.
        if (print.Design == CertificateDesign.Letterhead)
        {
            if (unit.Settings.Get(Settings.LetterheadId) is not { } pictureId
                || Query<string>(unit, "SELECT sha256 FROM attachment WHERE id = @pictureId;", new { pictureId }).FirstOrDefault() is not { } sha)
            {
                return Refuse<SavedCertificate>(LetterheadRules.NoPicture);
            }

            print = print with
            {
                Letterhead = new LetterheadInfo(
                    pictureId, sha, unit.Settings.Get(Settings.LetterheadTopMm), unit.Settings.Get(Settings.LetterheadBottomMm)),
            };

            if (request.Fits is { } fits && !fits(print))
            {
                return Refuse<SavedCertificate>(LetterheadRules.DoesNotFit);
            }
        }

        var allowed = dues > 0;
        var id = Query<long>(
            unit,
            """
            INSERT INTO certificate (kind, certificate_no, student_id, issued_on, dues_paise, dues_allowed_by, dues_reason,
                print_snapshot_json, created_at, created_by)
            VALUES (@kind, @written, @StudentId, @on, @dues, @allowedBy, @DuesReason, @print, @now, @user)
            RETURNING id;
            """,
            new
            {
                kind = Series(request.Kind),
                written,
                request.StudentId,
                on = Date(clock.Today),
                dues,
                allowedBy = allowed ? user.Id : (long?)null,
                DuesReason = allowed ? request.DuesReason : null,
                print = print.Write(),
                now = Now(),
                user = user.Id,
            }).Single();
        unit.History.Add(user, new HistoryEntry(
            "ADD",
            "certificate",
            id,
            allowed ? request.DuesReason : null,
            NewValues: new { studentId = request.StudentId, kind = Series(request.Kind), certificateNo = written, duesPaise = dues }));

        return Result.Success(new SavedCertificate(id, print));
    }

    public Result<byte[]?> Logo(long logoId) => _work.Run(work => Result.Success(
        Query<byte[]?>((UnitOfWork)work, "SELECT content FROM attachment WHERE id = @logoId;", new { logoId }).SingleOrDefault()));

    public Result<IReadOnlyList<IssuedCertificate>> List(long? studentId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            IReadOnlyList<IssuedCertificate> rows =
            [
                .. Query<(long Id, long StudentId, string Print, long Dues, string? CancelReason, string? CancelledAt)>(
                        unit,
                        """
                        SELECT id, student_id, print_snapshot_json, dues_paise, cancel_reason, cancelled_at FROM certificate
                        WHERE @studentId IS NULL OR student_id = @studentId ORDER BY id DESC;
                        """,
                        new { studentId })
                    .Select(row => new IssuedCertificate(
                        row.Id, row.StudentId, CertificateSnapshot.Read(row.Print), row.Dues, row.CancelReason,
                        row.CancelledAt is not null)),
            ];

            return Result.Success(rows);
        });
    }

    public Result Cancel(long certificateId, string reason, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Query<(string Kind, string Number, string? CancelledAt)>(
                    unit,
                    "SELECT kind, certificate_no, cancelled_at FROM certificate WHERE id = @certificateId;",
                    new { certificateId }).ToList() is not [var row])
            {
                return Refuse<bool>(CertificateRules.CertificateNotFound);
            }

            if (row.CancelledAt is not null)
            {
                return Refuse<bool>(CertificateRules.AlreadyCancelled);
            }

            Execute(
                unit,
                "UPDATE certificate SET cancelled_at = @now, cancelled_by = @user, cancel_reason = @reason WHERE id = @certificateId;",
                new { now = Now(), user = user.Id, reason, certificateId });
            unit.History.Add(user, new HistoryEntry(
                "CANCEL", "certificate", certificateId, reason, NewValues: new { kind = row.Kind, certificateNo = row.Number }));
            work.Commit();
            return Result.Success(true);
        });
    }

    // Fees that are not paid yet and not cancelled, of any date.
    private static long Owed(UnitOfWork unit, long studentId) => Query<long>(
        unit,
        "SELECT ifnull(sum(net_paise - paid_paise), 0) FROM v_charge_balance WHERE student_id = @studentId;",
        new { studentId }).Single();

    // What the form tells before the save: fees due up to today. The save counts again after the leaving step.
    private static long OwedByToday(UnitOfWork unit, long studentId, string today) => Query<long>(
        unit,
        "SELECT ifnull(sum(net_paise - paid_paise), 0) FROM v_charge_balance WHERE student_id = @studentId AND due_date <= @today;",
        new { studentId, today }).Single();

    private static string? LiveTransfer(UnitOfWork unit, long studentId) => Query<string>(
        unit,
        "SELECT certificate_no FROM certificate WHERE student_id = @studentId AND kind = 'TC' AND cancelled_at IS NULL;",
        new { studentId }).FirstOrDefault();

    private static string Series(CertificateKind kind) => kind switch
    {
        CertificateKind.Transfer => "TC",
        CertificateKind.Bonafide => "BONAFIDE",
        _ => "CHARACTER",
    };

    /// <summary>With the latest class the student was in.</summary>
    private static CertificatePerson Person(UnitOfWork unit, long studentId) =>
        Query<(string Name, string? Hindi, string AdmissionNo, string? Class, string? Parent, string Born, string Admitted, string Address,
            string? Father, string? Mother)>(
                unit,
                """
                SELECT s.full_name, s.name_hindi, s.admission_no, l.name || ifnull(' ' || t.name, '') || ' ' || c.name,
                    (SELECT full_name FROM guardian WHERE student_id = s.id AND is_primary = 1),
                    s.date_of_birth, s.admission_date, s.address,
                    (SELECT full_name FROM guardian WHERE student_id = s.id AND relation = 'FATHER' ORDER BY is_primary DESC, id LIMIT 1),
                    (SELECT full_name FROM guardian WHERE student_id = s.id AND relation = 'MOTHER' ORDER BY is_primary DESC, id LIMIT 1)
                FROM student s
                LEFT JOIN enrolment e ON e.id = (
                    SELECT n.id FROM enrolment n JOIN academic_year y ON y.id = n.academic_year_id
                    WHERE n.student_id = s.id ORDER BY y.start_date DESC LIMIT 1)
                LEFT JOIN class_section c ON c.id = e.class_section_id
                LEFT JOIN class_level l ON l.id = c.class_level_id
                LEFT JOIN stream t ON t.id = c.stream_id
                WHERE s.id = @studentId;
                """,
                new { studentId })
            .Select(row => new CertificatePerson(
                row.Name, row.Hindi, row.AdmissionNo, row.Class, row.Parent, Day(row.Born), Day(row.Admitted), row.Address,
                row.Father, row.Mother))
            .Single();
}
