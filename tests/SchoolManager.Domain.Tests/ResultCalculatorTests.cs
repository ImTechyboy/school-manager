using SchoolManager.Domain.Exams;
using Xunit;

namespace SchoolManager.Domain.Tests;

/// <summary>TEST-157, TEST-158, TEST-159 and TEST-160, and the edge cases of TASK-063.</summary>
public sealed class ResultCalculatorTests
{
    private static readonly GradeScale Grades = GradeScale.Of(GradeScale.Starter);

    private static PaperMark Scored(int marksX100, int graceX100 = 0) => new(PaperStatus.Scored, marksX100, graceX100);

    private static PaperInput Paper(string exam, int share, int max, PaperMark mark) => new(exam, share, max, mark);

    private static ResultOutput Work(params SubjectInput[] subjects) => ResultCalculator.Work(subjects, 3300, Grades);

    private static SubjectInput Maths(PaperMark first, PaperMark second) =>
        new("Maths", [Paper("Half-yearly", 40, 10000, first), Paper("Final", 60, 10000, second)]);

    // TEST-157
    [Fact]
    public void A_40_percent_share_at_60_and_a_60_percent_share_at_70_is_66()
    {
        var result = Work(Maths(Scored(6000), Scored(7000)));

        Assert.Equal(6600, result.PercentX100);
        Assert.Equal((ResultOutcome.Pass, ResultSuggestion.Promote, "B2"), (result.Outcome, result.Suggestion, result.Grade));
        Assert.Equal(6600, result.Subjects.Single().PercentX100);
    }

    // TEST-158
    [Fact]
    public void The_same_with_the_first_exam_medical_is_70()
    {
        var result = Work(Maths(new PaperMark(PaperStatus.Medical), Scored(7000)));

        Assert.Equal(7000, result.PercentX100);
        Assert.Equal([false, true], result.Subjects.Single().Papers.Select(paper => paper.Counted));
        Assert.Null(result.Subjects.Single().Papers[0].PercentX100);
    }

    // TEST-159
    [Fact]
    public void Every_paper_medical_gives_no_result_and_the_principal_decides()
    {
        var medical = new PaperMark(PaperStatus.Medical);
        var result = Work(Maths(medical, medical), new SubjectInput("Hindi", [Paper("Final", 100, 10000, medical)]));

        Assert.Null(result.PercentX100);
        Assert.Equal((ResultOutcome.NoResult, ResultSuggestion.PrincipalToDecide, null), (result.Outcome, result.Suggestion, result.Grade));
    }

    // TEST-160
    [Theory]
    [InlineData(3299, ResultOutcome.Fail, "E")]
    [InlineData(3300, ResultOutcome.Pass, "D")]
    public void The_pass_line_is_33_and_32_99_fails(int marksX100, ResultOutcome outcome, string grade)
    {
        var result = Work(new SubjectInput("Maths", [Paper("Final", 100, 10000, Scored(marksX100))]));

        Assert.Equal((marksX100, outcome, grade), (result.PercentX100, result.Outcome, result.Grade));
    }

    [Fact]
    public void A_subject_medical_in_every_exam_is_left_out_and_the_others_decide()
    {
        var medical = new PaperMark(PaperStatus.Medical);
        var result = Work(Maths(medical, medical), new SubjectInput("Hindi", [Paper("Final", 100, 10000, Scored(8000))]));

        Assert.Equal(8000, result.PercentX100);
        Assert.Null(result.Subjects[0].PercentX100);
        Assert.Null(result.Subjects[0].Passed);
        Assert.Equal(ResultOutcome.Pass, result.Outcome);
    }

    [Fact]
    public void Absent_counts_as_zero_and_absent_in_everything_fails_with_the_lowest_grade()
    {
        var absent = new PaperMark(PaperStatus.Absent);
        var result = Work(Maths(absent, absent));

        Assert.Equal((0, ResultOutcome.Fail, ResultSuggestion.Repeat, "E"), (result.PercentX100, result.Outcome, result.Suggestion, result.Grade));
        Assert.All(result.Subjects.Single().Papers, paper => Assert.Equal(0, paper.PercentX100));
    }

    [Fact]
    public void Grace_marks_count_and_at_the_pass_line_they_pass()
    {
        // 31 and 2 grace out of 100 is exactly 33.
        var result = Work(new SubjectInput("Maths", [Paper("Final", 100, 10000, Scored(3100, 200))]));

        Assert.Equal((3300, ResultOutcome.Pass), (result.PercentX100, result.Outcome));
    }

    [Fact]
    public void A_retest_uses_its_new_marks()
    {
        var result = Work(Maths(new PaperMark(PaperStatus.Retest, 5000), Scored(7000)));

        Assert.Equal(6200, result.PercentX100);
    }

    [Fact]
    public void Different_maximums_are_scaled_and_rounded_half_up_at_the_subject_and_at_the_overall_result()
    {
        // 80 of 80 in a 40% exam and 50 of 100 in a 60% exam: 0.4 x 100 + 0.6 x 50 = 70.
        var scaled = Work(new SubjectInput("Maths", [Paper("A", 40, 8000, Scored(8000)), Paper("B", 60, 10000, Scored(5000))]));
        Assert.Equal(7000, scaled.PercentX100);

        // 1/3 and 2/3 of 100 with shares 50 and 50 is 50.00. 66.665 rounds up to 66.67 (the half goes up).
        var half = Work(new SubjectInput("Maths", [Paper("A", 100, 20000, Scored(13333))]));
        Assert.Equal(6667, half.PercentX100);
        Assert.Equal(6666, Work(new SubjectInput("Maths", [Paper("A", 100, 30000, Scored(19999))])).PercentX100);

        // Two subjects at 66.67 and 50.00: the overall result is the average of the rounded subjects, 58.335 up to 58.34.
        var overall = Work(
            new SubjectInput("Maths", [Paper("A", 100, 20000, Scored(13333))]),
            new SubjectInput("Hindi", [Paper("A", 100, 10000, Scored(5000))]));
        Assert.Equal(5834, overall.PercentX100);
    }

    [Fact]
    public void A_mark_that_is_not_entered_gives_no_working_and_names_the_paper()
    {
        var result = Work(Maths(Scored(6000), new PaperMark(PaperStatus.NotEntered)));

        Assert.Equal(["Maths in Final"], result.Missing);
        Assert.Null(result.PercentX100);
        Assert.Empty(result.Subjects);
    }

    [Fact]
    public void An_optional_subject_counts_only_when_it_is_in_the_list()
    {
        var without = Work(new SubjectInput("Maths", [Paper("Final", 100, 10000, Scored(6000))]));
        var with = Work(
            new SubjectInput("Maths", [Paper("Final", 100, 10000, Scored(6000))]),
            new SubjectInput("Sanskrit", [Paper("Final", 100, 10000, Scored(8000))]));

        Assert.Equal((6000, 7000), (without.PercentX100, with.PercentX100));
    }
}
