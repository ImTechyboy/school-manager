using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>Marks, activity grades and remarks (TBL-57, TBL-58, TBL-59). Every saved line is one history row.</summary>
public sealed class MarksStore(DbConnectionFactory connections, IClock clock) : IMarksStore
{
    public const string NotYours = "You can enter marks only for your own subjects and classes.";
    public const string Finalised = "The results of this class are finalised. They must be unlocked first.";
    public const string NoStudent = "That student is not in this class for this subject.";
    public const string PrincipalOnly = "Only the principal can change this mark.";
    public const string BadGrade = "Choose one of the grades of the school.";

    // Finalised is decided for the section, not for the class: results are finalised one section at a time (BUG-387).
    private const string SectionLocked =
        "EXISTS (SELECT 1 FROM final_result f JOIN enrolment n ON n.id = f.enrolment_id WHERE n.class_section_id = o.id AND f.finalised_at IS NOT NULL)";

    private const string ClassName = "l.name || ifnull(' ' || t.name, '') || ' ' || o.name";

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<MarkChoices> Choices(long? teacherUserId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        if (teacherUserId is not null && !unit.Settings.Get(Settings.TeacherLogins))
        {
            return Result.Failure<MarkChoices>(TeacherScope.Off());
        }

        var sections = Query<(long ExamId, string Exam, long ExamClass, long SectionId, string Name, long Locked, long ClassLevel, long? Stream)>(
            unit,
            $"""
            SELECT e.id, e.name, k.id, o.id, {ClassName}, {SectionLocked}, o.class_level_id, o.stream_id
            FROM exam e JOIN academic_year w ON w.id = e.academic_year_id AND w.is_current = 1
            JOIN exam_class k ON k.exam_id = e.id
            JOIN class_section o ON o.academic_year_id = w.id AND o.class_level_id = k.class_level_id AND ifnull(o.stream_id, 0) = ifnull(k.stream_id, 0)
            JOIN class_level l ON l.id = o.class_level_id LEFT JOIN stream t ON t.id = o.stream_id
            ORDER BY e.sort_order, e.id, l.sort_order, ifnull(o.stream_id, 0), o.name, o.id;
            """).ToList();
        var papers = Query<(long ExamClass, long SectionId, long ExamSubject, string Subject, long Max)>(
            unit,
            """
            SELECT k.id, o.id, s.id, b.name, s.max_marks_x100
            FROM exam_class k JOIN exam e ON e.id = k.exam_id JOIN academic_year w ON w.id = e.academic_year_id AND w.is_current = 1
            JOIN class_section o ON o.academic_year_id = w.id AND o.class_level_id = k.class_level_id AND ifnull(o.stream_id, 0) = ifnull(k.stream_id, 0)
            JOIN exam_subject s ON s.exam_class_id = k.id JOIN class_subject c ON c.id = s.class_subject_id JOIN subject b ON b.id = c.subject_id
            WHERE @teacher IS NULL OR EXISTS (SELECT 1 FROM app_user u JOIN section_teacher q ON q.staff_id = u.staff_id
                WHERE u.id = @teacher AND q.class_section_id = o.id AND q.subject_id = b.id)
            ORDER BY c.sort_order, b.name, s.id;
            """,
            new { teacher = teacherUserId }).ToList();
        var activities = Query<(long SectionId, long ClassSubject, string Subject)>(
            unit,
            """
            SELECT o.id, c.id, b.name FROM class_section o JOIN academic_year w ON w.id = o.academic_year_id AND w.is_current = 1
            JOIN class_subject c ON c.academic_year_id = w.id AND c.class_level_id = o.class_level_id AND ifnull(c.stream_id, 0) = ifnull(o.stream_id, 0)
            JOIN subject b ON b.id = c.subject_id AND b.kind = 'ACTIVITY'
            WHERE @teacher IS NULL OR EXISTS (SELECT 1 FROM app_user u WHERE u.id = @teacher AND u.staff_id IS NOT NULL AND (o.class_teacher_id = u.staff_id
                OR EXISTS (SELECT 1 FROM section_teacher q WHERE q.class_section_id = o.id AND q.staff_id = u.staff_id AND q.subject_id = b.id)))
            ORDER BY c.sort_order, b.name;
            """,
            new { teacher = teacherUserId }).ToList();
        var remarks = Query<long>(
            unit,
            """
            SELECT o.id FROM class_section o JOIN academic_year w ON w.id = o.academic_year_id AND w.is_current = 1
            WHERE @teacher IS NULL OR EXISTS (SELECT 1 FROM app_user u WHERE u.id = @teacher AND u.staff_id IS NOT NULL AND (o.class_teacher_id = u.staff_id
                OR EXISTS (SELECT 1 FROM section_teacher q WHERE q.class_section_id = o.id AND q.staff_id = u.staff_id)));
            """,
            new { teacher = teacherUserId }).ToHashSet();

        IReadOnlyList<MarkExam> exams = [.. sections.GroupBy(row => (row.ExamId, row.Exam)).Select(group => new MarkExam(
            group.Key.ExamId, group.Key.Exam,
            [.. group.Select(row => new MarkSection(
                    row.SectionId, row.Name,
                    [.. papers.Where(one => one.ExamClass == row.ExamClass && one.SectionId == row.SectionId).Select(one => new MarkPaper(one.ExamSubject, one.Subject, (int)one.Max))],
                    [.. activities.Where(one => one.SectionId == row.SectionId).Select(one => new MarkActivity(one.ClassSubject, one.Subject))],
                    remarks.Contains(row.SectionId), row.Locked == 1))
                .Where(one => one.Papers.Count > 0 || one.Activities.Count > 0 || one.CanRemark)]))
            .Where(one => one.Sections.Count > 0)];
        IReadOnlyList<string> grades = Query<string>(
            unit, "SELECT grade FROM grade_band WHERE grade_scale_id = (SELECT min(id) FROM grade_scale) ORDER BY min_percent_x100 DESC;").ToList();

        return Result.Success(new MarkChoices(exams, grades));
    });

    public Result<MarkSheet> ReadMarks(long examSubjectId, long sectionId, long? teacherUserId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        if (Check(unit, teacherUserId, sectionId, null, examSubjectId) is { } refused)
        {
            return Result.Failure<MarkSheet>(refused);
        }

        var paper = Paper(unit, examSubjectId, sectionId)!.Value;
        var rows = Query<(long Id, long? Roll, string Name, string? Status, long? Marks, long Grace, string? Reason, long Version)>(
                unit,
                $"""
                SELECT e.id, e.roll_no, s.full_name, m.status, m.marks_x100, ifnull(m.grace_x100, 0), m.grace_reason, ifnull(m.row_version, 0)
                FROM enrolment e JOIN student s ON s.id = e.student_id
                LEFT JOIN mark m ON m.enrolment_id = e.id AND m.exam_subject_id = @examSubject
                WHERE e.class_section_id = @sectionId AND (e.left_on IS NULL OR m.id IS NOT NULL) AND (s.status = 'ACTIVE' OR m.id IS NOT NULL)
                    AND {OptionalFilter}
                ORDER BY e.roll_no IS NULL, e.roll_no, s.full_name COLLATE NOCASE, e.id;
                """,
                new { sectionId, examSubject = examSubjectId, classSubject = paper.ClassSubject })
            .Select(row => new MarkRow(row.Id, row.Roll is { } roll ? (int)roll : null, row.Name, StatusOf(row.Status), row.Marks is { } marks ? (int)marks : null, (int)row.Grace, row.Reason, row.Version))
            .ToList();

        return Result.Success(new MarkSheet(paper.Exam, paper.Section, paper.Subject, paper.MaxX100, paper.Locked, rows));
    });

    public Result<long> SaveMark(
        long examSubjectId, long sectionId, long enrolmentId, long version, MarkEntry entry, bool principal, long? teacherUserId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Check(unit, teacherUserId, sectionId, null, examSubjectId) is { } refused)
            {
                return Result.Failure<long>(refused);
            }

            var paper = Paper(unit, examSubjectId, sectionId)!.Value;

            if (paper.Locked)
            {
                return Refuse(Finalised);
            }

            var student = Query<(string Name, long Count)>(
                unit,
                $"""
                SELECT s.full_name, (SELECT count(*) FROM enrolment e WHERE e.id = @enrolmentId AND e.class_section_id = @sectionId AND {OptionalFilter})
                FROM enrolment e JOIN student s ON s.id = e.student_id WHERE e.id = @enrolmentId;
                """,
                new { enrolmentId, sectionId, examSubject = examSubjectId, classSubject = paper.ClassSubject }).FirstOrDefault();

            if (student.Name is null || student.Count == 0)
            {
                return Refuse(NoStudent);
            }

            if (entry.MarksX100 is { } typed && typed > paper.MaxX100 || entry.MarksX100 is { } sum && sum + entry.GraceX100 > paper.MaxX100)
            {
                return Refuse(SaveMarkAction.Maximum(paper.MaxX100));
            }

            var was = Query<(long Id, string Status, long? Marks, long Grace, string? Reason, long Version)>(
                    unit,
                    "SELECT id, status, marks_x100, grace_x100, grace_reason, row_version FROM mark WHERE exam_subject_id = @examSubjectId AND enrolment_id = @enrolmentId;",
                    new { examSubjectId, enrolmentId })
                .Select(row => ((long, string, long?, long, string?, long)?)row)
                .FirstOrDefault();

            if ((was is null ? 0 : was.Value.Item6) != version)
            {
                return Refuse(ConcurrentChange.Message);
            }

            if (!principal && was is { } old && (old.Item2 is "MEDICAL" or "RETEST" || old.Item4 > 0))
            {
                return Refuse(PrincipalOnly);
            }

            // A reason without grace marks is not kept, and a line that stays as it was is not saved again (BUG-359).
            entry = entry with { GraceReason = entry.GraceX100 > 0 ? entry.GraceReason : null };
            var oldEntry = was is null ? null : new MarkEntry(StatusOf(was.Value.Item2), was.Value.Item3 is { } m ? (int)m : null, (int)was.Value.Item4, was.Value.Item5);
            var newText = Text(entry);
            var oldText = oldEntry is null ? Text(new MarkEntry(MarkStatus.NotEntered, null)) : Text(oldEntry);
            var names = new { exam = paper.Exam, @class = paper.Section, subject = paper.Subject, student = student.Name };
            var now = Now();

            if (entry.Status == MarkStatus.NotEntered)
            {
                if (was is null)
                {
                    return Result.Success(0L);
                }

                Execute(unit, "DELETE FROM mark WHERE id = @id;", new { id = was.Value.Item1 });
                work.History.Add(user, new HistoryEntry(
                    "REMOVE", "mark", was.Value.Item1,
                    OldValues: new { names.exam, names.@class, names.subject, names.student, marks = oldText.Marks, grace = oldText.Grace }));
                work.Commit();
                return Result.Success(0L);
            }

            if (oldEntry == entry)
            {
                return Result.Success(was!.Value.Item6);
            }

            var status = entry.Status switch
            {
                MarkStatus.Absent => "ABSENT",
                MarkStatus.Medical => "MEDICAL",
                MarkStatus.Retest => "RETEST",
                _ => "SCORED",
            };
            var approved = entry.Status is MarkStatus.Medical or MarkStatus.Retest ? (long?)user.Id : null;
            long id;
            long next;

            if (was is null)
            {
                id = Insert(
                    unit,
                    """
                    INSERT INTO mark (exam_subject_id, enrolment_id, status, marks_x100, grace_x100, grace_reason, medical_approved_by, created_at, created_by)
                    VALUES (@examSubjectId, @enrolmentId, @status, @marks, @grace, @reason, @approved, @now, @user) RETURNING id;
                    """,
                    new { examSubjectId, enrolmentId, status, marks = entry.MarksX100, grace = entry.GraceX100, reason = entry.GraceX100 > 0 ? entry.GraceReason : null, approved, now, user = user.Id });
                next = Born(unit, "mark", id);
            }
            else
            {
                id = was.Value.Item1;
                Execute(
                    unit,
                    """
                    UPDATE mark SET status = @status, marks_x100 = @marks, grace_x100 = @grace, grace_reason = @reason,
                        medical_approved_by = @approved, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @id;
                    """,
                    new { id, status, marks = entry.MarksX100, grace = entry.GraceX100, reason = entry.GraceX100 > 0 ? entry.GraceReason : null, approved, now, user = user.Id });
                next = was.Value.Item6 + 1;
            }

            work.History.Add(user, new HistoryEntry(
                was is null ? "ADD" : "EDIT", "mark", id,
                Reason: entry.GraceX100 > 0 ? entry.GraceReason : null,
                OldValues: was is null ? null : new { names.exam, names.@class, names.subject, names.student, marks = oldText.Marks, grace = oldText.Grace },
                NewValues: new { names.exam, names.@class, names.subject, names.student, marks = newText.Marks, grace = newText.Grace }));
            work.Commit();
            return Result.Success(next);
        });
    }

    public Result<ActivitySheet> ReadActivities(long examId, long classSubjectId, long sectionId, long? teacherUserId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        if (Check(unit, teacherUserId, sectionId, classSubjectId, null) is { } refused)
        {
            return Result.Failure<ActivitySheet>(refused);
        }

        if (Activity(unit, examId, classSubjectId, sectionId) is not { } info)
        {
            return Refuse<ActivitySheet>(NotYours);
        }

        var rows = Query<(long Id, long? Roll, string Name, string? Grade, long Version)>(
                unit,
                """
                SELECT e.id, e.roll_no, s.full_name, a.grade, ifnull(a.row_version, 0)
                FROM enrolment e JOIN student s ON s.id = e.student_id
                LEFT JOIN activity_grade a ON a.enrolment_id = e.id AND a.exam_id = @examId AND a.class_subject_id = @classSubjectId
                WHERE e.class_section_id = @sectionId AND (e.left_on IS NULL OR a.id IS NOT NULL) AND (s.status = 'ACTIVE' OR a.id IS NOT NULL)
                ORDER BY e.roll_no IS NULL, e.roll_no, s.full_name COLLATE NOCASE, e.id;
                """,
                new { examId, classSubjectId, sectionId })
            .Select(row => new ActivityRow(row.Id, row.Roll is { } roll ? (int)roll : null, row.Name, row.Grade, row.Version))
            .ToList();

        return Result.Success(new ActivitySheet(info.Exam, info.Section, info.Subject, info.Locked, rows));
    });

    public Result<long> SaveActivityGrade(
        long examId, long classSubjectId, long sectionId, long enrolmentId, long version, string? grade, long? teacherUserId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Check(unit, teacherUserId, sectionId, classSubjectId, null) is { } refused)
            {
                return Result.Failure<long>(refused);
            }

            if (Activity(unit, examId, classSubjectId, sectionId) is not { } info)
            {
                return Refuse(NotYours);
            }

            if (info.Locked)
            {
                return Refuse(Finalised);
            }

            var name = Query<string>(
                unit, "SELECT s.full_name FROM enrolment e JOIN student s ON s.id = e.student_id WHERE e.id = @enrolmentId AND e.class_section_id = @sectionId;",
                new { enrolmentId, sectionId }).FirstOrDefault();

            if (name is null)
            {
                return Refuse(NoStudent);
            }

            string? shown = null;

            if (grade is not null)
            {
                shown = Query<string>(
                    unit, "SELECT grade FROM grade_band WHERE grade_scale_id = (SELECT min(id) FROM grade_scale) AND grade = @grade COLLATE NOCASE;", new { grade }).FirstOrDefault();

                if (shown is null)
                {
                    return Refuse(BadGrade);
                }
            }

            var was = Query<(long Id, string Grade, long Version)>(
                    unit,
                    "SELECT id, grade, row_version FROM activity_grade WHERE exam_id = @examId AND enrolment_id = @enrolmentId AND class_subject_id = @classSubjectId;",
                    new { examId, enrolmentId, classSubjectId })
                .Select(row => ((long, string, long)?)row)
                .FirstOrDefault();

            if ((was?.Item3 ?? 0) != version)
            {
                return Refuse(ConcurrentChange.Message);
            }

            var names = new { exam = info.Exam, @class = info.Section, subject = info.Subject, student = name };

            if (shown is null)
            {
                if (was is null)
                {
                    return Result.Success(0L);
                }

                Execute(unit, "DELETE FROM activity_grade WHERE id = @id;", new { id = was.Value.Item1 });
                work.History.Add(user, new HistoryEntry("REMOVE", "activity_grade", was.Value.Item1, OldValues: new { names.exam, names.@class, names.subject, names.student, grade = was.Value.Item2 }));
                work.Commit();
                return Result.Success(0L);
            }

            if (was is { } same && same.Item2 == shown)
            {
                return Result.Success(same.Item3);
            }

            long id;
            long next;

            if (was is null)
            {
                id = Insert(
                    unit,
                    """
                    INSERT INTO activity_grade (exam_id, enrolment_id, class_subject_id, grade, created_at, created_by)
                    VALUES (@examId, @enrolmentId, @classSubjectId, @grade, @now, @user) RETURNING id;
                    """,
                    new { examId, enrolmentId, classSubjectId, grade = shown, now = Now(), user = user.Id });
                next = Born(unit, "activity_grade", id);
            }
            else
            {
                id = was.Value.Item1;
                Execute(
                    unit,
                    "UPDATE activity_grade SET grade = @grade, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @id;",
                    new { id, grade = shown, now = Now(), user = user.Id });
                next = was.Value.Item3 + 1;
            }

            work.History.Add(user, new HistoryEntry(
                was is null ? "ADD" : "EDIT", "activity_grade", id,
                OldValues: was is null ? null : new { names.exam, names.@class, names.subject, names.student, grade = was.Value.Item2 },
                NewValues: new { names.exam, names.@class, names.subject, names.student, grade = shown }));
            work.Commit();
            return Result.Success(next);
        });
    }

    public Result<RemarkSheet> ReadRemarks(long examId, long sectionId, long? teacherUserId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        if (Check(unit, teacherUserId, sectionId, null, null, remarks: true) is { } refused)
        {
            return Result.Failure<RemarkSheet>(refused);
        }

        if (ExamSection(unit, examId, sectionId) is not { } info)
        {
            return Refuse<RemarkSheet>(NotYours);
        }

        var rows = Query<(long Id, long? Roll, string Name, string? Remark, long Version)>(
                unit,
                """
                SELECT e.id, e.roll_no, s.full_name, r.remark, ifnull(r.row_version, 0)
                FROM enrolment e JOIN student s ON s.id = e.student_id
                LEFT JOIN report_remark r ON r.enrolment_id = e.id AND r.exam_id = @examId
                WHERE e.class_section_id = @sectionId AND (e.left_on IS NULL OR r.id IS NOT NULL) AND (s.status = 'ACTIVE' OR r.id IS NOT NULL)
                ORDER BY e.roll_no IS NULL, e.roll_no, s.full_name COLLATE NOCASE, e.id;
                """,
                new { examId, sectionId })
            .Select(row => new RemarkRow(row.Id, row.Roll is { } roll ? (int)roll : null, row.Name, row.Remark, row.Version))
            .ToList();

        return Result.Success(new RemarkSheet(info.Exam, info.Section, info.Locked, rows));
    });

    public Result<long> SaveRemark(long examId, long sectionId, long enrolmentId, long version, string? remark, long? teacherUserId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Check(unit, teacherUserId, sectionId, null, null, remarks: true) is { } refused)
            {
                return Result.Failure<long>(refused);
            }

            if (ExamSection(unit, examId, sectionId) is not { } info)
            {
                return Refuse(NotYours);
            }

            if (info.Locked)
            {
                return Refuse(Finalised);
            }

            var name = Query<string>(
                unit, "SELECT s.full_name FROM enrolment e JOIN student s ON s.id = e.student_id WHERE e.id = @enrolmentId AND e.class_section_id = @sectionId;",
                new { enrolmentId, sectionId }).FirstOrDefault();

            if (name is null)
            {
                return Refuse(NoStudent);
            }

            var was = Query<(long Id, string Remark, long Version)>(
                    unit, "SELECT id, remark, row_version FROM report_remark WHERE exam_id = @examId AND enrolment_id = @enrolmentId;", new { examId, enrolmentId })
                .Select(row => ((long, string, long)?)row)
                .FirstOrDefault();

            if ((was?.Item3 ?? 0) != version)
            {
                return Refuse(ConcurrentChange.Message);
            }

            if (remark is null)
            {
                if (was is null)
                {
                    return Result.Success(0L);
                }

                Execute(unit, "DELETE FROM report_remark WHERE id = @id;", new { id = was.Value.Item1 });
                work.History.Add(user, new HistoryEntry("REMOVE", "report_remark", was.Value.Item1, OldValues: new { exam = info.Exam, student = name, remark = was.Value.Item2 }));
                work.Commit();
                return Result.Success(0L);
            }

            if (was is { } same && same.Item2 == remark)
            {
                return Result.Success(same.Item3);
            }

            long id;
            long next;

            if (was is null)
            {
                id = Insert(
                    unit,
                    "INSERT INTO report_remark (exam_id, enrolment_id, remark, created_at, created_by) VALUES (@examId, @enrolmentId, @remark, @now, @user) RETURNING id;",
                    new { examId, enrolmentId, remark, now = Now(), user = user.Id });
                next = Born(unit, "report_remark", id);
            }
            else
            {
                id = was.Value.Item1;
                Execute(
                    unit,
                    "UPDATE report_remark SET remark = @remark, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @id;",
                    new { id, remark, now = Now(), user = user.Id });
                next = was.Value.Item3 + 1;
            }

            work.History.Add(user, new HistoryEntry(
                was is null ? "ADD" : "EDIT", "report_remark", id,
                OldValues: was is null ? null : new { exam = info.Exam, student = name, remark = was.Value.Item2 },
                NewValues: new { exam = info.Exam, student = name, remark }));
            work.Commit();
            return Result.Success(next);
        });
    }

    // For an optional subject only the students who chose it are listed (student_subject, TBL-24).
    private const string OptionalFilter =
        "(NOT EXISTS (SELECT 1 FROM class_subject z WHERE z.id = @classSubject AND z.is_optional = 1) " +
        "OR EXISTS (SELECT 1 FROM student_subject y WHERE y.enrolment_id = e.id AND y.class_subject_id = @classSubject))";

    /// <summary>The refusal if a teacher may not use this section and subject, or null. The exam paper must belong to the section's class.</summary>
    private static AppError? Check(UnitOfWork unit, long? teacherUserId, long sectionId, long? classSubjectId, long? examSubjectId, bool remarks = false)
    {
        if (teacherUserId is null)
        {
            return examSubjectId is { } office && Paper(unit, office, sectionId) is null ? new AppError(AppErrorKind.Rule, NotYours) : null;
        }

        if (!unit.Settings.Get(Settings.TeacherLogins))
        {
            return TeacherScope.Off();
        }

        long? subjectId = null;

        if (examSubjectId is { } paper)
        {
            if (Paper(unit, paper, sectionId) is not { } found)
            {
                return new AppError(AppErrorKind.Permission, NotYours);
            }

            classSubjectId = found.ClassSubject;
        }

        if (classSubjectId is { } chosen)
        {
            subjectId = Query<long?>(unit, "SELECT subject_id FROM class_subject WHERE id = @chosen;", new { chosen }).FirstOrDefault();
        }

        var allowed = Query<long>(
            unit,
            """
            SELECT count(*) FROM app_user u JOIN class_section o ON o.id = @sectionId
            WHERE u.id = @teacher AND u.staff_id IS NOT NULL AND (
                (@remarks = 1 AND (o.class_teacher_id = u.staff_id OR EXISTS (SELECT 1 FROM section_teacher q WHERE q.class_section_id = o.id AND q.staff_id = u.staff_id)))
                OR (@remarks = 0 AND @examSubject IS NULL AND o.class_teacher_id = u.staff_id)
                OR (@subject IS NOT NULL AND EXISTS (SELECT 1 FROM section_teacher q WHERE q.class_section_id = o.id AND q.staff_id = u.staff_id AND q.subject_id = @subject)));
            """,
            new { teacher = teacherUserId, sectionId, remarks = remarks ? 1 : 0, subject = subjectId, examSubject = examSubjectId }).First();

        return allowed > 0 ? null : new AppError(AppErrorKind.Permission, NotYours);
    }

    private static (string Exam, string Section, string Subject, int MaxX100, bool Locked, long ClassSubject)? Paper(UnitOfWork unit, long examSubjectId, long sectionId) =>
        Query<(string Exam, string Section, string Subject, long Max, long Locked, long ClassSubject)>(
                unit,
                $"""
                SELECT e.name, {ClassName}, b.name, s.max_marks_x100, {SectionLocked}, s.class_subject_id
                FROM exam_subject s JOIN exam_class k ON k.id = s.exam_class_id JOIN exam e ON e.id = k.exam_id
                JOIN academic_year w ON w.id = e.academic_year_id AND w.is_current = 1
                JOIN class_section o ON o.id = @sectionId AND o.academic_year_id = w.id AND o.class_level_id = k.class_level_id AND ifnull(o.stream_id, 0) = ifnull(k.stream_id, 0)
                JOIN class_level l ON l.id = o.class_level_id LEFT JOIN stream t ON t.id = o.stream_id
                JOIN class_subject c ON c.id = s.class_subject_id JOIN subject b ON b.id = c.subject_id
                WHERE s.id = @examSubjectId;
                """,
                new { examSubjectId, sectionId })
            .Select(row => ((string, string, string, int, bool, long)?)(row.Exam, row.Section, row.Subject, (int)row.Max, row.Locked == 1, row.ClassSubject))
            .FirstOrDefault();

    private static (string Exam, string Section, string Subject, bool Locked)? Activity(UnitOfWork unit, long examId, long classSubjectId, long sectionId) =>
        Query<(string Exam, string Section, string Subject, long Locked)>(
                unit,
                $"""
                SELECT e.name, {ClassName}, b.name, {SectionLocked}
                FROM exam e JOIN academic_year w ON w.id = e.academic_year_id AND w.is_current = 1
                JOIN class_section o ON o.id = @sectionId AND o.academic_year_id = w.id
                JOIN exam_class k ON k.exam_id = e.id AND k.class_level_id = o.class_level_id AND ifnull(k.stream_id, 0) = ifnull(o.stream_id, 0)
                JOIN class_level l ON l.id = o.class_level_id LEFT JOIN stream t ON t.id = o.stream_id
                JOIN class_subject c ON c.id = @classSubjectId AND c.academic_year_id = w.id AND c.class_level_id = o.class_level_id AND ifnull(c.stream_id, 0) = ifnull(o.stream_id, 0)
                JOIN subject b ON b.id = c.subject_id AND b.kind = 'ACTIVITY'
                WHERE e.id = @examId;
                """,
                new { examId, classSubjectId, sectionId })
            .Select(row => ((string, string, string, bool)?)(row.Exam, row.Section, row.Subject, row.Locked == 1))
            .FirstOrDefault();

    private static (string Exam, string Section, bool Locked)? ExamSection(UnitOfWork unit, long examId, long sectionId) =>
        Query<(string Exam, string Section, long Locked)>(
                unit,
                $"""
                SELECT e.name, {ClassName}, {SectionLocked}
                FROM exam e JOIN academic_year w ON w.id = e.academic_year_id AND w.is_current = 1
                JOIN class_section o ON o.id = @sectionId AND o.academic_year_id = w.id
                JOIN exam_class k ON k.exam_id = e.id AND k.class_level_id = o.class_level_id AND ifnull(k.stream_id, 0) = ifnull(o.stream_id, 0)
                JOIN class_level l ON l.id = o.class_level_id LEFT JOIN stream t ON t.id = o.stream_id
                WHERE e.id = @examId;
                """,
                new { examId, sectionId })
            .Select(row => ((string, string, bool)?)(row.Exam, row.Section, row.Locked == 1))
            .FirstOrDefault();

    private static MarkStatus StatusOf(string? status) => status switch
    {
        "SCORED" => MarkStatus.Scored,
        "ABSENT" => MarkStatus.Absent,
        "MEDICAL" => MarkStatus.Medical,
        "RETEST" => MarkStatus.Retest,
        _ => MarkStatus.NotEntered,
    };

    private static (string Marks, string Grace) Text(MarkEntry entry) => (
        entry.Status switch
        {
            MarkStatus.Scored => SaveMarkAction.Format(entry.MarksX100 ?? 0),
            MarkStatus.Absent => "Absent",
            MarkStatus.Medical => "Medical",
            MarkStatus.Retest => $"Retest {SaveMarkAction.Format(entry.MarksX100 ?? 0)}",
            _ => "Not entered",
        },
        entry.GraceX100 > 0 ? SaveMarkAction.Format(entry.GraceX100) : "None");

    private static Result<long> Refuse(string message) => Result.Failure<long>(new AppError(AppErrorKind.Rule, message));

    private static Result<T> Refuse<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Rule, message));

    private static IEnumerable<T> Query<T>(UnitOfWork unit, string sql, object? values = null) =>
        unit.Connection.Query<T>(sql, values, unit.Transaction);

    private static void Execute(UnitOfWork unit, string sql, object values)
    {
        unit.EnsureOpen();
        unit.Connection.Execute(sql, values, unit.Transaction);
    }

    // A line that is cleared is deleted, and a new line may get the same id. Its version starts above everything that happened to
    // that id, so a window that saw the old line cannot write over the new one (BUG-355). Each change is one history row.
    private static long Born(UnitOfWork unit, string entity, long id)
    {
        var version = Query<long>(unit, "SELECT count(*) FROM audit_log WHERE entity = @entity AND entity_id = @id;", new { entity, id }).Single() + 1;

        if (version != 1)
        {
            Execute(unit, $"UPDATE {entity} SET row_version = @version WHERE id = @id;", new { version, id });
        }

        return version;
    }

    private static long Insert(UnitOfWork unit, string sql, object values)
    {
        unit.EnsureOpen();
        return unit.Connection.ExecuteScalar<long>(sql, values, unit.Transaction);
    }

    private string Now() => clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
