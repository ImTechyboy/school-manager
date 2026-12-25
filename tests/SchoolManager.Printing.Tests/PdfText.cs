using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace SchoolManager.Printing.Tests;

/// <summary>
/// Reads the words back from a PDF made by QuestPDF, the way a viewer does when text is copied:
/// each shape drawn is looked up in its font's table of letters (ToUnicode).
/// </summary>
internal static partial class PdfText
{
    public static string Read(byte[] pdf) => string.Concat(Pages(pdf));

    /// <summary>The words of each page, for the pages that have any.</summary>
    public static IReadOnlyList<string> Pages(byte[] pdf)
    {
        // Latin1 keeps one character for each byte.
        var text = Encoding.Latin1.GetString(pdf);
        var objects = ObjectPattern().Matches(text).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        var fonts = new Dictionary<string, Dictionary<int, string>>();

        foreach (Match font in FontReference().Matches(text))
        {
            var toUnicode = ToUnicodeReference().Match(objects[font.Groups[2].Value]);

            if (toUnicode.Success)
            {
                fonts[font.Groups[1].Value] = Letters(Stream(objects[toUnicode.Groups[1].Value]));
            }
        }

        var pages = new List<string>();

        foreach (var content in objects.Values.Where(o => o.Contains("stream", StringComparison.Ordinal)).Select(Stream))
        {
            Dictionary<int, string>? letters = null;
            var words = new StringBuilder();

            foreach (Match step in TextStep().Matches(content))
            {
                if (step.Groups["font"].Success)
                {
                    letters = fonts.GetValueOrDefault(step.Groups["font"].Value);
                }
                else
                {
                    foreach (Match shapes in Hex().Matches(step.Value))
                    {
                        foreach (var shape in shapes.Groups[1].Value.Chunk(4))
                        {
                            words.Append(letters?.GetValueOrDefault(Number(new string(shape))));
                        }
                    }
                }
            }

            if (words.Length > 0)
            {
                pages.Add(words.ToString().Replace("\0", "", StringComparison.Ordinal));
            }
        }

        return pages;
    }

    private static string Stream(string body)
    {
        var start = body.IndexOf("stream", StringComparison.Ordinal);

        if (start < 0)
        {
            return "";
        }

        var data = body[(start + 6)..body.LastIndexOf("endstream", StringComparison.Ordinal)].TrimStart('\r', '\n');

        if (!body[..start].Contains("FlateDecode", StringComparison.Ordinal))
        {
            return data;
        }

        using var plain = new MemoryStream();
        using var unpack = new ZLibStream(new MemoryStream(Encoding.Latin1.GetBytes(data)), CompressionMode.Decompress);
        unpack.CopyTo(plain);
        return Encoding.Latin1.GetString(plain.ToArray());
    }

    private static Dictionary<int, string> Letters(string map)
    {
        var letters = new Dictionary<int, string>();

        foreach (Match block in SingleBlock().Matches(map))
        {
            foreach (Match pair in Pair().Matches(block.Groups[1].Value))
            {
                letters[Number(pair.Groups[1].Value)] = Unicode(pair.Groups[2].Value);
            }
        }

        foreach (Match block in RangeBlock().Matches(map))
        {
            foreach (Match range in Range().Matches(block.Groups[1].Value))
            {
                var first = Number(range.Groups[1].Value);
                var letter = Number(range.Groups[3].Value);

                for (var shape = first; shape <= Number(range.Groups[2].Value); shape++)
                {
                    letters[shape] = char.ConvertFromUtf32(letter + shape - first);
                }
            }
        }

        return letters;
    }

    private static int Number(string hex) => int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static string Unicode(string hex) => Encoding.BigEndianUnicode.GetString(Convert.FromHexString(hex));

    [GeneratedRegex(@"(?<=[\r\n])(\d+) 0 obj\b(.*?)endobj", RegexOptions.Singleline)]
    private static partial Regex ObjectPattern();

    [GeneratedRegex(@"/(F\d+) (\d+) 0 R")]
    private static partial Regex FontReference();

    [GeneratedRegex(@"/ToUnicode (\d+) 0 R")]
    private static partial Regex ToUnicodeReference();

    [GeneratedRegex(@"/(?<font>F\d+) [\d.]+ Tf|\[[^\]]*\] TJ|<[0-9A-Fa-f]+> Tj")]
    private static partial Regex TextStep();

    [GeneratedRegex(@"<([0-9A-Fa-f]+)>")]
    private static partial Regex Hex();

    [GeneratedRegex(@"beginbfchar(.*?)endbfchar", RegexOptions.Singleline)]
    private static partial Regex SingleBlock();

    [GeneratedRegex(@"<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>")]
    private static partial Regex Pair();

    [GeneratedRegex(@"beginbfrange(.*?)endbfrange", RegexOptions.Singleline)]
    private static partial Regex RangeBlock();

    [GeneratedRegex(@"<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>")]
    private static partial Regex Range();
}
