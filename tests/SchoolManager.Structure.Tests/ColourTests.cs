using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace SchoolManager.Structure.Tests;

/// <summary>TEST-012 and TEST-013: the two colour files against UI_GUIDE.md section 3.</summary>
public sealed partial class ColourTests
{
    private const double TextContrast = 4.5;
    private const double BorderContrast = 3;

    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Theory]
    [InlineData("Light", 1)]
    [InlineData("Dark", 2)]
    public void Every_colour_in_the_UI_guide_has_its_exact_name_and_value(string theme, int column)
    {
        var expected = GuideRows().ToDictionary(row => row.Groups[1].Value, row => row.Groups[column + 1].Value);
        var actual = Colours(theme);

        Assert.Equal(23, expected.Count);
        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), actual.Keys.Order(StringComparer.Ordinal));
        Assert.All(expected, pair => Assert.Equal(pair.Value, actual[pair.Key], ignoreCase: true));
    }

    [Fact]
    public void Both_colour_files_have_the_same_names() =>
        Assert.Equal(
            Colours("Light").Keys.Order(StringComparer.Ordinal),
            Colours("Dark").Keys.Order(StringComparer.Ordinal));

    [Theory]
    [InlineData("Text", "Background", TextContrast)]
    [InlineData("Text", "Surface", TextContrast)]
    [InlineData("TextMuted", "Background", TextContrast)]
    [InlineData("TextMuted", "Surface", TextContrast)]
    [InlineData("TextMuted", "SurfaceAlt", TextContrast)]
    [InlineData("OnPrimary", "Primary", TextContrast)]
    [InlineData("OnPrimary", "PrimaryHover", TextContrast)]
    [InlineData("OnSelected", "Selected", TextContrast)]
    [InlineData("Success", "SuccessSoft", TextContrast)]
    [InlineData("Warning", "WarningSoft", TextContrast)]
    [InlineData("Danger", "DangerSoft", TextContrast)]
    [InlineData("OnDanger", "Danger", TextContrast)]
    [InlineData("Info", "InfoSoft", TextContrast)]
    [InlineData("Danger", "Surface", TextContrast)]
    [InlineData("Primary", "Surface", TextContrast)]
    [InlineData("Edge", "Surface", BorderContrast)]
    [InlineData("Edge", "Background", BorderContrast)]
    [InlineData("PaperText", "Paper", TextContrast)]
    public void Every_pair_in_the_UI_guide_is_readable(string front, string back, double needed)
    {
        foreach (var theme in new[] { "Light", "Dark" })
        {
            var colours = Colours(theme);
            var ratio = Contrast(colours[front], colours[back]);

            Assert.True(ratio >= needed, $"{theme}: {front} on {back} is {ratio:0.00}, below {needed}");
        }
    }

    [Fact]
    public void Paper_is_white_with_dark_text_in_both_themes()
    {
        Assert.Equal("#FFFFFF", Colours("Light")["Paper"], ignoreCase: true);
        Assert.Equal(Colours("Light")["Paper"], Colours("Dark")["Paper"]);
        Assert.Equal(Colours("Light")["PaperText"], Colours("Dark")["PaperText"]);
    }

    // A StaticResource colour would keep its old value after a theme change.
    [Fact]
    public void Screens_take_colours_only_with_DynamicResource()
    {
        var names = string.Join('|', Colours("Light").Keys);
        var fixedColour = new Regex($@"\{{\s*StaticResource\s+(?:{names})\s*\}}");
        var files = new[] { "src", "tools" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(Repository.Root, folder), "*.xaml", SearchOption.AllDirectories));

        Assert.DoesNotContain(files, file => fixedColour.IsMatch(File.ReadAllText(file)));
    }

    private static Dictionary<string, string> Colours(string theme) =>
        XDocument.Load(Path.Combine(Repository.Root, "src", "SchoolManager.Desktop", "Theme", $"Colors.{theme}.xaml"))
            .Root!.Elements()
            .ToDictionary(e => e.Attribute(Xaml + "Key")!.Value, e => e.Attribute("Color")!.Value);

    private static IEnumerable<Match> GuideRows() =>
        GuideColour().Matches(File.ReadAllText(Path.Combine(Repository.Root, "docs", "UI_GUIDE.md")));

    // The WCAG 2 contrast ratio of two #RRGGBB colours.
    private static double Contrast(string first, string second)
    {
        var (light, dark) = (Luminance(first), Luminance(second));
        return (Math.Max(light, dark) + 0.05) / (Math.Min(light, dark) + 0.05);
    }

    private static double Luminance(string colour)
    {
        double Channel(int at)
        {
            var value = int.Parse(colour.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(1)) + (0.7152 * Channel(3)) + (0.0722 * Channel(5));
    }

    // | `Name` | #Light | #Dark | Used for |
    [GeneratedRegex(@"^\| `(\w+)` \| (#[0-9A-F]{6}) \| (#[0-9A-F]{6}) \|", RegexOptions.Multiline)]
    private static partial Regex GuideColour();
}
