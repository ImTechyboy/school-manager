using System.Text.RegularExpressions;
using Xunit;

namespace SchoolManager.Structure.Tests;

/// <summary>TEST-003: colours live in the two colour places (DEC-13), and money code never uses fractions.</summary>
public sealed partial class SourceRulesTests
{
    private static readonly string[] MoneyFolders = ["Money", "Fees", "Payroll", "DailyBook", "Transport"];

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

    [Theory]
    [InlineData("\"#FF0000\"", false)]
    [InlineData("\"#1001\"", false)]
    [InlineData("<Color>#000000</Color>", false)]
    [InlineData("Value=\"0 0 #FF000000\"", false)]
    [InlineData("\"Receipt #1001\"", true)]
    [InlineData("<TextBlock Text=\"Receipt #000123\" />", true)]
    [InlineData("// Fixes issue #1234", true)]
    [InlineData("&#160;", true)]
    public void Hex_colour_rule_tells_colours_from_ordinary_numbers(string line, bool accepted) =>
        Assert.Equal(accepted, !HexColour().IsMatch(line));

    [Fact]
    public void No_double_float_or_decimal_in_money_code()
    {
        var problems = MoneyProblems(Repository.Root);

        Assert.True(problems.Length == 0, string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [InlineData("var gst = amount * 1.18;")]
    [InlineData("var half = .5;")]
    [InlineData("var big = 1e3;")]
    [InlineData("var rate = 18m;")]
    [InlineData("var rate = 2f;")]
    [InlineData("var rate = 2d;")]
    [InlineData("var x = Convert.ToDouble(paise);")]
    [InlineData("var x = System.Convert.ToSingle(paise);")]
    [InlineData("var x = Convert.ToDecimal(paise);")]
    [InlineData("var text = $\"Total {paise * 1.18}\";")]
    public void Money_code_has_no_fraction_literals_or_conversions(string line)
    {
        foreach (var folder in MoneyFolders)
        {
            Assert.NotEmpty(MoneyProblemsFor(folder, line));
        }
    }

    [Theory]
    [InlineData("var one = items.Single();")]
    [InlineData("var one = items.Single<int>();")]
    [InlineData("var one = items\n    .Single(x => x > 0);")]
    [InlineData("var one = Enumerable.Single(items);")]
    [InlineData("// GST is 1.18 times the base, never a double")]
    [InlineData("/* see section 4.2 */")]
    [InlineData("var note = \"Version 1.5 has no float\";")]
    [InlineData("var note = @\"C:\\1.5\\\"\"2.5\"\"\";")]
    [InlineData("var note = \"\"\"\n    rate \"1.5\"\n    \"\"\";")]
    [InlineData("var note = $\"{paise:0.00}\";")]
    [InlineData("var paise = 0x1F + 1_000L; var last = items[..5];")]
    public void Money_rule_accepts_ordinary_code(string line) =>
        Assert.Empty(MoneyProblemsFor("Fees", line));

    [Theory]
    [InlineData("System.Single x = 0;")]
    [InlineData("global::System.Single x = 0;")]
    [InlineData("Single x = 0;")]
    [InlineData("var x = System.Single.Parse(text);")]
    [InlineData("List<Double> values = [];")]
    [InlineData("decimal total = 0;")]
    [InlineData("var q = @\"\"\"\"; double total;")]
    [InlineData("#region 5\" label\ndouble total;\n#endregion")]
    [InlineData("var x = reader.GetDouble(0);")]
    [InlineData("var x = reader.GetFloat(0);")]
    [InlineData("var x = reader.GetDecimal(0);")]
    public void Money_rule_rejects_fraction_types(string line) =>
        Assert.NotEmpty(MoneyProblemsFor("Fees", line));

    private static string[] MoneyProblemsFor(string folder, string code)
    {
        var root = Directory.CreateTempSubdirectory("money-rule-").FullName;

        try
        {
            var directory = Path.Combine(root, "src", "SchoolManager.Domain", folder);
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "Sample.cs"), code);

            return MoneyProblems(root);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string[] MoneyProblems(string root) =>
        Repository.SourceFilesUnder(root, ".cs")
            .Where(file => MoneyFolders.Any(folder => IsUnder(root, file, folder)))
            .SelectMany(file =>
            {
                var code = CSharpText.CodeOnly(File.ReadAllText(file));

                return new[] { FractionType(), FractionLiteral(), FractionConversion() }
                    .SelectMany(rule => Matches(root, file, code, rule));
            })
            .ToArray();

    private static string[] HexColourProblems(string root) =>
        Repository.SourceFilesUnder(root, ".cs", ".xaml")
            .Where(file => !MayHoldColours(Path.GetRelativePath(root, file).Replace('\\', '/')))
            .SelectMany(file => Matches(root, file, File.ReadAllText(file), HexColour()))
            .ToArray();

    private static bool MayHoldColours(string relativePath) =>
        relativePath.StartsWith(DesktopThemeFolder, StringComparison.Ordinal)
        || relativePath.Equals(PrintThemeFile, StringComparison.Ordinal);

    private static bool IsUnder(string root, string file, string folder) =>
        Path.GetRelativePath(root, file)
            .Split(Path.DirectorySeparatorChar)
            .SkipLast(1)
            .Contains(folder, StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<string> Matches(string root, string file, string text, Regex rule) =>
        rule.Matches(text).Select(match =>
        {
            var line = text.AsSpan(0, match.Index).Count('\n') + 1;
            return $"{Path.GetRelativePath(root, file)}:{line} has '{match.Value}'";
        });

    // #RGB, #ARGB, #RRGGBB or #AARRGGBB. With a letter A to F it is a colour wherever it is.
    // With digits only it is a colour when it is the whole value, so "Receipt #1001" passes.
    // A leading & is an XML character code, not a colour.
    [GeneratedRegex(@"(?<!&)#(?=[0-9]*[A-Fa-f])(?:[0-9A-Fa-f]{8}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{3,4})(?![0-9A-Za-z_])"
        + @"|(?<=[""'>=]\s*)#(?:[0-9]{8}|[0-9]{6}|[0-9]{3,4})(?=\s*[""'<}])")]
    private static partial Regex HexColour();

    // A bare Single or System.Single is the number type. items.Single() is the LINQ method.
    [GeneratedRegex(@"\b(?:double|float|decimal|Double|Decimal)\b|(?<!\.\s*)\bSingle\b|\bSystem\s*\.\s*Single\b")]
    private static partial Regex FractionType();

    // 1.18, .5, 1e3, and any number ending in f, d or m.
    [GeneratedRegex(@"(?<![\w.])(?:(?:[0-9][0-9_]*)?\.[0-9][0-9_]*(?:[eE][+-]?[0-9]+)?[fFdDmM]?"
        + @"|[0-9][0-9_]*[eE][+-]?[0-9]+[fFdDmM]?|[0-9][0-9_]*[fFdDmM])(?!\w)")]
    private static partial Regex FractionLiteral();

    [GeneratedRegex(@"\bTo(?:Double|Single|Decimal)\b|\bGet(?:Double|Float|Decimal)\b")]
    private static partial Regex FractionConversion();

    // Issue 168: GDI+ drew pictures 1.25 times too big on a 125% screen scale. Real printing must stay on the
    // printer's own drawing (StretchDIBits in device dots), so GDI+ may not draw the picture of a page again.
    [Fact]
    public void Printing_draws_pictures_in_device_dots_and_not_with_GDI_plus()
    {
        var source = File.ReadAllText(Path.Combine(Repository.Root, "src", "SchoolManager.Printing", "Common", "WindowsPrintSystem.cs"));

        var draw = Between(source, "private static Drawn Draw(", "private static void DrawInDots(");
        var inDots = Between(source, "private static void DrawInDots(", "private static bool IsOffline(");

        Assert.Contains("DrawInDots(", draw);
        Assert.DoesNotContain("GdipDrawImage", draw);
        Assert.Contains("StretchDIBits(", inDots);
        Assert.DoesNotContain("GdipDrawImage", inDots);
    }

    private static string Between(string source, string start, string end)
    {
        var from = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"{start} was not found.");
        var to = source.IndexOf(end, from, StringComparison.Ordinal);
        Assert.True(to > from, $"{end} was not found after {start}.");
        return source[from..to];
    }
}
