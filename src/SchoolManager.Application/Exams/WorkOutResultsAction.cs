using System.Globalization;
using System.Text.Json;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Exams;

namespace SchoolManager.Application.Exams;

/// <summary>One student of a class with every paper that counts for them, ready for <see cref="ResultCalculator"/>.</summary>
public sealed record StudentPapers(long EnrolmentId, int? RollNo, string Name, IReadOnlyList<SubjectInput> Subjects);

/// <summary>What the working out of a class needs: the pass line, the grades and each student's papers.</summary>
public sealed record ResultInputs(string Section, int PassX100, IReadOnlyList<GradeBand> Grades, IReadOnlyList<StudentPapers> Students)
{
    /// <summary>The students of the class with no report card remark in the last exam. Remarks are locked with the results (Issue 247).</summary>
    public int NoRemark { get; init; }
}

/// <summary>A student's worked result, with the working that explains it (TBL-60).</summary>
public sealed record WorkedResult(long EnrolmentId, string Name, ResultOutput Output, string DetailJson);

/// <summary>Reads what a class needs for its results and saves the worked results (TBL-60). One save is one transaction.</summary>
public interface IResultsStore
{
    Result<ResultInputs> ReadInputs(long sectionId);

    /// <summary>Gives the number of students whose result changed. Refuses when the results of the class are finalised.</summary>
    Result<int> SaveResults(long sectionId, IReadOnlyList<WorkedResult> results, CurrentUser user);

    /// <summary>The classes with an exam, for the results page.</summary>
    Result<IReadOnlyList<ResultClass>> Classes();

    /// <summary>What is saved for a class besides the working: decisions, unpaid fees, whether it is finalised, and the shares check.</summary>
    Result<SavedResults> ReadSaved(long sectionId);

    /// <summary>Saves the principal's decision of one student (null takes it back). A reason is needed if it differs from the suggestion.</summary>
    Result Decide(long sectionId, long enrolmentId, string? decision, string? reason, CurrentUser user);

    /// <summary>Finalises the class and locks its marks. The checks are in <see cref="FinaliseResultsAction"/>.</summary>
    Result Finalise(long sectionId, CurrentUser user);

    Result Unlock(long sectionId, string reason, CurrentUser user);
}

public sealed record ResultClass(long SectionId, string Name);

/// <param name="Decision">PROMOTE or REPEAT, or null.</param>
/// <param name="SavedSuggestion">The suggestion saved with the result: a decision made against an older one is asked for again.</param>
/// <param name="Saved">What was saved with the result, or null if it was never worked out. A finalised class shows this.</param>
public sealed record SavedDecision(string? Decision, string? Reason, long UnpaidPaise, string? SavedSuggestion = null, ResultOutput? Saved = null, IReadOnlyList<GradeBand>? Scale = null);

/// <param name="SharesProblem">"Class 8 shares total 90%. They must total 100% before results are finalised.", or null if they total 100.</param>
public sealed record SavedResults(string Section, bool Finalised, string? SharesProblem, IReadOnlyDictionary<long, SavedDecision> Students);

/// <summary>
/// Works out the results of a class by RULE-10 and RULE-34 and saves them with the full working in <c>detail_json</c>, so a report card
/// can always be explained. Only the principal does this (REQ-52). Nothing is finalised here.
/// </summary>
public sealed class WorkOutResultsAction(IResultsStore store) : IAction
{
    public static Permission Permission => new(Area.FinalResults, Verb.Approve);

    public const string NoStudents = "This class has no students.";

    public const string NoExams = "No exam with marks is set up for this class yet.";

    public static string Percent(int percentX100) => (percentX100 / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    /// <param name="onlyEnrolmentId">When given, only this student's result is saved; the others keep what was saved before.</param>
    public async Task<Result<int>> RunAsync(CurrentUser user, long sectionId, long? onlyEnrolmentId = null)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<int>(allowed.Error!);
        }

        return await Task.Run(() =>
        {
            var read = store.ReadInputs(sectionId);

            if (!read.IsSuccess)
            {
                return Result.Failure<int>(read.Error!);
            }

            var inputs = read.Value;

            if (inputs.Students.Count == 0)
            {
                return Result.Failure<int>(new AppError(AppErrorKind.Rule, NoStudents));
            }

            if (inputs.Students.All(student => student.Subjects.Count == 0))
            {
                return Result.Failure<int>(new AppError(AppErrorKind.Rule, NoExams));
            }

            var worked = WorkOut(inputs);

            if (onlyEnrolmentId is { } only)
            {
                worked = [.. worked.Where(result => result.EnrolmentId == only)];
            }

            return store.SaveResults(sectionId, worked, user);
        });
    }

    /// <summary>Every student of the class worked out, in the order of the class.</summary>
    public static List<WorkedResult> WorkOut(ResultInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var grades = GradeScale.Of(inputs.Grades);

        return [.. inputs.Students.Select(student =>
        {
            var output = ResultCalculator.Work(student.Subjects, inputs.PassX100, grades);

            return new WorkedResult(student.EnrolmentId, student.Name, output, Detail(output, inputs.Grades));
        })];
    }

    /// <summary>The working of one result, as saved: every subject with its papers, the overall figures and what is missing.</summary>
    public static string Detail(ResultOutput output, IReadOnlyList<GradeBand>? scale = null)
    {
        ArgumentNullException.ThrowIfNull(output);

        return JsonSerializer.Serialize(new
        {
            passX100 = output.PassX100,
            percentX100 = output.PercentX100,
            grade = output.Grade,
            outcome = output.Outcome.ToString(),
            suggestion = output.Suggestion.ToString(),
            missing = output.Missing,
            scale = scale?.Select(band => new { grade = band.Grade, minimumX100 = band.MinimumX100 }),
            subjects = output.Subjects.Select(subject => new
            {
                subject = subject.Subject,
                percentX100 = subject.PercentX100,
                passed = subject.Passed,
                papers = subject.Papers.Select(paper => new
                {
                    exam = paper.Exam,
                    share = paper.SharePercent,
                    maxX100 = paper.MaxX100,
                    status = paper.Status.ToString(),
                    marksX100 = paper.MarksX100,
                    graceX100 = paper.GraceX100,
                    percentX100 = paper.PercentX100,
                    counted = paper.Counted,
                }),
            }),
        });
    }
}
