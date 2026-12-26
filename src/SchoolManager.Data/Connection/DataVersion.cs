using System.Globalization;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.Sqlite;

namespace SchoolManager.Data.Connection;

/// <summary>
/// The program version that last used the data, kept in the data file's own <c>user_version</c> number, as
/// <c>major * 1,000,000 + minor * 1,000 + patch</c> (DEC-109). It travels with every backup. A higher program
/// than the number is an update, and an update makes its PRE_UPDATE backup first.
/// </summary>
internal static partial class DataVersion
{
    /// <summary>The number of a program version such as 1.0.1, or null if it cannot be read as one.</summary>
    public static long? Of(string? appVersion)
    {
        if (appVersion is null || Numbers().Match(appVersion) is not { Success: true } match)
        {
            return null;
        }

        var part = (int group) => match.Groups[group].Success
            ? long.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture)
            : 0;
        var (major, minor, patch) = (part(1), part(2), part(3));

        return major is < 2000 && minor is < 1000 && patch is < 1000 ? (major * 1_000_000) + (minor * 1_000) + patch : null;
    }

    /// <summary>0 if the data was last used by a program from before this number was kept.</summary>
    public static long Read(SqliteConnection connection) => connection.ExecuteScalar<long>("PRAGMA user_version;");

    public static void Write(SqliteConnection connection, long number) =>
        connection.Execute($"PRAGMA user_version = {number.ToString(CultureInfo.InvariantCulture)};");

    [GeneratedRegex(@"^\s*v?(\d+)\.(\d+)(?:\.(\d+))?", RegexOptions.CultureInvariant)]
    private static partial Regex Numbers();
}
