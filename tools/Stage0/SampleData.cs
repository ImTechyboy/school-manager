using System.IO;
using System.Globalization;
using Microsoft.Data.Sqlite;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;

namespace SchoolManager.Stage0;

/// <summary>
/// Made-up data in a locked database built by the real script, for the power-cut and speed checks.
/// Nothing here is real, and nothing here is used by the school's app.
/// </summary>
internal static class SampleData
{
    public const string FileName = "school.db";

    public const string DiskFull = "There is not enough free disk space. Free some space and try again.";

    // Opens only this made-up data, so it is not a secret. It lets a restarted PC open it again.
    private const string Password = "stage-0 sample data only";

    private const string Now = "2026-12-24T10:00:00";
    private const string Today = "2026-12-24";

    /// <summary>So that "Keep saving" left running cannot fill the disk.</summary>
    public const int MostReceipts = 200_000;

    private static readonly string[] FirstNames = ["Aarav", "Vivaan", "Aditya", "Krishna", "Ishaan", "Ananya", "Diya", "Saanvi", "Meera", "Kavya"];
    private static readonly string[] LastNames = ["Sharma", "Verma", "Gupta", "Singh", "Meena", "Jain", "Saini", "Choudhary", "Khan", "Joshi"];

    public static bool Exists(string folder) => File.Exists(Path.Combine(folder, FileName));

    /// <summary>Opens the sample data with the same safety settings as the app (SCHEMA.md section 3).</summary>
    public static SqliteConnection Open(string folder)
    {
        using var key = new KeyStore(Path.Combine(folder, "keys"), new NoWindowsKey()).OpenWithPassword(Password);
        return new DbConnectionFactory(Path.Combine(folder, FileName), key).Open();
    }

    /// <summary>
    /// Makes new sample data. Each student gets <paramref name="feesEach"/> fees, and has paid them
    /// in order with <paramref name="receiptsEach"/> receipts of three fees each.
    /// </summary>
    public static void Create(string folder, int students, int feesEach, int receiptsEach)
    {
        Directory.CreateDirectory(folder);
        Delete(folder);

        using var key = DataKey.Create();
        new KeyStore(Path.Combine(folder, "keys"), new NoWindowsKey()).SaveForPassword(key, Password);

        // Built under another name and renamed at the end, so that a stop part way leaves no data
        // that only looks complete.
        var building = Path.Combine(folder, "building.db");

        using (var connection = new DbConnectionFactory(building, key).OpenOrCreate())
        {
            using var transaction = connection.BeginTransaction();
            Run(connection, Script());
            Fill(connection, students, feesEach, receiptsEach);
            transaction.Commit();
            Run(connection, "PRAGMA wal_checkpoint(TRUNCATE);");
        }

        File.Move(building, Path.Combine(folder, FileName));
    }

    /// <summary>
    /// Saves one receipt with its fees and lines in one transaction, and returns its number. All of
    /// it is saved or none of it.
    /// </summary>
    public static long SaveReceipt(SqliteConnection connection, Random random)
    {
        using var transaction = connection.BeginTransaction();
        var number = Scalar(connection, "UPDATE number_series SET next_number = next_number + 1 WHERE series = 'RECEIPT' RETURNING next_number - 1;");
        var students = Scalar(connection, "SELECT max(id) FROM student;");
        var student = random.NextInt64(1, students + 1);
        var amounts = Enumerable.Range(0, random.Next(1, 5)).Select(_ => random.Next(1, 51) * 10_000L).ToArray();

        var receipt = AddReceipt(connection, number, student, amounts.Sum());

        for (var line = 0; line < amounts.Length; line++)
        {
            var charge = AddCharge(connection, student, amounts[line], Today);
            AddLine(connection, receipt, line + 1, charge, amounts[line]);
        }

        transaction.Commit();
        return number;
    }

    /// <summary>Removes the sample data and its keys.</summary>
    public static void Delete(string folder)
    {
        foreach (var name in new[] { FileName, "building.db" })
        {
            foreach (var ending in new[] { "", "-wal", "-shm" })
            {
                File.Delete(Path.Combine(folder, name + ending));
            }
        }

        var keys = Path.Combine(folder, "keys");

        if (Directory.Exists(keys))
        {
            Directory.Delete(keys, recursive: true);
        }
    }

    public static long FreeBytes(string folder) => new DriveInfo(Path.GetFullPath(folder)).AvailableFreeSpace;

    /// <summary>What to show for a problem, with no command, path or key in it.</summary>
    public static string PlainMessage(Exception error) => error switch
    {
        // SQLITE_FULL, and the two Windows numbers for a full disk.
        SqliteException { SqliteErrorCode: 13 } => DiskFull,
        IOException { HResult: unchecked((int)0x80070070) or unchecked((int)0x80070027) } => DiskFull,
        SqliteException sql => DbConnectionFactory.Describe(sql)?.Message ?? $"The sample data could not be used (error {sql.SqliteErrorCode}).",
        DatabaseException or KeyException => error.Message,
        _ => "The sample data could not be used. Check the folder and the disk, then try again.",
    };

    private static void Fill(SqliteConnection connection, int students, int feesEach, int receiptsEach)
    {
        Run(connection, $"""
            INSERT INTO app_user (id, username, display_name, role, created_at, created_by) VALUES (1, 'sample', 'Sample', 'SYSTEM', '{Now}', 1);
            INSERT INTO academic_year (id, label, start_date, end_date, is_current, created_at, created_by) VALUES (1, '2026-27', '2026-04-01', '2027-03-31', 1, '{Now}', 1);
            INSERT INTO financial_year (id, label, start_date, end_date, created_at, created_by) VALUES (1, '2026-27', '2026-04-01', '2027-03-31', '{Now}', 1);
            INSERT INTO fee_head (id, name, priority, created_at, created_by) VALUES (1, 'Tuition', 1, '{Now}', 1);
            INSERT INTO number_series (series, scope, next_number) VALUES ('RECEIPT', '2026-27', 1);
            """);

        using var add = connection.CreateCommand();
        add.CommandText = """
            INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, created_at, created_by)
            VALUES (@id, @admission, @name, @search, '2015-06-15', 'OTHER', '2026-04-01', @now, 1);
            """;

        for (var id = 1; id <= students; id++)
        {
            var name = $"{FirstNames[id % FirstNames.Length]} {LastNames[id / FirstNames.Length % LastNames.Length]} {id}";
            add.Parameters.Clear();
            add.Parameters.AddWithValue("@id", id);
            add.Parameters.AddWithValue("@admission", $"A{id:00000}");
            add.Parameters.AddWithValue("@name", name);
            add.Parameters.AddWithValue("@search", $"{name} a{id:00000}".ToLowerInvariant());
            add.Parameters.AddWithValue("@now", Now);
            add.ExecuteNonQuery();
        }

        var number = 1L;

        for (var student = 1; student <= students && feesEach > 0; student++)
        {
            // Four fees fall due each month from April.
            var charges = Enumerable.Range(0, feesEach)
                .Select(i => AddCharge(connection, student, 50_000, new DateOnly(2026, 4, 10).AddMonths(i / 4).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))
                .ToArray();

            for (var i = 0; i < receiptsEach; i++)
            {
                var receipt = AddReceipt(connection, number++, student, 150_000);

                for (var line = 0; line < 3; line++)
                {
                    AddLine(connection, receipt, line + 1, charges[(i * 3) + line], 50_000);
                }
            }
        }

        Run(connection, $"UPDATE number_series SET next_number = {number} WHERE series = 'RECEIPT';");
    }

    private static long AddCharge(SqliteConnection connection, long student, long paise, string due) => Scalar(
        connection,
        """
        INSERT INTO charge (student_id, fee_head_id, source, period_label, due_date, gross_paise, created_at, created_by)
        VALUES (@student, 1, 'PLAN', 'Sample', @due, @paise, @now, 1) RETURNING id;
        """,
        ("@student", student), ("@due", due), ("@paise", paise), ("@now", Now));

    private static long AddReceipt(SqliteConnection connection, long number, long student, long paise) => Scalar(
        connection,
        """
        INSERT INTO receipt (receipt_no, financial_year_id, academic_year_id, student_id, receipt_date, total_paise,
          balance_after_paise, mode, split_mode, print_snapshot_json, request_id, created_at, created_by)
        VALUES (@no, 1, 1, @student, @date, @paise, 0, 'CASH', 'A', '{}', @request, @now, 1) RETURNING id;
        """,
        ("@no", string.Create(CultureInfo.InvariantCulture, $"2026-27/{number:0000}")),
        ("@student", student), ("@date", Today), ("@paise", paise), ("@request", Guid.NewGuid().ToString("N")), ("@now", Now));

    private static void AddLine(SqliteConnection connection, long receipt, int line, long charge, long paise) => Scalar(
        connection,
        """
        INSERT INTO receipt_line (receipt_id, line_no, charge_id, head_name, period_label, amount_paise)
        VALUES (@receipt, @line, @charge, 'Tuition', 'Sample', @paise) RETURNING id;
        """,
        ("@receipt", receipt), ("@line", line), ("@charge", charge), ("@paise", paise));

    private static string Script()
    {
        using var stream = typeof(SampleData).Assembly.GetManifestResourceStream("0001_initial.sql")
            ?? throw new InvalidOperationException("The database script is missing from the program.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static void Run(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public static long Scalar(SqliteConnection connection, string sql, params (string Name, object Value)[] values)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;

        foreach (var (name, value) in values)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    // The sample data is opened with its password, never with a Windows login's copy of the key.
    private sealed class NoWindowsKey : IKeyProtector
    {
        public string UserId => "sample";

        public byte[] Protect(byte[] data) => throw new NotSupportedException();

        public byte[] Unprotect(byte[] data) => throw new NotSupportedException();
    }
}
