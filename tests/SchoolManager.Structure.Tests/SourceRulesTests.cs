using System.Text.RegularExpressions;
using Xunit;

namespace SchoolManager.Structure.Tests;

/// <summary>TEST-003: colours live in Theme/, and money code never uses fractions.</summary>
public sealed partial class SourceRulesTests
{
    private static readonly string[] MoneyFolders = ["Money", "Fees", "Payroll"];

    [Fact]
    public void No_hex_colour_outside_the_Theme_folder()
    {
        var problems = Repository.SourceFiles(".cs", ".xaml")
            .Where(file => !IsUnder(file, "Theme"))
            .SelectMany(file => Matches(file, HexColour()))
            .ToArray();

        Assert.True(problems.Length == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void No_double_float_or_decimal_in_money_code()
    {
        var problems = Repository.SourceFiles(".cs")
            .Where(file => MoneyFolders.Any(folder => IsUnder(file, folder)))
            .SelectMany(file => Matches(file, FractionType()))
            .ToArray();

        Assert.True(problems.Length == 0, string.Join(Environment.NewLine, problems));
    }

    private static bool IsUnder(string file, string folder) =>
        Path.GetRelativePath(Repository.Root, file)
            .Split(Path.DirectorySeparatorChar)
            .SkipLast(1)
            .Contains(folder, StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<string> Matches(string file, Regex rule)
    {
        var lineNumber = 0;

        foreach (var line in File.ReadLines(file))
        {
            lineNumber++;
            var match = rule.Match(line);

            if (match.Success)
            {
                yield return $"{Path.GetRelativePath(Repository.Root, file)}:{lineNumber} has '{match.Value}'";
            }
        }
    }

    // #RGB, #ARGB, #RRGGBB or #AARRGGBB. A leading & is an XML character code, not a colour.
    [GeneratedRegex(@"(?<!&)#(?:[0-9A-Fa-f]{8}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{3,4})(?![0-9A-Za-z_])")]
    private static partial Regex HexColour();

    // Comments are checked too: in money folders these words should not appear at all.
    [GeneratedRegex(@"\b(double|float|decimal|Double|Single|Decimal)\b")]
    private static partial Regex FractionType();
}
