using System.Globalization;
using System.Text.RegularExpressions;

namespace SchoolManager.Application.Backup;

/// <summary>
/// Which daily backups to keep: the newest of each of the last days, and the newest of each of the
/// last months. Only daily backups are ever removed. "Back up now", the copies made before an
/// update or a restore, and USB copies are left alone.
/// </summary>
public static partial class Retention
{
    /// <summary>
    /// Removes the daily backups that are no longer needed. Call it only right after a backup has
    /// worked, so that a newer good one always exists.
    /// </summary>
    /// <param name="newest">The daily backup just made. It and anything dated later are kept.</param>
    public static void Apply(string folder, string newest, int keepDaily, int keepMonthly)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentException.ThrowIfNullOrWhiteSpace(newest);

        if (MadeAt(Path.GetFileName(newest)) is not { } now || !File.Exists(newest))
        {
            return;
        }

        var older = Directory.GetFiles(folder)
            .Select(path => (Path: path, At: MadeAt(Path.GetFileName(path))))
            .Where(file => file.At <= now && Path.GetFileName(file.Path) != Path.GetFileName(newest))
            .Select(file => (file.Path, At: file.At!.Value))
            .OrderByDescending(file => file.At)
            .Prepend((Path: newest, At: now))
            .ToArray();

        var kept = older.DistinctBy(file => file.At.Date).Take(keepDaily)
            .Concat(older.DistinctBy(file => (file.At.Year, file.At.Month)).Take(keepMonthly))
            .Select(file => file.Path)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var (path, _) in older.Where(file => !kept.Contains(file.Path)))
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // It is tried again after the next backup.
            }
        }
    }

    // The local time in the name of a daily backup, or null for any other file.
    private static DateTime? MadeAt(string name) =>
        DailyName().Match(name) is { Success: true } match
        && DateTime.TryParseExact(
            match.Groups[1].Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? at
            : null;

    [GeneratedRegex(@"^SchoolManager-([0-9]{8}-[0-9]{6})-DAILY(?:-[0-9]+)?\.smbackup$")]
    private static partial Regex DailyName();
}
