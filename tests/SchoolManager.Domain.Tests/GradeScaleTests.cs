using SchoolManager.Domain.Exams;
using Xunit;

namespace SchoolManager.Domain.Tests;

public sealed class GradeScaleTests
{
    // TEST-154
    [Theory]
    [InlineData(9100, "A1")]
    [InlineData(9099, "A2")]
    [InlineData(3300, "D")]
    [InlineData(3299, "E")]
    [InlineData(0, "E")]
    [InlineData(10000, "A1")]
    public void The_starter_grades_are_found_at_each_edge(int percentX100, string grade)
    {
        Assert.Equal(grade, GradeScale.Of(GradeScale.Starter).For(percentX100).Grade);
    }

    [Fact]
    public void The_starter_grades_are_valid_and_listed_best_first()
    {
        Assert.Null(GradeScale.Check(GradeScale.Starter));
        Assert.Equal(["A1", "A2", "B1", "B2", "C1", "C2", "D", "E"], GradeScale.Of(GradeScale.Starter.Reverse()).Bands.Select(band => band.Grade));
    }

    [Fact]
    public void Overlapping_or_unusable_grades_are_refused()
    {
        Assert.Equal(GradeScale.NoBands, GradeScale.Check([]));
        Assert.Equal(GradeScale.Overlap, GradeScale.Check([new("A", 5000), new("B", 5000), new("C", 0)]));
        Assert.Equal(GradeScale.SameName, GradeScale.Check([new("A", 5000), new("a", 0)]));
        Assert.Equal(GradeScale.NoName, GradeScale.Check([new(" ", 0)]));
        Assert.Equal(GradeScale.NoZero, GradeScale.Check([new("A", 5000), new("B", 100)]));
        Assert.Equal(GradeScale.OutOfRange, GradeScale.Check([new("A", 10001), new("B", 0)]));
        Assert.Throws<ArgumentException>(() => GradeScale.Of([new("A", 5000)]));
    }
}
