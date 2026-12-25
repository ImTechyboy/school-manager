using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Reports;

/// <summary>What a problem report counts, and what it must never hold.</summary>
public sealed class ReportDataReader(DbConnectionFactory database) : IReportData
{
    // The SYSTEM user is left out: its name is a word that error names are full of.
    private const string Names = """
        SELECT full_name FROM student UNION SELECT name_hindi FROM student
        UNION SELECT full_name FROM guardian UNION SELECT name_hindi FROM guardian
        UNION SELECT full_name FROM staff UNION SELECT name_hindi FROM staff
        UNION SELECT driver_name FROM vehicle
        UNION SELECT display_name FROM app_user WHERE role <> 'SYSTEM';
        """;

    private const string Private = """
        SELECT address FROM student UNION SELECT srn_apaar_id FROM student
        UNION SELECT email FROM guardian
        UNION SELECT address FROM staff UNION SELECT bank_account FROM staff UNION SELECT bank_ifsc FROM staff
        UNION SELECT pan FROM staff UNION SELECT uan FROM staff UNION SELECT esi_no FROM staff
        UNION SELECT password_hash FROM app_user UNION SELECT pin_hash FROM app_user
        UNION SELECT code_hash FROM recovery_code
        UNION SELECT licence_key FROM school_profile;
        """;

    private const string Phones = """
        SELECT phone FROM guardian UNION SELECT phone_digits FROM guardian
        UNION SELECT phone FROM staff UNION SELECT driver_phone FROM vehicle;
        """;

    public Result<ReportData> Read() => DatabaseGuard.Run(() =>
    {
        using var connection = database.Open();

        var tables = connection.Query<string>(
                "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite\\_%' ESCAPE '\\' ORDER BY name;")
            .Select(table => new TableCount(table, connection.ExecuteScalar<long>($"SELECT count(*) FROM \"{table}\";")))
            .ToArray();
        var backups = connection.Query<(string Kind, string At, long Succeeded, long? Size)>(
                "SELECT kind, at, succeeded, size_bytes FROM backup_log ORDER BY id;")
            .Select(row => new BackupLine(row.Kind, row.At, row.Succeeded == 1, row.Size))
            .ToArray();
        var school = connection.QueryFirstOrDefault<(string? Name, string? Key)>(
            "SELECT name, licence_key FROM school_profile;");

        return Result.Success(new ReportData(
            tables, backups, Values(Names), Values(Private), Values(Phones), school.Name, school.Key));

        string[] Values(string sql) =>
            connection.Query<string?>(sql).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).ToArray();
    });
}
