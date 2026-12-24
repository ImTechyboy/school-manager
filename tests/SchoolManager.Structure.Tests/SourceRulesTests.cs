using System.Text.RegularExpressions;
using Xunit;

namespace SchoolManager.Structure.Tests;

/// <summary>TEST-003: colours live in the two colour places (DEC-13), and money code never uses fractions.</summary>
public sealed partial class SourceRulesTests
{
    private static readonly string[] MoneyFolders = ["Money", "Fees", "Payroll"];

    private const string DesktopThemeFolder = "src/SchoolManager.Desktop/Theme/";
    private const string PrintThemeFile = "src/SchoolManager.Printing/Common/PrintTheme.cs";

    [Fact]
    public void No_hex_colour_outside_the_Desktop_theme_and_PrintTheme()
    {
        var problems = HexColourProblems(Repository.Root);

        Assert.True(problems.Length == 0, string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [InlineData("src/SchoolManager.Desktop/Theme/Colors.Light.xaml", true)]
    [InlineData("src/SchoolManager.Printing/Common/PrintTheme.cs", true)]
    [InlineData("src/SchoolManager.Printing/Common/PrinterService.cs", false)]
    [InlineData("src/SchoolManager.Printing/Receipts/ReceiptA4.cs", false)]
    [InlineData("src/SchoolManager.Printing/Receipts/PrintTheme.cs", false)]
    [InlineData("src/SchoolManager.Printing/Theme/Colors.cs", false)]
    public void Hex_colour_is_accepted_only_in_the_colour_places(string path, bool accepted)
    {
        var root = Directory.CreateTempSubdirectory("colour-rule-").FullName;

        try
        {
            var file = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "\"#112233\"");

            Assert.Equal(accepted, HexColourProblems(root).Length == 0);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void No_double_float_or_decimal_in_money_code()
    {
        var problems = Repository.SourceFiles(".cs")
            .Where(file => MoneyFolders.Any(folder => IsUnder(file, folder)))
            .SelectMany(file => Matches(Repository.Root, file, FractionType()))
            .ToArray();

        Assert.True(problems.Length == 0, string.Join(Environment.NewLine, problems));
    }

    private static string[] HexColourProblems(string root) =>
        Repository.SourceFilesUnder(root, ".cs", ".xaml")
            .Where(file => !MayHoldColours(Path.GetRelativePath(root, file).Replace('\\', '/')))
            .SelectMany(file => Matches(root, file, HexColour()))
            .ToArray();

    private static bool MayHoldColours(string relativePath) =>
        relativePath.StartsWith(DesktopThemeFolder, StringComparison.Ordinal)
        || relativePath.Equals(PrintThemeFile, StringComparison.Ordinal);

    private static bool IsUnder(string file, string folder) =>
        Path.GetRelativePath(Repository.Root, file)
            .Split(Path.DirectorySeparatorChar)
            .SkipLast(1)
            .Contains(folder, StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<string> Matches(string root, string file, Regex rule)
    {
        var lineNumber = 0;

        foreach (var line in File.ReadLines(file))
        {
            lineNumber++;
            var match = rule.Match(line);

            if (match.Success)
            {
                yield return $"{Path.GetRelativePath(root, file)}:{lineNumber} has '{match.Value}'";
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
