using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Data.Repositories;

/// <summary>What UI-10 and UI-11 show. The caller says what the user may see, and the rest is not read.</summary>
public sealed partial class StudentRepository : IStudentQueries
{
    // The latest school year the student was in.
    internal const string LatestEnrolment = """
        LEFT JOIN enrolment e ON e.id = (
            SELECT n.id FROM enrolment n JOIN academic_year m ON m.id = n.academic_year_id
            WHERE n.student_id = s.id ORDER BY m.start_date DESC LIMIT 1)
        LEFT JOIN academic_year y ON y.id = e.academic_year_id
        LEFT JOIN class_section c ON c.id = e.class_section_id
        LEFT JOIN class_level l ON l.id = c.class_level_id
        LEFT JOIN stream t ON t.id = c.stream_id
        """;

    internal const string GroupName = "l.name || ifnull(' ' || t.name, '')";

    private const string ListOrder = """
        l.sort_order IS NULL, l.sort_order, ifnull(c.stream_id, 0), c.name, c.id, e.roll_no IS NULL, e.roll_no,
            s.full_name COLLATE NOCASE, s.id
        """;

    private const string ListColumns = $"""
        SELECT s.id AS Id, s.admission_no AS AdmissionNo, s.full_name AS Name, s.name_hindi AS Hindi,
            {GroupName} || ' ' || c.name AS Class, e.roll_no AS RollNo, g.full_name AS Parent, g.phone AS Phone,
            s.status AS Status
        FROM student s {LatestEnrolment}
        LEFT JOIN guardian g ON g.student_id = s.id AND g.is_primary = 1
        """;

    // The sections where the user is the class teacher or teaches a subject.
    private const string OwnSections = """
        SELECT o.id FROM class_section o JOIN app_user u ON u.id = @teacherId JOIN academic_year w ON w.id = o.academic_year_id
        WHERE w.is_current = 1 AND (o.class_teacher_id = u.staff_id
            OR EXISTS (SELECT 1 FROM section_teacher k WHERE k.class_section_id = o.id AND k.staff_id = u.staff_id))
        """;

    private const string Seen = $"(@teacherId IS NULL OR c.id IN ({OwnSections}))";

    public Result<StudentList> List(StudentFilter filter, long? teacherId)
    {
        ArgumentNullException.ThrowIfNull(filter);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (TeacherBlocked(unit, teacherId))
            {
                return Result.Failure<StudentList>(TeacherScope.Off());
            }

            var words = StudentSearch.Words(filter.Text);
            var values = new Dictionary<string, object?>
            {
                ["teacherId"] = teacherId,
                ["classId"] = filter.ClassId,
                ["sectionId"] = filter.SectionId,
                ["status"] = filter.Status is { } status ? StatusCode(status) : null,
            };

            for (var i = 0; i < words.Count; i++)
            {
                values[$"word{i}"] = words[i];
            }

            var rows = Query<ListRow>(
                    unit,
                    $"""
                    {ListColumns}
                    WHERE {Seen} AND (@classId IS NULL OR l.id = @classId) AND (@sectionId IS NULL OR c.id = @sectionId)
                        AND (@status IS NULL OR s.status = @status)
                        {string.Concat(words.Select((_, i) => $" AND instr(s.search_text, @word{i}) > 0"))}
                    ORDER BY {ListOrder};
                    """,
                    values)
                .ToList();
            var order = new Dictionary<string, int>();
            var list = rows.Select(row =>
            {
                var name = row.Class ?? "";
                order.TryAdd(name, order.Count);
                return new StudentRow(
                    row.Id, row.AdmissionNo, row.Name, row.Hindi, name, order[name], row.RollNo, row.Parent, row.Phone,
                    StatusOf(row.Status));
            }).ToList();
            var any = list.Count > 0 || Count(
                unit, $"SELECT EXISTS (SELECT 1 FROM student s {LatestEnrolment} WHERE {Seen});", new { teacherId }) == 1;

            return Result.Success(new StudentList(list, any));
        });
    }

    /// <summary>
    /// A teacher is refused at once when the principal has switched teacher logins off, without waiting for a
    /// new login. The classes themselves are limited by <see cref="Seen"/>.
    /// </summary>
    internal static bool TeacherBlocked(UnitOfWork unit, long? teacherId) =>
        teacherId is not null && !unit.Settings.Get(Settings.TeacherLogins);

    public Result<IReadOnlyList<SectionChoice>> Sections(long? teacherId) =>
        _work.Run(work => TeacherBlocked((UnitOfWork)work, teacherId)
            ? Result.Failure<IReadOnlyList<SectionChoice>>(TeacherScope.Off())
            : Result.Success<IReadOnlyList<SectionChoice>>(Sections((UnitOfWork)work, teacherId)));

    private static List<SectionChoice> Sections(UnitOfWork unit, long? teacherId)
    {
        var subjects = Query<(long Id, long ClassId, long? StreamId, string Name)>(
                unit,
                """
                SELECT c.id, c.class_level_id, c.stream_id, s.name FROM class_subject c
                JOIN subject s ON s.id = c.subject_id JOIN academic_year y ON y.id = c.academic_year_id
                WHERE y.is_current = 1 AND c.is_optional = 1 ORDER BY c.sort_order, s.name;
                """)
            .ToLookup(row => (row.ClassId, row.StreamId), row => new SubjectChoice(row.Id, row.Name));

        return Query<(long Id, long ClassId, long? StreamId, string Class, string Group, string Name, long InUse, long Finalised)>(
                unit,
                $"""
                SELECT c.id, c.class_level_id, c.stream_id, l.name, {GroupName}, c.name, l.is_active,
                    EXISTS (SELECT 1 FROM final_result f JOIN enrolment e ON e.id = f.enrolment_id
                            WHERE e.class_section_id = c.id AND f.finalised_at IS NOT NULL)
                FROM class_section c JOIN class_level l ON l.id = c.class_level_id
                JOIN academic_year y ON y.id = c.academic_year_id LEFT JOIN stream t ON t.id = c.stream_id
                WHERE y.is_current = 1 AND {Seen}
                ORDER BY l.sort_order, ifnull(c.stream_id, 0), c.name;
                """,
                new { teacherId })
            .Select(row => new SectionChoice(
                row.Id, row.ClassId, row.StreamId, row.Class, row.Group, row.Name, row.InUse == 1,
                subjects[(row.ClassId, row.StreamId)].ToList(), row.Finalised == 1))
            .ToList();
    }

    public Result<StudentProfile> Profile(long studentId, ProfileScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (TeacherBlocked(unit, scope.TeacherId))
            {
                return Result.Failure<StudentProfile>(TeacherScope.Off());
            }

            // Said in the same words whether the student is in another class or does not exist.
            if (ReadStudent(unit, studentId) is not { } saved || Count(
                unit,
                $"SELECT count(*) FROM student s {LatestEnrolment} WHERE s.id = @studentId AND {Seen};",
                new { studentId, teacherId = scope.TeacherId }) == 0)
            {
                return Refuse<StudentProfile>(NotFound);
            }

            var place = Query<PlaceRow>(
                    unit,
                    $"""
                    SELECT s.status AS Status, s.left_on AS GoneOn, s.left_reason AS Reason, e.id AS Enrolment,
                        c.id AS SectionId, c.class_level_id AS ClassId, c.stream_id AS StreamId,
                        {GroupName} || ' ' || c.name AS Class, y.label AS Year, y.is_current AS IsCurrent,
                        e.roll_no AS RollNo, e.joined_on AS JoinedOn, e.left_on AS LeftOn
                    FROM student s {LatestEnrolment} WHERE s.id = @studentId;
                    """,
                    new { studentId })
                .Single();
            var subjects = Query<(long Id, string Name)>(
                    unit,
                    """
                    SELECT c.id, s.name FROM student_subject t JOIN class_subject c ON c.id = t.class_subject_id
                    JOIN subject s ON s.id = c.subject_id
                    WHERE t.enrolment_id = @Enrolment ORDER BY c.sort_order, s.name;
                    """,
                    new { place.Enrolment })
                .Select(row => new SubjectChoice(row.Id, row.Name))
                .ToList();

            return Result.Success(new StudentProfile(
                studentId, saved.AdmissionNo, saved.RowVersion, saved.Student, saved.Parents, StatusOf(place.Status),
                DayOrNull(place.GoneOn), place.Reason,
                place.Enrolment is null
                    ? null
                    : new StudentPlace(
                        place.SectionId!.Value, place.ClassId!.Value, place.StreamId, place.Class!, place.Year!,
                        place.IsCurrent == 1, place.RollNo, Day(place.JoinedOn!), DayOrNull(place.LeftOn)),
                subjects)
            {
                House = HouseName(unit, saved.Student.HouseId),
                Siblings = scope.Siblings
                    ? Summaries(
                        unit,
                        "WHERE s.id <> @studentId AND s.family_id = (SELECT family_id FROM student WHERE id = @studentId)",
                        new { studentId })
                    : null,
                Photo = scope.Files && saved.PhotoId is { } photo
                    ? Query<ContentRow>(
                        unit, "SELECT content AS Content FROM attachment WHERE id = @photo;", new { photo }).Single().Content
                    : null,
                Documents = scope.Files ? DocumentsOf(unit, studentId) : null,
                Money = scope.Money ? MoneyOf(unit, studentId) : null,
                History = scope.History ? HistoryOf(unit, studentId, scope.Money) : null,
                Results = scope.Results ? ResultsOf(unit, studentId) : null,
            });
        });
    }

    public Result<DocumentContent> Document(long studentId, long documentId) => _work.Run(work =>
    {
        var found = Query<ContentRow>(
                (UnitOfWork)work,
                """
                SELECT a.file_name AS FileName, a.content AS Content FROM student_document d
                JOIN attachment a ON a.id = d.attachment_id WHERE d.id = @documentId AND d.student_id = @studentId;
                """,
                new { documentId, studentId })
            .ToList();

        return found is [var file]
            ? Result.Success(new DocumentContent(file.FileName, file.Content))
            : Refuse<DocumentContent>("This document was not found.");
    });

    private static List<StudentDocument> DocumentsOf(UnitOfWork unit, long studentId) =>
        Query<(long Id, string Title, string FileName, string Mime, string At)>(
                unit,
                """
                SELECT d.id, d.title, a.file_name, a.mime_type, d.created_at FROM student_document d
                JOIN attachment a ON a.id = d.attachment_id WHERE d.student_id = @studentId ORDER BY d.id;
                """,
                new { studentId })
            .Select(row => new StudentDocument(
                row.Id, row.Title, row.FileName, row.Mime.StartsWith("image/", StringComparison.Ordinal), Moment(row.At)))
            .ToList();

    private StudentMoney MoneyOf(UnitOfWork unit, long studentId)
    {
        var fees = Query<FeeRow>(
                unit,
                $"""
                SELECT c.id AS Id, h.name AS Type, c.period_label AS Period, c.due_date AS DueOn, c.net_paise AS Net,
                    c.sibling_discount_paise + c.adjusted_paise AS Discount, ifnull(b.paid_paise, 0) AS Paid,
                    c.cancel_reason AS Reason,
                    c.source IN ('PLAN', 'TRANSPORT') AND ifnull(y.is_current, 0) = 1 AND NOT {ChargeRepository.PaidTowards} AS Ends,
                    d.due_date AS PlannedOn, c.source = 'LATE_FINE' AS Fine
                FROM charge c JOIN fee_head h ON h.id = c.fee_head_id LEFT JOIN fee_plan_due d ON d.id = c.fee_plan_due_id
                LEFT JOIN v_charge_balance b ON b.charge_id = c.id
                LEFT JOIN enrolment e ON e.id = c.enrolment_id LEFT JOIN academic_year y ON y.id = e.academic_year_id
                WHERE c.student_id = @studentId ORDER BY c.due_date, h.priority, c.id;
                """,
                new { studentId })
            .Select(row => new StudentFeeLine(
                row.Id, row.Type, row.Period, Day(row.DueOn), new Money(row.Net), new Money(row.Discount), new Money(row.Paid),
                row.Reason, row.Ends == 1, DayOrNull(row.PlannedOn)) { IsLateFine = row.Fine == 1 })
            .ToList();
        AddFines(unit, studentId, fees);
        var receipts = Query<ReceiptRow>(
                unit,
                """
                SELECT r.receipt_no AS Number, r.receipt_date AS Date, r.total_paise AS Total, r.mode AS Mode, r.status AS Status,
                    r.cheque_status AS Cheque, r.status_reason AS Reason,
                    (SELECT ifnull(sum(f.total_paise), 0) FROM refund f WHERE f.receipt_id = r.id) AS Refunded
                FROM receipt r WHERE r.student_id = @studentId ORDER BY r.receipt_date DESC, r.id DESC;
                """,
                new { studentId })
            .Select(row => new StudentReceipt(
                row.Number, Day(row.Date), new Money(row.Total), row.Mode == "UPI" ? "UPI" : Word(row.Mode),
                Word(row is { Status: "VALID", Cheque: "PENDING" } ? "PENDING" : row.Status), row.Reason, new Money(row.Refunded)))
            .ToList();
        var discounts = Query<DiscountRow>(
                unit,
                """
                SELECT a.created_at AS At, h.name || ', ' || c.period_label AS Fee, a.amount_paise AS Amount, a.kind AS Kind,
                    a.reason AS Reason, u.display_name AS Who, a.reversed_at AS Reversed
                FROM charge c JOIN charge_adjustment a ON a.charge_id = c.id JOIN fee_head h ON h.id = c.fee_head_id
                JOIN app_user u ON u.id = a.approved_by
                WHERE c.student_id = @studentId ORDER BY a.id DESC;
                """,
                new { studentId })
            .Select(row => new StudentDiscount(
                Moment(row.At), row.Fee, new Money(row.Amount), row.Kind == "FINE_REMOVED", row.Reason, row.Who,
                row.Reversed is not null))
            .ToList();
        var enrolment = CurrentEnrolment(unit, studentId);
        var optOuts = Query<(long Id, string Name, string Reason, string At, string Who)>(
                unit,
                """
                SELECT h.id, h.name, o.reason, o.created_at, u.display_name FROM fee_opt_out o
                JOIN fee_head h ON h.id = o.fee_head_id JOIN app_user u ON u.id = o.created_by
                WHERE o.enrolment_id = @Id ORDER BY h.priority;
                """,
                new { enrolment?.Id })
            .Select(row => new StudentOptOut(row.Id, row.Name, row.Reason, Moment(row.At), row.Who))
            .ToList();
        var choices = Query<(long Id, string Name)>(
                unit,
                """
                SELECT h.id, h.name FROM fee_plan p JOIN fee_head h ON h.id = p.fee_head_id
                WHERE p.academic_year_id = @YearId AND p.class_level_id = @ClassId AND p.stream_id IS @StreamId
                    AND (p.applies_to = 'ALL' OR @IsNew) AND h.is_active = 1 AND h.kind IN ('REGULAR', 'TRANSPORT')
                    AND h.id NOT IN (SELECT fee_head_id FROM fee_opt_out WHERE enrolment_id = @Id)
                ORDER BY h.priority;
                """,
                new { enrolment?.YearId, enrolment?.ClassId, enrolment?.StreamId, IsNew = enrolment?.IsNew ?? false, enrolment?.Id })
            .Select(row => new FeeChoice(row.Id, row.Name))
            .ToList();

        var previous = Query<(long Gross, long Paid)>(
                unit,
                $"""
                SELECT c.gross_paise, {ChargeRepository.PaidTowards} FROM charge c
                WHERE c.student_id = @studentId AND c.source = 'PREVIOUS_DUES' AND c.cancelled_at IS NULL;
                """,
                new { studentId })
            .Select(row => new PreviousDues(new Money(row.Gross), row.Paid == 1))
            .SingleOrDefault() ?? new PreviousDues(Money.Zero, false);

        return new StudentMoney(fees, receipts, discounts, optOuts, choices) { Previous = previous };
    }

    // A late fine grows each day and is saved only with a receipt (RULE-25). So the saved ones get their amount
    // of today, and the others a line of their own.
    private void AddFines(UnitOfWork unit, long studentId, List<StudentFeeLine> fees)
    {
        var saved = Query<(long Id, string DueOn)>(
                unit,
                """
                SELECT id, due_date FROM charge
                WHERE student_id = @studentId AND source = 'LATE_FINE' AND cancelled_at IS NULL;
                """,
                new { studentId })
            .ToDictionary(row => Day(row.DueOn), row => row.Id);

        var tomorrow = LateFineRepository.WorkOut(unit, studentId, clock.Today.AddDays(1))
            .ToDictionary(fine => fine.DueOn, fine => fine.Owed);

        foreach (var fine in LateFineRepository.WorkOut(unit, studentId, clock.Today))
        {
            var grows = tomorrow.GetValueOrDefault(fine.DueOn) > fine.Owed;

            if (saved.TryGetValue(fine.DueOn, out var id))
            {
                var at = fees.FindIndex(fee => fee.Id == id);
                fees[at] = fees[at] with { Net = fine.Owed + fees[at].Paid, GrowsTomorrow = grows };
            }
            else
            {
                fees.Insert(
                    fees.FindLastIndex(fee => fee.DueOn <= fine.DueOn) + 1,
                    new StudentFeeLine(
                        0, LateFineName(unit), $"Due {IndianFormat.Date(fine.DueOn)}", fine.DueOn, fine.Amount, Money.Zero,
                        Money.Zero, null, EndsWithLeaving: false) { IsLateFine = true, GrowsTomorrow = grows });
            }
        }
    }

    private static string LateFineName(UnitOfWork unit) =>
        Query<string>(unit, "SELECT name FROM fee_head WHERE kind = 'LATE_FINE';").Single();

    // Fee rows tell what a student owes, so they are read only for those who may see fees.
    private static List<StudentHistoryLine> HistoryOf(UnitOfWork unit, long studentId, bool withMoney)
    {
        var sections = Query<(long Id, string Name)>(
                unit,
                $"""
                SELECT c.id, {GroupName} || ' ' || c.name FROM class_section c JOIN class_level l ON l.id = c.class_level_id
                LEFT JOIN stream t ON t.id = c.stream_id;
                """)
            .ToDictionary(row => row.Id, row => row.Name);
        var types = Query<(long Id, string Name)>(unit, "SELECT id, name FROM fee_head;")
            .ToDictionary(row => row.Id, row => row.Name);

        return Query<AuditRow>(
                unit,
                $"""
                SELECT at AS At, user_name AS Who, action AS Action, entity AS Entity, reason AS Reason, old_json AS Old,
                    new_json AS New
                FROM audit_log
                WHERE (entity = 'student' AND entity_id = @studentId)
                    OR (entity = 'guardian' AND entity_id IN (SELECT id FROM guardian WHERE student_id = @studentId))
                    OR (entity IN ('enrolment', 'student_subject')
                        AND entity_id IN (SELECT id FROM enrolment WHERE student_id = @studentId))
                    OR (entity = 'student_document'
                        AND entity_id IN (SELECT id FROM student_document WHERE student_id = @studentId))
                    {(withMoney ? MoneyHistory : "")}
                ORDER BY id DESC;
                """,
                new { studentId })
            .Select(row => new StudentHistoryLine(
                Moment(row.At), row.Who, StudentHistoryText.What(row.Action, row.Entity, row.New), row.Reason,
                StudentHistoryText.Details(
                    row.Old, row.New,
                    (name, id) => (name == "classSectionId" ? sections : name == "feeTypeId" ? types : []).GetValueOrDefault(id))))
            .ToList();
    }

    private const string MoneyHistory = """
        OR (entity = 'fee_opt_out' AND entity_id IN (SELECT id FROM enrolment WHERE student_id = @studentId))
        OR (entity = 'concession' AND entity_id IN (SELECT g.id FROM concession g
            JOIN enrolment e ON e.id = g.enrolment_id WHERE e.student_id = @studentId))
        OR (entity = 'charge' AND (entity_id IN (SELECT id FROM charge WHERE student_id = @studentId)
            OR json_extract(ifnull(new_json, old_json), '$.studentId') = @studentId))
        """;

    private static string StatusCode(StudentStatus status) => status switch
    {
        StudentStatus.Active => "ACTIVE",
        StudentStatus.Left => "LEFT",
        _ => "PASSED_OUT",
    };

    private static StudentStatus StatusOf(string code) => code switch
    {
        "ACTIVE" => StudentStatus.Active,
        "LEFT" => StudentStatus.Left,
        _ => StudentStatus.PassedOut,
    };

    private static DateOnly? DayOrNull(string? text) => text is null ? null : Day(text);

    private static DateTimeOffset Moment(string text) =>
        DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    // CASH is shown as Cash.
    private static string Word(string code) => code[0] + code[1..].ToLowerInvariant();

    private sealed class ListRow
    {
        public long Id { get; set; }

        public string AdmissionNo { get; set; } = "";

        public string Name { get; set; } = "";

        public string? Hindi { get; set; }

        public string? Class { get; set; }

        public long? RollNo { get; set; }

        public string? Parent { get; set; }

        public string? Phone { get; set; }

        public string Status { get; set; } = "";
    }

    private sealed class PlaceRow
    {
        public string Status { get; set; } = "";

        public string? GoneOn { get; set; }

        public string? Reason { get; set; }

        public long? Enrolment { get; set; }

        public long? SectionId { get; set; }

        public long? ClassId { get; set; }

        public long? StreamId { get; set; }

        public string? Class { get; set; }

        public string? Year { get; set; }

        public long? IsCurrent { get; set; }

        public long? RollNo { get; set; }

        public string? JoinedOn { get; set; }

        public string? LeftOn { get; set; }
    }

    private sealed class ContentRow
    {
        public string FileName { get; set; } = "";

        public byte[] Content { get; set; } = [];
    }

    private sealed class FeeRow
    {
        public long Id { get; set; }

        public string Type { get; set; } = "";

        public string Period { get; set; } = "";

        public string DueOn { get; set; } = "";

        public long Net { get; set; }

        public long Discount { get; set; }

        public long Paid { get; set; }

        public string? Reason { get; set; }

        public long Ends { get; set; }

        public long Fine { get; set; }

        public string? PlannedOn { get; set; }
    }

    private sealed class ReceiptRow
    {
        public string Number { get; set; } = "";

        public string Date { get; set; } = "";

        public long Total { get; set; }

        public string Mode { get; set; } = "";

        public string Status { get; set; } = "";

        public string? Cheque { get; set; }

        public string? Reason { get; set; }

        public long Refunded { get; set; }
    }

    private sealed class DiscountRow
    {
        public string At { get; set; } = "";

        public string Fee { get; set; } = "";

        public long Amount { get; set; }

        public string Kind { get; set; } = "";

        public string Reason { get; set; } = "";

        public string Who { get; set; } = "";

        public string? Reversed { get; set; }
    }

    private sealed class AuditRow
    {
        public string At { get; set; } = "";

        public string Who { get; set; } = "";

        public string Action { get; set; } = "";

        public string Entity { get; set; } = "";

        public string? Reason { get; set; }

        public string? Old { get; set; }

        public string? New { get; set; }
    }
}
