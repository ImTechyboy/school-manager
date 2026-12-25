using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using SchoolManager.Application.Common;
using SchoolManager.Domain.Licence;

namespace SchoolManager.Application.Reports;

/// <summary>What only the app can see about this PC.</summary>
public sealed record PcFacts(string WindowsVersion, long MemoryBytes, string Screen, IReadOnlyList<string> Printers);

public sealed record TableCount(string Table, long Rows);

/// <summary>One line of the backup history. It has no folder or file name.</summary>
public sealed record BackupLine(string Kind, string At, bool Succeeded, long? SizeBytes);

/// <param name="Private">
/// Every name, phone detail, address, hash and key in the data. None of it may be in a report.
/// </param>
/// <param name="Phones">Phone numbers, which are looked for however they are spaced.</param>
public sealed record ReportData(
    IReadOnlyList<TableCount> Tables,
    IReadOnlyList<BackupLine> Backups,
    IReadOnlyList<string> Private,
    IReadOnlyList<string> Phones,
    string? SchoolName,
    string? LicenceKey);

public interface IReportData
{
    Result<ReportData> Read();
}

/// <summary>One file in the report, as the user is told about it before saving.</summary>
public sealed record ReportItem(string File, string Holds);

/// <summary>A report that passed the scan. <see cref="Zip"/> is exactly what gets saved.</summary>
public sealed record PreparedReport(IReadOnlyList<ReportItem> Items, byte[] Zip);

/// <summary>
/// The problem report of ARCHITECTURE.md section 11. It is saved where the user says and is never
/// sent anywhere. Everyone may make one (UI-46), so there is no permission to check.
/// </summary>
public sealed partial class ProblemReport(
    IReportData data, string logFolder, string appVersion, Func<PcFacts> pc, IClock clock)
{
    public const string HoldsPrivateDetails = "The report was not saved, because it may hold private details.";

    public const string CouldNotMake = "The report could not be made. Please try again.";

    public const string CouldNotSave =
        "The report could not be saved. Check that the disk is connected, has free space and is not read-only, then try again.";

    private const int LogDays = 7;

    public string SuggestedName => $"SchoolManager-problem-report-{clock.Today:yyyy-MM-dd}.zip";

    public string AppVersion => appVersion;

    /// <summary>Whether this school has a valid licence key. Null if the data cannot be read.</summary>
    public bool? Licensed()
    {
        var read = data.Read();

        return read.IsSuccess ? LicenceKey.IsValid(read.Value.LicenceKey, read.Value.SchoolName) : null;
    }

    /// <summary>
    /// Builds the zip and scans it. If the data cannot be read there is nothing to scan against,
    /// so no report is made.
    /// </summary>
    public Result<PreparedReport> Prepare()
    {
        var read = data.Read();

        if (!read.IsSuccess)
        {
            return Result.Failure<PreparedReport>(read.Error!);
        }

        var items = new List<ReportItem>();
        var zip = new MemoryStream();

        try
        {
            using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
            {
                void Add(string file, string holds, string text)
                {
                    using var writer = new StreamWriter(archive.CreateEntry(file).Open(), new UTF8Encoding(false));
                    writer.Write(text);
                    items.Add(new ReportItem(file, holds));
                }

                Add("about.txt", "App and Windows versions, memory, screen size and printer names", About(appVersion, pc()));
                Add("tables.txt", "How many rows each table has", Tables(read.Value));
                Add("backups.txt", "Backup history, without folder names", Backups(read.Value));

                foreach (var (name, text) in Logs())
                {
                    Add($"logs/{name}", "The app's log for one day", text);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Fail<PreparedReport>(CouldNotMake);
        }

        var bytes = zip.ToArray();

        return IsClean(bytes, read.Value)
            ? Result.Success(new PreparedReport(items, bytes))
            : Result.Failure<PreparedReport>(new AppError(AppErrorKind.Rule, HoldsPrivateDetails));
    }

    /// <summary>Saves beside the chosen name first, so a failure leaves no half file.</summary>
    public Result Save(PreparedReport report, string path)
    {
        ArgumentNullException.ThrowIfNull(report);
        var part = path + ".part";

        try
        {
            File.WriteAllBytes(part, report.Zip);
            File.Move(part, path, overwrite: true);
            return Result.Success();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(part);
            }
            catch (Exception second) when (second is IOException or UnauthorizedAccessException)
            {
                // The disk is gone. The message below is still the right one.
            }

            return Result.Failure(new AppError(AppErrorKind.Outside, CouldNotSave));
        }
    }

    private static Result<T> Fail<T>(string message) =>
        Result.Failure<T>(new AppError(AppErrorKind.Outside, message));

    private static string About(string appVersion, PcFacts facts) => string.Create(CultureInfo.InvariantCulture, $"""
        App version: {appVersion}
        Windows: {facts.WindowsVersion}
        Memory: {facts.MemoryBytes / (1024 * 1024)} MB
        Screen: {facts.Screen}
        Printers: {(facts.Printers.Count == 0 ? "none" : string.Join("; ", facts.Printers))}

        """);

    private static string Tables(ReportData read) =>
        string.Concat(read.Tables.Select(t => string.Create(CultureInfo.InvariantCulture, $"{t.Table}: {t.Rows}\n")));

    private static string Backups(ReportData read) => read.Backups.Count == 0
        ? "No backup yet.\n"
        : string.Concat(read.Backups.Select(b => string.Create(
            CultureInfo.InvariantCulture,
            $"{b.At} {b.Kind} {(b.Succeeded ? "worked" : "failed")} {(b.SizeBytes is { } size ? $"{size} bytes" : "")}\n")));

    // Today and the six days before. The log that is being written is read too.
    private IEnumerable<(string Name, string Text)> Logs()
    {
        if (!Directory.Exists(logFolder))
        {
            yield break;
        }

        var oldest = clock.Today.AddDays(1 - LogDays);

        foreach (var path in Directory.GetFiles(logFolder, "app-*.log").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);

            if (LogName().Match(name) is not { Success: true } match
                || !DateOnly.TryParseExact(match.Groups[1].Value, "yyyyMMdd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var day)
                || day < oldest)
            {
                continue;
            }

            using var reader = new StreamReader(
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

            yield return (name, reader.ReadToEnd());
        }
    }

    // Reads the finished zip back, so what is scanned is what would be saved.
    private static bool IsClean(byte[] zip, ReportData read)
    {
        var values = new PrivateValues(read);

        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);

        foreach (var entry in archive.Entries)
        {
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            var text = reader.ReadToEnd();

            if (LongSecret().IsMatch(text) || RecoveryKeyShape().IsMatch(text)
                || values.AreIn(entry.FullName) || values.AreIn(text))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Looks for whole words and whole phone numbers, whatever the capital letters.</summary>
    private sealed class PrivateValues
    {
        // A very long address is matched on its first words.
        private const int MostWords = 40;

        private const int FewestDigits = 6;

        private readonly HashSet<string> _words = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _phones = new(StringComparer.Ordinal);

        public PrivateValues(ReportData read)
        {
            foreach (var value in read.Private)
            {
                var words = Words(value).Take(MostWords).ToArray();

                // One letter or digit on its own says nothing about anyone.
                if (words.Sum(w => w.Length) > 1)
                {
                    _words.Add(string.Join(' ', words));
                }
            }

            foreach (var phone in read.Phones)
            {
                var digits = Digits(phone);

                if (digits.Length >= FewestDigits)
                {
                    _phones.Add(digits);

                    // The same number without its country code.
                    if (digits.Length > 10)
                    {
                        _phones.Add(digits[^10..]);
                    }
                }
            }
        }

        public bool AreIn(string text)
        {
            var words = Words(text).ToArray();
            var longest = _words.Count == 0 ? 0 : MostWords;

            for (var start = 0; start < words.Length; start++)
            {
                var run = new StringBuilder();

                for (var end = start; end < words.Length && end - start < longest; end++)
                {
                    run.Append(end == start ? "" : " ").Append(words[end]);

                    if (_words.Contains(run.ToString()))
                    {
                        return true;
                    }
                }
            }

            var lengths = _phones.Select(p => p.Length).Distinct().ToArray();

            return NumberRun().Matches(text).Select(m => Digits(m.Value)).Any(number => lengths.Any(length =>
                Enumerable.Range(0, Math.Max(0, number.Length - length + 1))
                    .Any(at => _phones.Contains(number.Substring(at, length)))));
        }

        private static IEnumerable<string> Words(string text) =>
            Word().Matches(text.Normalize(NormalizationForm.FormC)).Select(m => m.Value);

        private static string Digits(string text) => string.Concat(text.Where(char.IsAsciiDigit));
    }

    [GeneratedRegex(@"^app-(\d{8})(?:_\d+)?\.log$")]
    private static partial Regex LogName();

    // Letters with their marks (Hindi vowels are marks), digits and the underscore.
    [GeneratedRegex(@"[\p{L}\p{M}\p{Nd}_]+")]
    private static partial Regex Word();

    [GeneratedRegex(@"\+?\d(?:[ \-()]{0,2}\d)+")]
    private static partial Regex NumberRun();

    // Hashes, data keys and licence keys: 32 or more key characters in a row, with a digit among
    // them, so that long names from the code do not count.
    [GeneratedRegex(@"(?<![A-Za-z0-9+/=_\-])(?=[A-Za-z+/=_\-]*[0-9])[A-Za-z0-9+/=_\-]{32,}")]
    private static partial Regex LongSecret();

    // The Recovery Key: 8 groups of 4, never using O, I, L or U when printed.
    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:[0-9A-HJKMNP-TV-Z]{4}[ \p{Pd}]){7}[0-9A-HJKMNP-TV-Z]{4}(?![A-Za-z0-9])",
        RegexOptions.IgnoreCase)]
    private static partial Regex RecoveryKeyShape();
}
