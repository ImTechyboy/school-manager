namespace SchoolManager.Domain.Exams;

/// <summary>One grade and the lowest percentage that earns it, in hundredths of a percent (TBL-53).</summary>
public sealed record GradeBand(string Grade, int MinimumX100, string? Remark = null);

/// <summary>
/// The grades of a school (RULE-34). Each band's number is the lowest percentage for that grade. The starter grades are
/// A1 91, A2 81, B1 71, B2 61, C1 51, C2 41, D 33 and E 0.
/// </summary>
public sealed class GradeScale
{
    public const string NoBands = "Add at least one grade.";
    public const string NoZero = "The lowest grade must start at 0, so every mark has a grade.";
    public const string Overlap = "Two grades start at the same percentage. Each grade needs its own starting percentage.";
    public const string SameName = "Two grades have the same name.";
    public const string NoName = "Every grade needs a name.";
    public const string OutOfRange = "A grade must start between 0 and 100.";

    private readonly IReadOnlyList<GradeBand> _bands;

    private GradeScale(IReadOnlyList<GradeBand> bands) => _bands = bands;

    /// <summary>The bands, best grade first.</summary>
    public IReadOnlyList<GradeBand> Bands => _bands;

    /// <summary>The starter grades.</summary>
    public static IReadOnlyList<GradeBand> Starter { get; } =
    [
        new("A1", 9100), new("A2", 8100), new("B1", 7100), new("B2", 6100), new("C1", 5100), new("C2", 4100), new("D", 3300), new("E", 0),
    ];

    /// <summary>What is wrong with these bands, or null if they can be saved. Overlapping grades are refused here.</summary>
    public static string? Check(IEnumerable<GradeBand> bands)
    {
        ArgumentNullException.ThrowIfNull(bands);
        var list = bands.ToList();

        if (list.Count == 0)
        {
            return NoBands;
        }

        if (list.Any(band => string.IsNullOrWhiteSpace(band.Grade)))
        {
            return NoName;
        }

        if (list.Any(band => band.MinimumX100 is < 0 or > 10000))
        {
            return OutOfRange;
        }

        if (list.Select(band => band.Grade.Trim().ToUpperInvariant()).Distinct().Count() != list.Count)
        {
            return SameName;
        }

        if (list.Select(band => band.MinimumX100).Distinct().Count() != list.Count)
        {
            return Overlap;
        }

        return list.Any(band => band.MinimumX100 == 0) ? null : NoZero;
    }

    /// <exception cref="ArgumentException">The bands are not valid. Call <see cref="Check"/> first.</exception>
    public static GradeScale Of(IEnumerable<GradeBand> bands)
    {
        var list = bands.ToList();

        return Check(list) is { } problem
            ? throw new ArgumentException(problem, nameof(bands))
            : new GradeScale([.. list.OrderByDescending(band => band.MinimumX100)]);
    }

    /// <summary>The grade of a percentage in hundredths, such as 9099 for 90.99.</summary>
    public GradeBand For(int percentX100)
    {
        var clamped = Math.Clamp(percentX100, 0, 10000);

        return _bands.First(band => clamped >= band.MinimumX100);
    }
}
