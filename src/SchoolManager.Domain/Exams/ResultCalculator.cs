using System.Numerics;

namespace SchoolManager.Domain.Exams;

/// <summary>What a student has in one paper (RULE-10). A blank is not entered.</summary>
public enum PaperStatus
{
    NotEntered,
    Scored,
    Absent,
    Medical,
    Retest,
}

/// <param name="MarksX100">Marks in hundredths, so 80.5 is 8050. Zero for Absent.</param>
/// <param name="GraceX100">Grace marks in hundredths, added to the marks.</param>
public sealed record PaperMark(PaperStatus Status, int MarksX100 = 0, int GraceX100 = 0);

/// <summary>One paper of a subject: the exam's share of the class result, its maximum, and the student's mark.</summary>
public sealed record PaperInput(string Exam, int SharePercent, int MaxX100, PaperMark Mark);

public sealed record SubjectInput(string Subject, IReadOnlyList<PaperInput> Papers);

public enum ResultOutcome
{
    Pass,
    Fail,
    NoResult,
}

public enum ResultSuggestion
{
    Promote,
    Repeat,
    PrincipalToDecide,
}

/// <param name="PercentX100">The paper alone, to two decimals half up. Null for a medical paper, which is left out.</param>
public sealed record PaperResult(
    string Exam, int SharePercent, int MaxX100, PaperStatus Status, int MarksX100, int GraceX100, int? PercentX100, bool Counted);

/// <param name="PercentX100">Null if every paper of the subject was left out.</param>
/// <param name="Passed">Null if the subject has no result.</param>
public sealed record SubjectResult(string Subject, int? PercentX100, bool? Passed, IReadOnlyList<PaperResult> Papers);

/// <param name="Missing">The papers with no mark, such as "Maths in Half-yearly". Not empty means nothing was worked out.</param>
public sealed record ResultOutput(
    int? PercentX100, string? Grade, ResultOutcome Outcome, ResultSuggestion Suggestion, int PassX100,
    IReadOnlyList<SubjectResult> Subjects, IReadOnlyList<string> Missing);

/// <summary>
/// Working out a result, step by step as in RULE-10 and RULE-34, with whole numbers only. Percentages are held in hundredths
/// (6600 is 66.00%) and rounded half up at each subject and at the overall result.
/// </summary>
public static class ResultCalculator
{
    /// <summary>
    /// 1. Each paper is (marks + grace) / maximum, and Absent counts as 0. 2. A subject is the sum of paper x share over the
    /// sum of the shares that counted: medical papers are left out of both sums, and a retest uses its new marks. 3. The
    /// overall result is the average of the subjects, each counting the same. 4. A subject is passed at the pass percentage or
    /// above. 5. If every paper of every subject was left out there is no result, and the principal decides.
    /// </summary>
    public static ResultOutput Work(IEnumerable<SubjectInput> subjects, int passX100, GradeScale grades)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(grades);
        var input = subjects.ToList();
        var missing = input
            .SelectMany(subject => subject.Papers.Where(paper => paper.Mark.Status == PaperStatus.NotEntered)
                .Select(paper => $"{subject.Subject} in {paper.Exam}"))
            .ToList();

        if (missing.Count > 0)
        {
            return new ResultOutput(null, null, ResultOutcome.NoResult, ResultSuggestion.PrincipalToDecide, passX100, [], missing);
        }

        var worked = input.Select(Subject).ToList();
        var counted = worked.Where(subject => subject.PercentX100 is not null).ToList();

        if (counted.Count == 0)
        {
            return new ResultOutput(null, null, ResultOutcome.NoResult, ResultSuggestion.PrincipalToDecide, passX100, worked, []);
        }

        var overall = RoundHalfUp(counted.Aggregate(BigInteger.Zero, (sum, subject) => sum + subject.PercentX100!.Value), counted.Count);
        var passed = counted.All(subject => subject.Passed == true);

        return new ResultOutput(
            overall, grades.For(overall).Grade, passed ? ResultOutcome.Pass : ResultOutcome.Fail,
            passed ? ResultSuggestion.Promote : ResultSuggestion.Repeat, passX100, worked, []);

        SubjectResult Subject(SubjectInput subject)
        {
            var papers = subject.Papers.Where(paper => paper.Mark.Status != PaperStatus.Medical && paper.SharePercent > 0).ToList();
            var results = subject.Papers.Select(paper => new PaperResult(
                paper.Exam, paper.SharePercent, paper.MaxX100, paper.Mark.Status, paper.Mark.MarksX100, paper.Mark.GraceX100,
                paper.Mark.Status == PaperStatus.Medical ? null : RoundHalfUp((BigInteger)Score(paper) * 10000, paper.MaxX100),
                papers.Contains(paper))).ToList();

            if (papers.Count == 0)
            {
                return new SubjectResult(subject.Subject, null, null, results);
            }

            // Every paper over its own maximum, so the sum is exact before the one rounding of the subject.
            var common = papers.Aggregate(BigInteger.One, (all, paper) => all * paper.MaxX100);
            var top = papers.Aggregate(
                BigInteger.Zero, (sum, paper) => sum + (BigInteger)Score(paper) * paper.SharePercent * (common / paper.MaxX100)) * 10000;
            var percent = RoundHalfUp(top, common * papers.Sum(paper => paper.SharePercent));

            return new SubjectResult(subject.Subject, percent, percent >= passX100, results);
        }
    }

    private static int Score(PaperInput paper) =>
        paper.Mark.Status == PaperStatus.Absent ? 0 : paper.Mark.MarksX100 + paper.Mark.GraceX100;

    private static int RoundHalfUp(BigInteger top, BigInteger bottom) => (int)((2 * top + bottom) / (2 * bottom));
}
