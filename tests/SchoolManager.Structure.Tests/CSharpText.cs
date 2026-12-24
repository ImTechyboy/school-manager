namespace SchoolManager.Structure.Tests;

/// <summary>
/// Blanks out comments, and optionally the text inside string and character literals, so that
/// the rules look at code only. Code inside an interpolation hole is kept. The result has the
/// same length and line breaks as the input, so positions still give the right line number.
/// </summary>
internal static class CSharpText
{
    public static string WithoutComments(string source) => Clean(source, blankStrings: false);

    public static string CodeOnly(string source) => Clean(source, blankStrings: true);

    private static string Clean(string source, bool blankStrings)
    {
        var text = source.ToCharArray();
        var position = 0;
        Code(text, ref position, inHole: false, blankStrings);
        return new string(text);
    }

    // Reads code to the end of the file or, inside a hole, up to the brace that closes it.
    private static void Code(char[] text, ref int i, bool inHole, bool blankStrings)
    {
        var depth = 0;

        while (i < text.Length)
        {
            var c = text[i];

            // A line starting with # is a directive such as #region, and its label is free text.
            if ((c == '#' && IsFirstOnLine(text, i)) || (c == '/' && At(text, i + 1) == '/'))
            {
                while (i < text.Length && text[i] != '\n')
                {
                    Blank(text, i++);
                }
            }
            else if (c == '/' && At(text, i + 1) == '*')
            {
                Blank(text, i++);
                Blank(text, i++);

                while (i < text.Length && !(text[i] == '*' && At(text, i + 1) == '/'))
                {
                    Blank(text, i++);
                }

                for (var end = 0; end < 2 && i < text.Length; end++)
                {
                    Blank(text, i++);
                }
            }
            else if (c is '"' or '$' or '@' && StartsString(text, i))
            {
                String(text, ref i, blankStrings);
            }
            else if (c == '\'')
            {
                i++;

                while (i < text.Length && text[i] != '\'' && text[i] != '\n')
                {
                    if (text[i] == '\\')
                    {
                        BlankIf(blankStrings, text, i++);
                    }

                    BlankIf(blankStrings, text, i++);
                }

                i++;
            }
            else if (inHole && depth == 0 && c == '}')
            {
                return;
            }
            else if (inHole && depth == 0 && c == ':' && At(text, i + 1) != ':' && At(text, i - 1) != ':')
            {
                // A format such as {total:0.00} is text, not a number in the code.
                while (i < text.Length && text[i] != '}')
                {
                    BlankIf(blankStrings, text, i++);
                }
            }
            else
            {
                depth += c is '(' or '[' or '{' ? 1 : c is ')' or ']' or '}' ? -1 : 0;
                i++;
            }
        }
    }

    private static bool IsFirstOnLine(char[] text, int i)
    {
        do
        {
            i--;
        }
        while (i >= 0 && text[i] != '\n' && char.IsWhiteSpace(text[i]));

        return i < 0 || text[i] == '\n';
    }

    private static bool StartsString(char[] text, int i)
    {
        while (At(text, i) is '$' or '@')
        {
            i++;
        }

        return At(text, i) == '"';
    }

    private static void String(char[] text, ref int i, bool blankStrings)
    {
        var dollars = 0;
        var verbatim = false;

        for (; text[i] is '$' or '@'; i++)
        {
            dollars += text[i] == '$' ? 1 : 0;
            verbatim |= text[i] == '@';
        }

        var quotes = Run(text, i, '"');
        // A verbatim string is never raw: @"""" holds one quote mark.
        var raw = !verbatim && quotes >= 3;

        if (quotes == 2)
        {
            i += 2;
            return;
        }

        i += raw ? quotes : 1;

        while (i < text.Length)
        {
            var c = text[i];

            if (c == '"')
            {
                var run = Run(text, i, '"');

                if (raw && run >= quotes)
                {
                    i += run;
                    return;
                }

                if (!raw && verbatim && run >= 2)
                {
                    BlankIf(blankStrings, text, i++);
                    BlankIf(blankStrings, text, i++);
                    continue;
                }

                if (!raw)
                {
                    i++;
                    return;
                }
            }

            if (!raw && !verbatim && c == '\\')
            {
                BlankIf(blankStrings, text, i++);
            }
            else if (dollars > 0 && c == '{')
            {
                var braces = Run(text, i, '{');
                var opensHole = raw ? braces >= dollars : braces % 2 == 1;

                for (var b = 0; b < braces; b++)
                {
                    BlankIf(blankStrings, text, i++);
                }

                if (opensHole)
                {
                    Code(text, ref i, inHole: true, blankStrings);

                    for (var b = 0; b < (raw ? dollars : 1) && At(text, i) == '}'; b++)
                    {
                        i++;
                    }
                }

                continue;
            }

            if (i < text.Length)
            {
                BlankIf(blankStrings, text, i++);
            }
        }
    }

    private static char At(char[] text, int i) => i >= 0 && i < text.Length ? text[i] : '\0';

    private static int Run(char[] text, int i, char c)
    {
        var length = 0;

        while (At(text, i + length) == c)
        {
            length++;
        }

        return length;
    }

    private static void BlankIf(bool condition, char[] text, int i)
    {
        if (condition)
        {
            Blank(text, i);
        }
    }

    private static void Blank(char[] text, int i)
    {
        if (i < text.Length && text[i] is not ('\r' or '\n'))
        {
            text[i] = ' ';
        }
    }
}
