using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SchoolManager.Application.Common;

namespace SchoolManager.Application.Attendance;

/// <summary>The cells of a file the machine made, as text. Dates and times of an Excel file are written as 2026-12-27 and 08:05:03.</summary>
/// <param name="Headings">The headings, or "Column 1", "Column 2" if the file has none.</param>
/// <param name="NotRead">Headings that suggest fingerprint, face or other body data. Those columns are blanked and never read.</param>
public sealed record PunchTable(
    string Name, string Sha256, bool HasHeadings, IReadOnlyList<string> Headings, IReadOnlyList<string[]> Rows, IReadOnlyList<string> NotRead)
{
    /// <summary>The line of the file that each row came from, counting blank lines. If empty, the rows are counted one by one.</summary>
    public IReadOnlyList<int> Lines { get; init; } = [];
}

/// <summary>Reads an Excel file into cells. Made by the Printing project, which has the Excel library.</summary>
public interface IPunchSheets
{
    /// <summary>The first sheet that has cells, with dates and times written the same way for every file.</summary>
    Result<IReadOnlyList<string[]>> Read(byte[] content);
}

/// <summary>One punch of a file that could be read.</summary>
public sealed record FilePunch(string MachineUserId, DateTime At, string? Direction, int Line, string? Flags = null);

/// <summary>A row that could not be read, with the line it was on.</summary>
public sealed record BadPunchRow(int Line, string Reason);

public sealed record ReadPunches(IReadOnlyList<FilePunch> Punches, IReadOnlyList<BadPunchRow> Bad);

/// <summary>
/// Reads .csv, .txt and .dat text files and, through <see cref="IPunchSheets"/>, .xlsx files (TASK-059, REQ-48). A file is
/// never changed. Columns of fingerprint or face data are blanked when the file is read, and are never used.
/// </summary>
public static class PunchFileReader
{
    public const long LargestFile = 64L * 1024 * 1024;
    public const string TooLarge = "This file is too large. Export one month or one week at a time.";
    public const string Empty = "This file is empty.";
    public const string NotReadable = "This file could not be read. Export it again from the machine, as .csv, .txt, .dat or .xlsx.";
    public const string NotSupported = "Choose a .csv, .txt, .dat or .xlsx file.";
    public const string NoRows = "This file has no rows to read.";

    private static readonly string[] BodyWords = ["finger", "fp", "fpdata", "face", "facial", "palm", "iris", "template", "thumb", "biometric", "bio", "biodata", "photo"];
    private static readonly char[] Delimiters = ['\t', ',', ';', '|'];

    public static Result<PunchTable> Read(string name, byte[] content, IPunchSheets? sheets, bool? hasHeadings = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(content);

        if (content.Length == 0)
        {
            return Refuse(Empty);
        }

        if (content.Length > LargestFile)
        {
            return Refuse(TooLarge);
        }

        var extension = Path.GetExtension(name).ToLowerInvariant();
        IReadOnlyList<string[]> rows;

        if (extension == ".xlsx")
        {
            if (sheets is null)
            {
                return Refuse(NotReadable);
            }

            var sheet = sheets.Read(content);

            if (!sheet.IsSuccess)
            {
                return Result.Failure<PunchTable>(sheet.Error!);
            }

            rows = sheet.Value;
        }
        else if (extension is ".csv" or ".txt" or ".dat")
        {
            rows = Lines(Decode(content));
        }
        else
        {
            return Refuse(NotSupported);
        }

        var kept = rows.Select((row, at) => (Row: row, Line: at + 1)).Where(pair => pair.Row.Any(cell => cell.Trim().Length > 0)).ToList();
        rows = [.. kept.Select(pair => pair.Row)];

        if (rows.Count == 0)
        {
            return Refuse(NoRows);
        }

        var width = rows.Max(row => row.Length);
        var headings = hasHeadings ?? LooksLikeHeadings(rows[0]);
        var names = Enumerable.Range(0, width)
            .Select(index => headings && index < rows[0].Length && rows[0][index].Trim().Length > 0 ? rows[0][index].Trim() : $"Column {index + 1}")
            .ToList();
        names = Unique(names);
        var body = names.Select((heading, index) => (heading, index)).Where(pair => headings && IsBodyData(pair.heading)).ToList();
        var data = rows.Skip(headings ? 1 : 0)
            .Select(row =>
            {
                var cells = new string[width];

                for (var index = 0; index < width; index++)
                {
                    cells[index] = index < row.Length ? row[index].Trim() : string.Empty;
                }

                foreach (var (_, index) in body)
                {
                    cells[index] = string.Empty;
                }

                return cells;
            })
            .ToList();

        return Result.Success(new PunchTable(
            Path.GetFileName(name), Convert.ToHexStringLower(SHA256.HashData(content)), headings, names, data, [.. body.Select(pair => pair.heading)])
        {
            Lines = [.. kept.Skip(headings ? 1 : 0).Select(pair => pair.Line)],
        });
    }

    /// <summary>Whether a heading suggests a fingerprint, a face or another body template, which is not read.</summary>
    public static bool IsBodyData(string heading)
    {
        var words = heading.ToLowerInvariant().Split([' ', '_', '-', '/', '.'], StringSplitOptions.RemoveEmptyEntries);

        return words.Any(word => BodyWords.Any(body => word == body || (body.Length > 3 && word.StartsWith(body, StringComparison.Ordinal))));
    }

    /// <summary>The first row is headings when none of its cells is a day, a time or a number.</summary>
    public static bool LooksLikeHeadings(string[] first) =>
        first.Where(cell => cell.Trim().Length > 0).All(cell => !decimal.TryParse(cell, CultureInfo.InvariantCulture, out _)
            && Day(cell, DateOrder.DayFirst) is null && Time(cell) is null
            && Moment(cell, DateOrder.DayFirst) is null && Moment(cell, DateOrder.MonthFirst) is null);

    /// <summary>Whether every filled cell is a time of day, so the column can be the time of a punch.</summary>
    public static bool HoldsTimes(IEnumerable<string> cells)
    {
        var filled = cells.Take(200).Where(cell => cell.Trim().Length > 0).ToList();

        return filled.Count > 0 && filled.All(cell => Time(cell) is not null);
    }

    /// <summary>Guesses the order of day and month from the first rows. If every date could be read either way, the day comes first.</summary>
    public static DateOrder GuessOrder(IEnumerable<string> days)
    {
        foreach (var text in days.Take(2000))
        {
            var parts = DateParts(text);

            if (parts is { Length: 3 } && parts[0].Length <= 2 && parts[1].Length <= 2)
            {
                if (int.TryParse(parts[0], CultureInfo.InvariantCulture, out var first) && first > 12)
                {
                    return DateOrder.DayFirst;
                }

                if (int.TryParse(parts[1], CultureInfo.InvariantCulture, out var second) && second > 12)
                {
                    return DateOrder.MonthFirst;
                }
            }
        }

        return DateOrder.DayFirst;
    }

    /// <summary>Reads the rows with the map. A row that cannot be read is listed with its line and the reason, and the others are still read.</summary>
    public static Result<ReadPunches> Punches(PunchTable table, ColumnMap map)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(map);
        var id = table.Headings.ToList().IndexOf(map.IdColumn);
        var day = table.Headings.ToList().IndexOf(map.DayColumn);
        var time = map.TimeColumn is null ? -1 : table.Headings.ToList().IndexOf(map.TimeColumn);
        var direction = map.DirectionColumn is null ? -1 : table.Headings.ToList().IndexOf(map.DirectionColumn);

        if (id < 0 || day < 0 || (map.TimeColumn is not null && time < 0))
        {
            return Result.Failure<ReadPunches>(new AppError(AppErrorKind.Input, "This file does not have the columns that were chosen. Choose them again."));
        }

        if (table.NotRead.Any(heading => heading == map.IdColumn || heading == map.DayColumn || heading == map.TimeColumn))
        {
            return Result.Failure<ReadPunches>(new AppError(AppErrorKind.Input, "That column holds fingerprint or face data. It is not read."));
        }

        var punches = new List<FilePunch>(table.Rows.Count);
        var bad = new List<BadPunchRow>();
        var line = table.HasHeadings ? 1 : 0;
        var at = -1;

        foreach (var row in table.Rows)
        {
            line++;
            at++;

            if (at < table.Lines.Count)
            {
                line = table.Lines[at];
            }

            var who = row[id].Trim();

            if (who.Length == 0)
            {
                bad.Add(new BadPunchRow(line, "There is no ID."));
                continue;
            }

            var moment = time < 0 ? Moment(row[day], map.Order) : Moment(row[day], row[time], map.Order);

            if (moment is null)
            {
                bad.Add(new BadPunchRow(line, $"The day or time could not be read, a day and a time are needed: {row[day]}{(time < 0 ? string.Empty : " " + row[time])}."));
                continue;
            }

            punches.Add(new FilePunch(who, moment.Value, direction < 0 ? null : Way(row[direction]), line));
        }

        return Result.Success(new ReadPunches(punches, bad));
    }

    /// <summary>A few different days of the file as the map reads them, written so that nobody can read them two ways (UI-28).</summary>
    public static IReadOnlyList<string> Samples(ReadPunches read, int count = 3)
    {
        ArgumentNullException.ThrowIfNull(read);
        var firsts = read.Punches.GroupBy(punch => punch.At.Date).OrderBy(group => group.Key).Select(group => group.Min(punch => punch.At)).ToList();

        return [.. firsts.Take(2).Concat(firsts.TakeLast(1)).Distinct().Take(count).Select(at => at.ToString("d MMMM yyyy, h:mm tt", CultureInfo.InvariantCulture))];
    }

    private static string? Way(string text) => text.Trim().ToUpperInvariant() switch
    {
        "IN" or "I" or "C/IN" or "CHECKIN" or "CHECK-IN" or "CHECK IN" or "0" => "IN",
        "OUT" or "O" or "C/OUT" or "CHECKOUT" or "CHECK-OUT" or "CHECK OUT" or "1" => "OUT",
        _ => null,
    };

    private static DateTime? Moment(string both, DateOrder order)
    {
        var text = both.Trim();

        // A day without a time is not a punch: it would be saved at midnight and never be put right (BUG-365).
        if (IsIso(text) && text.Length > 10 && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso))
        {
            return iso;
        }

        // "27/12/2026 08:05:03 AM": the day, then the rest is the time.
        var cut = text.IndexOf(' ', StringComparison.Ordinal);

        return cut < 0 ? null : Moment(text[..cut], text[(cut + 1)..], order);
    }

    private static DateTime? Moment(string dayText, string timeText, DateOrder order)
    {
        if (Day(dayText, order) is not { } day || Time(timeText) is not { } time)
        {
            return null;
        }

        return day.ToDateTime(time);
    }

    private static bool IsIso(string text) => text.Length >= 10 && text[4] == '-' && text[7] == '-';

    // The day and month are looked at in the text before the first space, so that a time after them does not hide them (BUG-369).
    private static string[]? DateParts(string text)
    {
        var clean = text.Trim();
        var cut = clean.IndexOf(' ', StringComparison.Ordinal);
        var head = cut > 0 && clean[..cut].IndexOfAny(['/', '-', '.']) >= 0 ? clean[..cut] : clean;

        return head.Split(['/', '-', '.', ' '], StringSplitOptions.RemoveEmptyEntries) is { Length: 3 } parts ? parts : null;
    }

    private static DateOnly? Day(string text, DateOrder order)
    {
        var clean = text.Trim();
        string[] iso = ["yyyy-MM-dd", "yyyy/MM/dd", "yyyy.MM.dd", "yyyyMMdd"];
        string[] first = ["d/M/yyyy", "d-M-yyyy", "d.M.yyyy", "d/M/yy", "d-M-yy", "d MMM yyyy", "d-MMM-yyyy", "d MMMM yyyy", "d-MMM-yy"];
        string[] month = ["M/d/yyyy", "M-d-yyyy", "M.d.yyyy", "M/d/yy", "M-d-yy", "MMM d yyyy", "MMM d, yyyy", "MMMM d, yyyy"];

        foreach (var formats in new[] { iso, order == DateOrder.DayFirst ? first : month })
        {
            if (DateOnly.TryParseExact(clean, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day.Year >= 1990)
            {
                return day;
            }
        }

        return null;
    }

    private static TimeOnly? Time(string text)
    {
        string[] formats = ["H:mm", "H:mm:ss", "h:mm tt", "h:mm:ss tt", "hh:mm tt", "hh:mm:ss tt", "h:mmtt", "h:mm:sstt", "HHmm", "HHmmss"];
        var clean = text.Trim().Replace("a.m.", "AM", StringComparison.OrdinalIgnoreCase).Replace("p.m.", "PM", StringComparison.OrdinalIgnoreCase);

        return TimeOnly.TryParseExact(clean, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var time) ? time : null;
    }

    private static Result<PunchTable> Refuse(string message) => Result.Failure<PunchTable>(new AppError(AppErrorKind.Input, message));

    private static List<string> Unique(List<string> names)
    {
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        return [.. names.Select(name =>
        {
            seen[name] = seen.GetValueOrDefault(name) + 1;

            return seen[name] == 1 ? name : $"{name} ({seen[name]})";
        })];
    }

    private static string Decode(byte[] content)
    {
        if (content is [0xEF, 0xBB, 0xBF, ..])
        {
            return Encoding.UTF8.GetString(content, 3, content.Length - 3);
        }

        if (content is [0xFF, 0xFE, ..])
        {
            return Encoding.Unicode.GetString(content, 2, content.Length - 2);
        }

        try
        {
            return new UTF8Encoding(false, true).GetString(content);
        }
        catch (ArgumentException)
        {
            // Old machines write the Windows code page, not UTF-8.
            return Encoding.Latin1.GetString(content);
        }
    }

    private static List<string[]> Lines(string text)
    {
        // Blank lines stay as empty rows here, so a row keeps the number of its line in the file (BUG-375).
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var sample = lines.Where(line => line.Trim().Length > 0).Take(50).ToList();
        var delimiter = Delimiters.OrderByDescending(one => sample.Count(line => line.Contains(one, StringComparison.Ordinal))).First();
        var spaces = sample.Count(line => line.Contains(delimiter, StringComparison.Ordinal)) == 0;

        return [.. lines.Select(line => line.Trim().Length == 0 ? [] : spaces ? [.. line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)] : Split(line, delimiter))];
    }

    private static string[] Split(string line, char delimiter)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;

        for (var index = 0; index < line.Length; index++)
        {
            var letter = line[index];

            if (letter == '"')
            {
                if (quoted && index + 1 < line.Length && line[index + 1] == '"')
                {
                    cell.Append('"');
                    index++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (letter == delimiter && !quoted)
            {
                cells.Add(cell.ToString());
                cell.Clear();
            }
            else
            {
                cell.Append(letter);
            }
        }

        cells.Add(cell.ToString());
        return [.. cells];
    }
}
