using System.Globalization;
using System.Security.Cryptography;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;

namespace SchoolManager.Data.Repositories;

/// <summary>
/// Students, parents, families and enrolments (TBL-07 and TBL-19 to TBL-24). A student is never
/// deleted, and neither is a parent or a file.
/// </summary>
public sealed partial class StudentRepository(DbConnectionFactory connections, IClock clock) : IStudentStore
{
    private const string NoYear = "The school year is not set up yet.";
    private const string SameSrn = "Another student already has this SRN or APAAR ID.";
    private const string AfterYear = ImportCheck.AfterYear;

    // The class shown is the latest one the student was in.
    private const string Summary = """
        SELECT s.id, s.admission_no, s.full_name, s.date_of_birth,
            (SELECT l.name || ' ' || c.name FROM enrolment e
             JOIN class_section c ON c.id = e.class_section_id
             JOIN class_level l ON l.id = c.class_level_id
             JOIN academic_year y ON y.id = e.academic_year_id
             WHERE e.student_id = s.id ORDER BY y.start_date DESC LIMIT 1)
        FROM student s
        """;

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<AdmitOutcome> Admit(Admission admission, bool continueAnyway, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(admission);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var admitted = Admit((UnitOfWork)work, admission, continueAnyway, user);

            if (admitted is { IsSuccess: true, Value.StudentId: not null })
            {
                work.Commit();
            }

            return admitted;
        });
    }

    // Fees are made only for the current school year, so in a later year it decides the month (DEC-108).
    private static (DateOnly? Month, bool IsYear) FeesFrom(UnitOfWork unit)
    {
        if (unit.Settings.Get(Settings.FeesStartDate) is not { } start)
        {
            return (null, false);
        }

        var year = Day(Query<string>(unit, "SELECT start_date FROM academic_year WHERE is_current = 1;").Single());
        var first = new DateOnly(year.Year, year.Month, 1);
        return first > start ? (first, true) : (start, false);
    }

    public Result<AdmissionPreview> Preview(AdmissionPlan plan, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(user);

        // A student is really admitted, by the same code as when saving, and never committed. So what is
        // shown before saving is exactly what is saved.
        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var without = Query<string>(
                    unit,
                    """
                    SELECT l.name FROM class_level l WHERE l.is_active = 1 AND NOT EXISTS (
                        SELECT 1 FROM class_section s JOIN academic_year y ON y.id = s.academic_year_id
                        WHERE s.class_level_id = l.id AND y.is_current = 1)
                    ORDER BY l.sort_order;
                    """)
                .ToList();

            var day = plan.AdmissionDate ?? clock.Today;
            if (plan.ClassSectionId is not { } section)
            {
                return Result.Success(new AdmissionPreview(NextAdmissionNo(unit), [], false, without));
            }

            var admitted = Admit(
                unit,
                new Admission(
                    new StudentDetails("New student", null, plan.DateOfBirth ?? day, Gender.Other, day, Address: ""),
                    [new ParentDetails(ParentRelation.Guardian, "Parent", null, IsMain: true)], section, SiblingIds: plan.SiblingIds),
                continueAnyway: true,
                user);

            if (!admitted.IsSuccess)
            {
                return Result.Failure<AdmissionPreview>(admitted.Error!);
            }

            var fees = Query<(string Type, string Period, string DueOn, long Net, long Sibling)>(
                    unit,
                    """
                    SELECT h.name, c.period_label, c.due_date, c.net_paise, c.sibling_discount_paise
                    FROM charge c JOIN fee_head h ON h.id = c.fee_head_id
                    WHERE c.student_id = @id AND c.cancelled_at IS NULL ORDER BY c.due_date, h.priority, c.id;
                    """,
                    new { id = admitted.Value.StudentId })
                .Select(row => new PlannedCharge(
                    row.Type, row.Period, Day(row.DueOn), new Money(row.Net), new Money(row.Sibling)))
                .ToList();
            var hasPlan = Count(
                unit,
                """
                SELECT count(*) FROM fee_plan p JOIN class_section s ON s.class_level_id = p.class_level_id
                    AND s.stream_id IS p.stream_id AND s.academic_year_id = p.academic_year_id
                WHERE s.id = @section;
                """,
                new { section }) > 0;

            var (from, isYear) = FeesFrom(unit);
            return Result.Success(new AdmissionPreview(admitted.Value.AdmissionNo!, fees, hasPlan, without)
            {
                FeesStartLater = day < from ? from : null,
                FeesStartIsYear = isYear && day < from,
            });
        });
    }

    private Result<AdmitOutcome> Admit(UnitOfWork unit, Admission admission, bool continueAnyway, CurrentUser user)
    {
        var now = Now();
        var student = admission.Student;

        if (SrnTaken(unit, student.SrnApaarId, null))
        {
            return Refuse<AdmitOutcome>(SameSrn);
        }

        if (!HouseAllowed(unit, student.HouseId, null))
        {
            return Refuse<AdmitOutcome>(StudentMessages.NoHouse);
        }

        if (!continueAnyway)
        {
            var found = Duplicates(unit, new DuplicateSearch(
                student.FullName, student.NameHindi, student.DateOfBirth,
                admission.Parents.Select(parent => parent.Phone).ToList(), student.SrnApaarId));

            if (found.Count > 0)
            {
                return Result.Success(new AdmitOutcome(null, null, found));
            }
        }

        if (CurrentYear(unit) is not { } year)
        {
            return Refuse<AdmitOutcome>(NoYear);
        }

        var section = Query<(long Id, long ClassId, long? StreamId)>(
                unit,
                """
                SELECT s.id, s.class_level_id, s.stream_id FROM class_section s
                JOIN class_level l ON l.id = s.class_level_id
                WHERE s.id = @id AND s.academic_year_id = @year AND l.is_active = 1;
                """,
                new { id = admission.ClassSectionId, year = year.Id })
            .ToList();

        if (section.Count == 0)
        {
            return Refuse<AdmitOutcome>("Choose a class and section.");
        }

        var subjects = (admission.OptionalSubjectIds ?? []).Distinct().ToList();

        // A new student must not join a section whose results are finalised (BUG-447).
        if (Query<long>(
            unit,
            "SELECT count(*) FROM final_result f JOIN enrolment e ON e.id = f.enrolment_id WHERE e.class_section_id = @Id AND f.finalised_at IS NOT NULL;",
            new { section[0].Id }).Single() > 0)
        {
            return Refuse<AdmitOutcome>(ChangeSectionAction.NewSectionFinalised);
        }

        if (!AreOptional(unit, subjects, year.Id, section[0].ClassId, section[0].StreamId))
        {
            return Refuse<AdmitOutcome>("Choose optional subjects of this class.");
        }

        if (student.AdmissionDate!.Value > year.End)
        {
            return Refuse<AdmitOutcome>(AfterYear);
        }

        var admissionNo = NextAdmissionNo(unit);
        var (id, enrolment) = AddStudent(unit, user, admission, admissionNo, year, section[0].Id, subjects, now);

        foreach (var subject in subjects)
        {
            AddSubject(unit, user, enrolment, subject, now);
        }

        if (Link(unit, user, id, admission.SiblingIds, now, out _) is { } refused)
        {
            return Refuse<AdmitOutcome>(refused);
        }

        foreach (var document in admission.Documents ?? [])
        {
            AddDocument(unit, user, id, document, now);
        }

        // A bus stop from the joining day, or from the first of this month if that is earlier. The fees below follow it (RULE-24).
        if (admission.BusStopId is { } busStop)
        {
            var first = new DateOnly(clock.Today.Year, clock.Today.Month, 1);
            var assigned = TransportStore.AssignIn(
                unit, clock, user, id, busStop, student.AdmissionDate!.Value < first ? first : student.AdmissionDate.Value, fees: false);

            if (!assigned.IsSuccess)
            {
                return Refuse<AdmitOutcome>(assigned.Error!.Message);
            }
        }

        // The student and the fees are saved together, or not at all (RULE-24).
        var fees = ChargeRepository.Fit(unit, clock, user, id);

        if (!fees.IsSuccess)
        {
            return Result.Failure<AdmitOutcome>(fees.Error!);
        }

        return Result.Success(new AdmitOutcome(id, admissionNo, []));
    }

    // The student, the photo, the parents and this year's class, with the history. Not yet the fees.
    private static (long Id, long Enrolment) AddStudent(
        UnitOfWork unit, CurrentUser user, Admission admission, string admissionNo,
        (long Id, DateOnly Start, DateOnly End) year, long section, IReadOnlyList<long> subjects, string now)
    {
        var card = IdCardAddress.Resolve(
            admission.Student.Address, admission.Student.IdCardAddress, admission.Student.IdCardAddressByHand,
            admission.Student.IdCardAddressCheck);
        var student = admission.Student with
        {
            IdCardAddress = card.Text,
            IdCardAddressByHand = card.ByHand,
            IdCardAddressCheck = card.Check,
        };
        long? photoId = admission.Photo is { } photo ? Attach(unit, user, "PHOTO", "photo.jpg", photo, now) : null;
        var phones = admission.Parents.Select(parent => parent.Phone);
        var id = Insert(
            unit,
            """
            INSERT INTO student (admission_no, full_name, name_hindi, search_text, date_of_birth, gender,
                category, blood_group, srn_apaar_id, address, previous_school, photo_id, admission_date,
                house_id, id_card_address, id_card_address_by_hand, id_card_address_check, created_at, created_by)
            VALUES (@admissionNo, @FullName, @NameHindi, @search, @birth, @gender, @Category, @BloodGroup,
                @SrnApaarId, @Address, @PreviousSchool, @photoId, @admitted,
                @HouseId, @cardText, @cardByHand, @cardCheck, @now, @user)
            RETURNING id;
            """,
            new
            {
                admissionNo,
                student.FullName,
                student.NameHindi,
                search = SearchText(student.FullName, student.NameHindi, admissionNo, phones),
                birth = Date(student.DateOfBirth!.Value),
                gender = Code(student.Gender!.Value),
                student.Category,
                student.BloodGroup,
                student.SrnApaarId,
                student.Address,
                student.PreviousSchool,
                photoId,
                admitted = Date(student.AdmissionDate!.Value),
                student.HouseId,
                cardText = card.Text,
                cardByHand = card.ByHand ? 1 : 0,
                cardCheck = card.Check ? 1 : 0,
                now,
                user = user.Id,
            });
        var values = Values(student);
        values["house"] = HouseName(unit, student.HouseId);
        values["admissionNo"] = admissionNo;
        values["photoId"] = photoId;
        unit.History.Add(user, new HistoryEntry("ADD", "student", id, NewValues: values));

        foreach (var parent in admission.Parents)
        {
            AddParent(unit, user, id, parent, now);
        }

        // A student admitted in an earlier year joined this year's class on its first day.
        var joined = student.AdmissionDate!.Value < year.Start ? year.Start : student.AdmissionDate.Value;
        var isNew = student.AdmissionDate.Value >= year.Start;
        var enrolment = Insert(
            unit,
            """
            INSERT INTO enrolment (student_id, academic_year_id, class_section_id, joined_on,
                is_new_admission, created_at, created_by)
            VALUES (@id, @year, @section, @joined, @isNew, @now, @user) RETURNING id;
            """,
            new { id, year = year.Id, section, joined = Date(joined), isNew, now, user = user.Id });
        unit.History.Add(user, new HistoryEntry(
            "ADD", "enrolment", enrolment,
            NewValues: new
            {
                studentId = id,
                classSectionId = section,
                joinedOn = Date(joined),
                newAdmission = isNew,
                optionalSubjects = subjects,
            }));
        return (id, enrolment);
    }

    public Result Edit(StudentChange change, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var now = Now();

            if (ReadStudent(unit, change.StudentId) is not { } saved)
            {
                return Refuse<bool>("This student was not found.");
            }

            if (saved.RowVersion != change.RowVersion)
            {
                return Refuse<bool>("Someone else changed this. Reload and try again.");
            }

            if (SrnTaken(unit, change.Student.SrnApaarId, change.StudentId))
            {
                return Refuse<bool>(SameSrn);
            }

            // The house a student already has stays, even if it is not in use any more.
            if (!HouseAllowed(unit, change.Student.HouseId, saved.Student.HouseId))
            {
                return Refuse<bool>(StudentMessages.NoHouse);
            }

            var card = IdCardAddress.Resolve(
                change.Student.Address, change.Student.IdCardAddress, change.Student.IdCardAddressByHand,
                change.Student.IdCardAddressCheck,
                new CardAddress(saved.Student.IdCardAddress ?? "", saved.Student.IdCardAddressByHand, saved.Student.IdCardAddressCheck),
                saved.Student.Address);
            change = change with
            {
                Student = change.Student with
                {
                    IdCardAddress = card.Text,
                    IdCardAddressByHand = card.ByHand,
                    IdCardAddressCheck = card.Check,
                },
            };
            var changed = false;
            long? photoId = saved.PhotoId;

            if (change.Photo is { } photo)
            {
                // The earlier photo stays in the file, so the history still has something to point to.
                photoId = Attach(unit, user, "PHOTO", "photo.jpg", photo, now);
            }

            var before = Values(saved.Student);
            var after = Values(change.Student);
            before["photoId"] = saved.PhotoId;
            after["photoId"] = photoId;
            before["house"] = HouseName(unit, saved.Student.HouseId);
            after["house"] = HouseName(unit, change.Student.HouseId);

            var names = before.Keys.Where(name => !Equals(before[name], after[name])).ToList();

            if (names.Count > 0)
            {
                changed = true;
                work.History.Add(user, new HistoryEntry(
                    "EDIT", "student", change.StudentId,
                    OldValues: names.ToDictionary(name => name, name => before[name]),
                    NewValues: names.ToDictionary(name => name, name => after[name])));
            }

            if (change.Parents.Any(parent => parent.Id is not null && saved.Parents.All(one => one.Id != parent.Id)))
            {
                return Refuse<bool>("Someone else changed this. Reload and try again.");
            }

            if (saved.Parents.Any(one => change.Parents.All(parent => parent.Id != one.Id)))
            {
                return Refuse<bool>("A saved parent cannot be removed.");
            }

            // One main contact at a time, so the old mark goes before a new one is made.
            var mainId = change.Parents.Single(parent => parent.IsMain).Id;
            Execute(
                unit,
                "UPDATE guardian SET is_primary = 0 WHERE student_id = @student AND id IS NOT @mainId;",
                new { student = change.StudentId, mainId });

            foreach (var parent in change.Parents)
            {
                if (parent.Id is null)
                {
                    AddParent(unit, user, change.StudentId, parent, now);
                    changed = true;
                    continue;
                }

                var old = saved.Parents.Single(one => one.Id == parent.Id);
                var was = Values(old);
                var next = Values(parent);
                var different = was.Keys.Where(name => !Equals(was[name], next[name])).ToList();

                if (different.Count == 0)
                {
                    continue;
                }

                changed = true;
                Execute(
                    unit,
                    """
                    UPDATE guardian SET relation = @relation, full_name = @Name, name_hindi = @NameHindi,
                        phone = @Phone, phone_digits = @Phone, email = @Email, occupation = @Occupation,
                        is_primary = @IsMain, updated_at = @now, updated_by = @user, row_version = row_version + 1
                    WHERE id = @Id;
                    """,
                    new
                    {
                        relation = Code(parent.Relation),
                        parent.Name,
                        parent.NameHindi,
                        parent.Phone,
                        parent.Email,
                        parent.Occupation,
                        parent.IsMain,
                        now,
                        user = user.Id,
                        parent.Id,
                    });
                work.History.Add(user, new HistoryEntry(
                    "EDIT", "guardian", parent.Id,
                    OldValues: different.ToDictionary(name => name, name => was[name]),
                    NewValues: different.ToDictionary(name => name, name => next[name])));
            }

            // A corrected admission date moves the joining day with it, while this is the only year.
            if (saved.Student.AdmissionDate != change.Student.AdmissionDate)
            {
                var enrolled = CurrentEnrolment(unit, change.StudentId);

                if (MoveJoining(unit, user, change.StudentId, change.Student.AdmissionDate!.Value, now) is { } wrong)
                {
                    return Refuse<bool>(wrong);
                }

                if (enrolled is not null && CurrentEnrolment(unit, change.StudentId) != enrolled)
                {
                    var fees = ChargeRepository.Fit(unit, clock, user, change.StudentId, (Day(enrolled.JoinedOn), enrolled.IsNew));

                    if (!fees.IsSuccess)
                    {
                        return Result.Failure<bool>(fees.Error!);
                    }
                }
            }

            if (change.OptionalSubjectIds is { } wanted)
            {
                if (ChangeSubjects(unit, user, change.StudentId, wanted.Distinct().ToList(), now) is not { } subjectsChanged)
                {
                    return Refuse<bool>("Choose optional subjects of this class.");
                }

                changed |= subjectsChanged;
            }

            if (Link(unit, user, change.StudentId, change.SiblingIds, now, out var linked) is { } refused)
            {
                return Refuse<bool>(refused);
            }

            changed |= linked;

            foreach (var document in change.NewDocuments ?? [])
            {
                AddDocument(unit, user, change.StudentId, document, now);
                changed = true;
            }

            if (!changed)
            {
                return Result.Success(true);
            }

            var student = change.Student;
            Execute(
                unit,
                """
                UPDATE student SET full_name = @FullName, name_hindi = @NameHindi, search_text = @search,
                    date_of_birth = @birth, gender = @gender, category = @Category, blood_group = @BloodGroup,
                    srn_apaar_id = @SrnApaarId, address = @Address, previous_school = @PreviousSchool,
                    photo_id = @photoId, admission_date = @admitted, house_id = @HouseId, id_card_address = @cardText,
                    id_card_address_by_hand = @cardByHand, id_card_address_check = @cardCheck,
                    updated_at = @now, updated_by = @user, row_version = row_version + 1
                WHERE id = @StudentId AND row_version = @RowVersion;
                """,
                new
                {
                    student.FullName,
                    student.NameHindi,
                    search = SearchText(
                        student.FullName, student.NameHindi, saved.AdmissionNo,
                        change.Parents.Select(parent => parent.Phone)),
                    birth = Date(student.DateOfBirth!.Value),
                    gender = Code(student.Gender!.Value),
                    student.Category,
                    student.BloodGroup,
                    student.SrnApaarId,
                    student.Address,
                    student.PreviousSchool,
                    photoId,
                    admitted = Date(student.AdmissionDate!.Value),
                    student.HouseId,
                    cardText = card.Text,
                    cardByHand = card.ByHand ? 1 : 0,
                    cardCheck = card.Check ? 1 : 0,
                    now,
                    user = user.Id,
                    change.StudentId,
                    change.RowVersion,
                });

            // The order of the children, and so their discount, may be another one now (RULE-02).
            if (linked || saved.Student.DateOfBirth != student.DateOfBirth)
            {
                DiscountRepository.Follow(unit, clock, user, DiscountRepository.Family, new { student = change.StudentId });
            }

            work.Commit();
            return Result.Success(true);
        });
    }

    public Result<StudentRecord> Read(long studentId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        if (ReadStudent(unit, studentId) is not { } saved)
        {
            return Refuse<StudentRecord>("This student was not found.");
        }

        var enrolment = CurrentEnrolment(unit, studentId);
        var subjects = Query<long>(
                unit,
                "SELECT class_subject_id FROM student_subject WHERE enrolment_id = @Id ORDER BY class_subject_id;",
                new { enrolment?.Id })
            .ToList();
        var siblings = Summaries(
            unit,
            "WHERE s.id <> @studentId AND s.family_id = (SELECT family_id FROM student WHERE id = @studentId)",
            new { studentId });
        var documents = Query<string>(
                unit, "SELECT title FROM student_document WHERE student_id = @studentId ORDER BY id;", new { studentId })
            .ToList();

        return Result.Success(new StudentRecord(
            studentId, saved.AdmissionNo, saved.RowVersion, saved.Student, saved.Parents,
            enrolment?.SectionId, subjects, siblings, saved.PhotoId is not null, documents));
    });

    public Result<IReadOnlyList<Duplicate>> FindDuplicates(DuplicateSearch search)
    {
        ArgumentNullException.ThrowIfNull(search);
        return _work.Run(work => Result.Success(Duplicates((UnitOfWork)work, search)));
    }

    public Result<IReadOnlyList<StudentSummary>> FindByParentPhone(
        IReadOnlyList<string> phoneDigits, long? exceptStudentId)
    {
        ArgumentNullException.ThrowIfNull(phoneDigits);

        return _work.Run(work => Result.Success<IReadOnlyList<StudentSummary>>(Summaries(
            (UnitOfWork)work,
            """
            WHERE s.id IS NOT @exceptStudentId
                AND s.id IN (SELECT student_id FROM guardian WHERE phone_digits IN @phoneDigits)
            """,
            new { phoneDigits, exceptStudentId })));
    }

    // RULE-36: same name and date of birth, or same parent phone and first name, or same SRN/APAAR ID.
    private static IReadOnlyList<Duplicate> Duplicates(UnitOfWork unit, DuplicateSearch search)
    {
        var phones = search.Phones
            .Select(phone => PhoneNumber.TryDigits(phone, out var digits) ? digits : "")
            .Where(digits => digits.Length > 0)
            .ToList();
        var srn = TextCleaner.Clean(search.SrnApaarId);
        var candidates = Query<(long Id, string Name, string? Hindi, string Birth, string? Srn, long SamePhone)>(
            unit,
            """
            SELECT s.id, s.full_name, s.name_hindi, s.date_of_birth, s.srn_apaar_id,
                EXISTS (SELECT 1 FROM guardian g WHERE g.student_id = s.id AND g.phone_digits IN @phones)
            FROM student s
            WHERE s.date_of_birth = @birth OR lower(s.srn_apaar_id) = lower(@srn)
                OR s.id IN (SELECT student_id FROM guardian WHERE phone_digits IN @phones)
            ORDER BY s.id;
            """,
            new { birth = search.DateOfBirth is { } day ? Date(day) : null, srn = srn.Length == 0 ? null : srn, phones });
        var found = new List<Duplicate>();

        foreach (var one in candidates.ToList())
        {
            var reasons = new List<DuplicateReason>();

            if (search.DateOfBirth is { } birth && one.Birth == Date(birth)
                && (NameMatcher.SameName(search.Name, one.Name) || NameMatcher.SameName(search.NameHindi, one.Hindi)))
            {
                reasons.Add(DuplicateReason.SameNameAndBirthDate);
            }

            if (one.SamePhone == 1
                && (NameMatcher.SameFirstName(search.Name, one.Name)
                    || NameMatcher.SameFirstName(search.NameHindi, one.Hindi)))
            {
                reasons.Add(DuplicateReason.SamePhoneAndFirstName);
            }

            if (srn.Length > 0 && string.Equals(srn, one.Srn, StringComparison.OrdinalIgnoreCase))
            {
                reasons.Add(DuplicateReason.SameSrnApaarId);
            }

            if (reasons.Count > 0)
            {
                found.Add(new Duplicate(Summaries(unit, "WHERE s.id = @Id", new { one.Id })[0], reasons));
            }
        }

        return found;
    }

    private static List<StudentSummary> Summaries(UnitOfWork unit, string where, object values) =>
        Query<(long Id, string AdmissionNo, string Name, string Birth, string? Class)>(
                unit, $"{Summary} {where} ORDER BY s.date_of_birth, s.id;", values)
            .Select(row => new StudentSummary(row.Id, row.AdmissionNo, row.Name, Day(row.Birth), row.Class ?? ""))
            .ToList();

    private static bool SrnTaken(UnitOfWork unit, string? srn, long? exceptStudentId) =>
        srn is not null && Count(
            unit,
            "SELECT count(*) FROM student WHERE lower(srn_apaar_id) = lower(@srn) AND id IS NOT @exceptStudentId;",
            new { srn, exceptStudentId }) > 0;

    // The school's own numbers, kept from an import, may already hold the next one.
    private static string NextAdmissionNo(UnitOfWork unit)
    {
        while (true)
        {
            var next = unit.Numbers.Next("ADMISSION", "ALL");
            var number = next.Number.ToString(CultureInfo.InvariantCulture).PadLeft(next.MinDigits, '0');

            if (Count(unit, "SELECT count(*) FROM student WHERE admission_no = @number;", new { number }) == 0)
            {
                return number;
            }
        }
    }

    private static bool AreOptional(
        UnitOfWork unit, IReadOnlyList<long> ids, long year, long classId, long? streamId) =>
        ids.Count == 0 || Count(
            unit,
            """
            SELECT count(*) FROM class_subject
            WHERE id IN @ids AND academic_year_id = @year AND class_level_id = @classId
                AND stream_id IS @streamId AND is_optional = 1;
            """,
            new { ids, year, classId, streamId }) == ids.Count;

    // Null if a chosen subject is not an optional one of the class. Otherwise, whether any changed.
    private bool? ChangeSubjects(
        UnitOfWork unit, CurrentUser user, long studentId, IReadOnlyList<long> wanted, string now)
    {
        if (CurrentEnrolment(unit, studentId) is not { } enrolment)
        {
            return wanted.Count == 0 ? false : null;
        }

        var before = Query<long>(
                unit,
                "SELECT class_subject_id FROM student_subject WHERE enrolment_id = @Id ORDER BY class_subject_id;",
                new { enrolment.Id })
            .ToList();
        var added = wanted.Except(before).ToList();

        if (!AreOptional(unit, added, enrolment.YearId, enrolment.ClassId, enrolment.StreamId))
        {
            return null;
        }

        var removed = before.Except(wanted).ToList();

        if (added.Count == 0 && removed.Count == 0)
        {
            return false;
        }

        foreach (var subject in removed)
        {
            Execute(
                unit,
                "DELETE FROM student_subject WHERE enrolment_id = @Id AND class_subject_id = @subject;",
                new { enrolment.Id, subject });
        }

        foreach (var subject in added)
        {
            AddSubject(unit, user, enrolment.Id, subject, now);
        }

        unit.History.Add(user, new HistoryEntry(
            "EDIT", "student_subject", enrolment.Id,
            OldValues: new { optionalSubjects = before },
            NewValues: new { optionalSubjects = wanted.Order().ToList() }));
        return true;
    }

    private static void AddSubject(UnitOfWork unit, CurrentUser user, long enrolment, long subject, string now) =>
        Execute(
            unit,
            """
            INSERT INTO student_subject (enrolment_id, class_subject_id, created_at, created_by)
            VALUES (@enrolment, @subject, @now, @user);
            """,
            new { enrolment, subject, now, user = user.Id });

    // Returns why the new date cannot be, or null.
    private static string? MoveJoining(
        UnitOfWork unit, CurrentUser user, long studentId, DateOnly admitted, string now)
    {
        if (CurrentYear(unit) is { } current && admitted > current.End)
        {
            return AfterYear;
        }

        if (CurrentEnrolment(unit, studentId) is not { } enrolment
            || Count(unit, "SELECT count(*) FROM enrolment WHERE student_id = @studentId;", new { studentId }) != 1)
        {
            return null;
        }

        var year = CurrentYear(unit)!.Value;
        var joined = Date(admitted < year.Start ? year.Start : admitted);
        var isNew = admitted >= year.Start;

        if (enrolment.LeftOn is { } left && string.CompareOrdinal(joined, left) > 0)
        {
            return "The admission date is after the day the student left.";
        }

        if (joined == enrolment.JoinedOn && isNew == enrolment.IsNew)
        {
            return null;
        }

        Execute(
            unit,
            """
            UPDATE enrolment SET joined_on = @joined, is_new_admission = @isNew, updated_at = @now,
                updated_by = @user, row_version = row_version + 1
            WHERE id = @Id;
            """,
            new { joined, isNew, now, user = user.Id, enrolment.Id });
        unit.History.Add(user, new HistoryEntry(
            "EDIT", "enrolment", enrolment.Id,
            OldValues: new { joinedOn = enrolment.JoinedOn, newAdmission = enrolment.IsNew },
            NewValues: new { joinedOn = joined, newAdmission = isNew }));
        return null;
    }

    private static void AddParent(
        UnitOfWork unit, CurrentUser user, long studentId, ParentDetails parent, string now)
    {
        var id = Insert(
            unit,
            """
            INSERT INTO guardian (student_id, relation, full_name, name_hindi, phone, phone_digits, email,
                occupation, is_primary, created_at, created_by)
            VALUES (@studentId, @relation, @Name, @NameHindi, @Phone, @Phone, @Email, @Occupation, @IsMain,
                @now, @user)
            RETURNING id;
            """,
            new
            {
                studentId,
                relation = Code(parent.Relation),
                parent.Name,
                parent.NameHindi,
                parent.Phone,
                parent.Email,
                parent.Occupation,
                parent.IsMain,
                now,
                user = user.Id,
            });
        var values = Values(parent);
        values["studentId"] = studentId;
        unit.History.Add(user, new HistoryEntry("ADD", "guardian", id, NewValues: values));
    }

    // Puts the student and the confirmed brothers and sisters into one family. Returns why it cannot, or null.
    // "linked" says whether anyone was added, who may not be the student.
    private static string? Link(
        UnitOfWork unit, CurrentUser user, long studentId, IReadOnlyList<long>? siblingIds, string now,
        out bool linked)
    {
        linked = false;

        if (siblingIds is not { Count: > 0 })
        {
            return null;
        }

        var ids = siblingIds.Prepend(studentId).Distinct().ToList();
        var members = Query<(long Id, long? FamilyId)>(
            unit, "SELECT id, family_id FROM student WHERE id IN @ids ORDER BY id;", new { ids }).ToList();

        if (members.Count != ids.Count)
        {
            return "A brother or sister was not found.";
        }

        var families = members.Where(one => one.FamilyId is not null).Select(one => one.FamilyId!.Value).Distinct().ToList();

        if (families.Count > 1)
        {
            return "These students are already in different families, so they cannot be linked.";
        }

        linked = Join(unit, user, ids, now, studentId);
        return null;
    }

    private static long NewFamily(UnitOfWork unit, CurrentUser user, long studentId, string now)
    {
        var label = Query<string>(
            unit,
            "SELECT full_name FROM guardian WHERE student_id = @studentId ORDER BY is_primary DESC, id LIMIT 1;",
            new { studentId }).Single();
        var family = Insert(
            unit,
            "INSERT INTO family (label, created_at, created_by) VALUES (@label, @now, @user) RETURNING id;",
            new { label, now, user = user.Id });
        unit.History.Add(user, new HistoryEntry("ADD", "family", family, NewValues: new { label }));
        return family;
    }

    private static long Attach(
        UnitOfWork unit, CurrentUser user, string kind, string fileName, byte[] content, string now)
    {
        var mime = FileKind.MimeType(content);
        var hash = Convert.ToHexStringLower(SHA256.HashData(content));
        var id = Insert(
            unit,
            """
            INSERT INTO attachment (kind, file_name, mime_type, sha256, content, created_at, created_by)
            VALUES (@kind, @fileName, @mime, @hash, @content, @now, @user) RETURNING id;
            """,
            new { kind, fileName, mime, hash, content, now, user = user.Id });
        unit.History.Add(user, new HistoryEntry("ADD", "attachment", id, NewValues: new { kind, fileName, sha256 = hash }));
        return id;
    }

    private static void AddDocument(
        UnitOfWork unit, CurrentUser user, long studentId, DocumentFile document, string now)
    {
        // Only the name of the file, not the folders it came from.
        var attachment = Attach(unit, user, "DOCUMENT", document.FileName, document.Content, now);
        var id = Insert(
            unit,
            """
            INSERT INTO student_document (student_id, attachment_id, title, created_at, created_by)
            VALUES (@studentId, @attachment, @Title, @now, @user) RETURNING id;
            """,
            new { studentId, attachment, document.Title, now, user = user.Id });
        unit.History.Add(user, new HistoryEntry(
            "ADD", "student_document", id, NewValues: new { studentId, attachmentId = attachment, title = document.Title }));
    }

    private static Saved? ReadStudent(UnitOfWork unit, long id)
    {
        var rows = Query<SavedRow>(
            unit,
            """
            SELECT admission_no AS AdmissionNo, row_version AS RowVersion, photo_id AS PhotoId,
                full_name AS FullName, name_hindi AS NameHindi, date_of_birth AS Birth, gender AS Gender,
                admission_date AS Admitted, category AS Category, blood_group AS BloodGroup,
                srn_apaar_id AS Srn, address AS Address, previous_school AS PreviousSchool, house_id AS HouseId,
                id_card_address AS CardAddress, id_card_address_by_hand AS CardByHand, id_card_address_check AS CardCheck
            FROM student WHERE id = @id;
            """,
            new { id }).ToList();

        if (rows.Count == 0)
        {
            return null;
        }

        var row = rows[0];
        var parents = Query<ParentRow>(
                unit,
                """
                SELECT id AS Id, relation AS Relation, full_name AS Name, name_hindi AS NameHindi, phone AS Phone,
                    email AS Email, occupation AS Occupation, is_primary AS IsMain
                FROM guardian WHERE student_id = @id ORDER BY id;
                """,
                new { id })
            .Select(one => new ParentDetails(
                Enum.Parse<ParentRelation>(one.Relation, ignoreCase: true), one.Name, one.Phone, one.IsMain == 1,
                one.Occupation, one.NameHindi, one.Email, one.Id))
            .ToList();
        var student = new StudentDetails(
            row.FullName, row.NameHindi, Day(row.Birth), Enum.Parse<Gender>(row.Gender, ignoreCase: true),
            Day(row.Admitted), row.Category, row.BloodGroup, row.Srn, row.Address, row.PreviousSchool, row.HouseId,
            row.CardAddress, row.CardByHand == 1, row.CardCheck == 1);

        return new Saved(row.AdmissionNo, row.RowVersion, row.PhotoId, student, parents);
    }

    // The names and values as the history keeps them.
    private static Dictionary<string, object?> Values(StudentDetails student) => new()
    {
        ["name"] = student.FullName,
        ["nameHindi"] = student.NameHindi,
        ["dateOfBirth"] = Date(student.DateOfBirth!.Value),
        ["gender"] = Code(student.Gender!.Value),
        ["admissionDate"] = Date(student.AdmissionDate!.Value),
        ["category"] = student.Category,
        ["bloodGroup"] = student.BloodGroup,
        ["srnApaarId"] = student.SrnApaarId,
        ["address"] = student.Address,
        ["previousSchool"] = student.PreviousSchool,
        ["idCardAddress"] = student.IdCardAddress ?? "",
        ["idCardAddressCheck"] = student.IdCardAddressCheck,
        ["idCardAddressByHand"] = student.IdCardAddressByHand,
    };

    // A house that is in the school and in use, or the one the student already has.
    private static bool HouseAllowed(UnitOfWork unit, long? houseId, long? current) =>
        houseId is not { } id || id == current || Query<long>(unit, "SELECT count(*) FROM house WHERE id = @id AND is_active = 1;", new { id }).Single() > 0;

    private static string? HouseName(UnitOfWork unit, long? houseId) =>
        houseId is { } id ? Query<string>(unit, "SELECT name FROM house WHERE id = @id;", new { id }).FirstOrDefault() : null;

    private static Dictionary<string, object?> Values(ParentDetails parent) => new()
    {
        ["relation"] = Code(parent.Relation),
        ["name"] = parent.Name,
        ["nameHindi"] = parent.NameHindi,
        ["phone"] = parent.Phone,
        ["email"] = parent.Email,
        ["occupation"] = parent.Occupation,
        ["mainContact"] = parent.IsMain,
    };

    // For searching: both names, the admission number and the phones, in small letters (RULE-44).
    private static string SearchText(string name, string? hindi, string admissionNo, IEnumerable<string?> phones) =>
        string.Join(
                ' ',
                new[] { name, hindi, admissionNo }.Concat(phones.Distinct()).Where(part => !string.IsNullOrEmpty(part)))
            .ToLowerInvariant();

    private static (long Id, DateOnly Start, DateOnly End)? CurrentYear(UnitOfWork unit) =>
        Query<(long Id, string Start, string End)>(
                unit, "SELECT id, start_date, end_date FROM academic_year WHERE is_current = 1;")
            .Select(row => ((long, DateOnly, DateOnly)?)(row.Id, Day(row.Start), Day(row.End)))
            .FirstOrDefault();

    private static Enrolment? CurrentEnrolment(UnitOfWork unit, long studentId) =>
        Query<(long Id, long YearId, long SectionId, long ClassId, long? StreamId, string JoinedOn, long IsNew,
                string? LeftOn)>(
                unit,
                """
                SELECT e.id, e.academic_year_id, c.id, c.class_level_id, c.stream_id, e.joined_on, e.is_new_admission,
                    e.left_on
                FROM enrolment e
                JOIN class_section c ON c.id = e.class_section_id
                JOIN academic_year y ON y.id = e.academic_year_id
                WHERE e.student_id = @studentId AND y.is_current = 1;
                """,
                new { studentId })
            .Select(row => new Enrolment(
                row.Id, row.YearId, row.SectionId, row.ClassId, row.StreamId, row.JoinedOn, row.IsNew == 1, row.LeftOn))
            .SingleOrDefault();

    private static Result<T> Refuse<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Rule, message));

    private static string Code<T>(T value)
        where T : struct, Enum => value.ToString().ToUpperInvariant();

    private static string Date(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static IEnumerable<T> Query<T>(UnitOfWork unit, string sql, object? values = null) =>
        unit.Connection.Query<T>(sql, values, unit.Transaction);

    private static long Count(UnitOfWork unit, string sql, object values) =>
        unit.Connection.ExecuteScalar<long>(sql, values, unit.Transaction);

    private static void Execute(UnitOfWork unit, string sql, object values)
    {
        unit.EnsureOpen();
        unit.Connection.Execute(sql, values, unit.Transaction);
    }

    private static long Insert(UnitOfWork unit, string sql, object values)
    {
        unit.EnsureOpen();
        return unit.Connection.ExecuteScalar<long>(sql, values, unit.Transaction);
    }

    private string Now() => clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private sealed record Saved(
        string AdmissionNo, long RowVersion, long? PhotoId, StudentDetails Student, IReadOnlyList<ParentDetails> Parents);

    private sealed record Enrolment(
        long Id, long YearId, long SectionId, long ClassId, long? StreamId, string JoinedOn, bool IsNew, string? LeftOn);

    private sealed class SavedRow
    {
        public string AdmissionNo { get; set; } = "";
        public long RowVersion { get; set; }
        public long? PhotoId { get; set; }
        public string FullName { get; set; } = "";
        public string? NameHindi { get; set; }
        public string Birth { get; set; } = "";
        public string Gender { get; set; } = "";
        public string Admitted { get; set; } = "";
        public string? Category { get; set; }
        public string? BloodGroup { get; set; }
        public string? Srn { get; set; }
        public string Address { get; set; } = "";
        public string? PreviousSchool { get; set; }
        public long? HouseId { get; set; }
        public string CardAddress { get; set; } = "";
        public long CardByHand { get; set; }
        public long CardCheck { get; set; }
    }

    private sealed class ParentRow
    {
        public long Id { get; set; }
        public string Relation { get; set; } = "";
        public string Name { get; set; } = "";
        public string? NameHindi { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public string? Occupation { get; set; }
        public long IsMain { get; set; }
    }
}
