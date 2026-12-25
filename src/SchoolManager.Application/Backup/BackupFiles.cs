using System.Globalization;
using System.Text.RegularExpressions;

namespace SchoolManager.Application.Backup;

/// <summary>One backup on this PC, for the list on UI-41.</summary>
/// <param name="MadeAt">The local time in its name.</param>
public sealed record BackupOnPc(string Path, BackupKind Kind, DateTime MadeAt, long SizeBytes);

/// <summary>
/// The backups in a folder. A backup gets its name only after it was opened and checked, so a
/// half-written file is never listed.
/// </summary>
public static partial class BackupFiles
{
    /// <summary>Newest first. Null if a folder is there but cannot be read.</summary>
    public static IReadOnlyList<BackupOnPc>? List(IEnumerable<string> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        var found = new List<BackupOnPc>();

        try
        {
            foreach (var folder in folders.Where(Path.IsPathFullyQualified).Select(Path.GetFullPath)
                .Select(Path.TrimEndingDirectorySeparator)
                .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
                .Where(Directory.Exists))
            {
                found.AddRange(new DirectoryInfo(folder).EnumerateFiles().Select(Read).OfType<BackupOnPc>());
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return found.OrderByDescending(file => file.MadeAt).ThenByDescending(file => file.Path, StringComparer.Ordinal).ToList();
    }

    private static BackupOnPc? Read(FileInfo file) =>
        Name().Match(file.Name) is { Success: true } match
        && DateTime.TryParseExact(
            match.Groups[1].Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? new BackupOnPc(file.FullName, KindOf(match.Groups[2].Value), at, file.Length)
            : null;

    private static BackupKind KindOf(string code) => code switch
    {
        "DAILY" => BackupKind.Daily,
        "USB" => BackupKind.Usb,
        "PRE_UPDATE" => BackupKind.PreUpdate,
        "PRE_RESTORE" => BackupKind.PreRestore,
        _ => BackupKind.Manual,
    };

    [GeneratedRegex(@"^SchoolManager-([0-9]{8}-[0-9]{6})-(DAILY|USB|MANUAL|PRE_UPDATE|PRE_RESTORE)(?:-[0-9]+)?\.smbackup$")]
    private static partial Regex Name();
}
