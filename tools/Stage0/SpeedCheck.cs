using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;

namespace SchoolManager.Stage0;

/// <summary>
/// Times the daily actions on a large school's worth of made-up data (ARCHITECTURE.md section 12),
/// and records the PC it ran on (TEST-022).
/// </summary>
internal static class SpeedCheck
{
    public const int Students = 5_000;
    public const int FeesEach = 48; // About 240,000 fees.
    public const int ReceiptsEach = 8; // 40,000 receipts.

    private const long NeededFreeBytes = 1024L * 1024 * 1024;
    private const int Times = 5;

    /// <summary>
    /// Fills new data in <paramref name="folder"/>, times it and removes it. The lines returned are
    /// the report, or one plain message if the check could not run.
    /// </summary>
    public static IReadOnlyList<string> Run(
        string folder,
        int students = Students,
        long neededFreeBytes = NeededFreeBytes,
        Action<string>? progress = null)
    {
        try
        {
            Directory.CreateDirectory(folder);

            if (SampleData.FreeBytes(folder) < neededFreeBytes)
            {
                return [SampleData.DiskFull];
            }

            progress?.Invoke("Filling the sample data. This takes a few minutes.");
            var filling = Stopwatch.StartNew();
            SampleData.Create(folder, students, FeesEach, ReceiptsEach);
            filling.Stop();

            progress?.Invoke("Timing.");

            // A new connection, so nothing is kept in memory from filling.
            using var connection = SampleData.Open(folder);
            var random = new Random(1);

            var report = new List<string>
            {
                $"Data: {students:N0} students, {students * FeesEach:N0} fees, {students * ReceiptsEach:N0} receipts "
                    + $"(filled in {filling.Elapsed.TotalSeconds:N0} seconds).",
                Line("Student search", 300, () => Rows(
                    connection,
                    "SELECT id, admission_no, full_name FROM student WHERE status = 'ACTIVE' AND search_text LIKE @word ORDER BY full_name COLLATE NOCASE LIMIT 50;",
                    ("@word", "%sharma%"))),
                Line("One student's fees", null, () => Rows(
                    connection,
                    "SELECT * FROM v_charge_balance WHERE student_id = @id ORDER BY due_date;",
                    ("@id", random.Next(1, students + 1)))),
                Line("Unpaid list", 3000, () => Rows(
                    connection,
                    """
                    SELECT s.id, s.admission_no, s.full_name, sum(d.owed_paise) FROM v_student_dues d
                    JOIN student s ON s.id = d.student_id WHERE d.due_date <= @today
                    GROUP BY s.id ORDER BY sum(d.owed_paise) DESC;
                    """,
                    ("@today", "2026-12-24"))),
                Line("Save a receipt (without printing)", 2000, () => SampleData.SaveReceipt(connection, random)),
            };

            using var me = Process.GetCurrentProcess();
            me.Refresh();
            report.Add($"Most memory used by this test app: {me.PeakWorkingSet64 / 1024 / 1024:N0} MB (target in normal use: 350 MB).");
            return report;
        }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException or DatabaseException or KeyException)
        {
            return [SampleData.PlainMessage(error)];
        }
        finally
        {
            SampleData.Delete(folder);
        }
    }

    /// <summary>Adds a dated section to a text file, headed by the PC it ran on.</summary>
    public static void Save(string file, string title, IEnumerable<string> lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024.0 * 1024 * 1024);

        File.AppendAllLines(file,
        [
            $"=== {title}, {DateTime.Now.ToString("d MMM yyyy, h:mm tt", CultureInfo.InvariantCulture)} ===",
            $"Windows: {RuntimeInformation.OSDescription}",
            string.Create(CultureInfo.InvariantCulture, $"Memory: {memory:0.0} GB"),
            $"Processor: {Processor()} ({Environment.ProcessorCount} threads)",
            .. lines,
            "",
        ]);
    }

    internal static string Processor()
    {
        if (OperatingSystem.IsWindows())
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? "unknown";
        }

        const string Info = "/proc/cpuinfo";
        var name = File.Exists(Info) ? File.ReadLines(Info).FirstOrDefault(l => l.StartsWith("model name", StringComparison.Ordinal)) : null;
        return name?.Split(':', 2)[1].Trim() ?? "unknown";
    }

    private static void Rows(SqliteConnection connection, string sql, (string Name, object Value) value)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue(value.Name, value.Value);
        using var reader = command.ExecuteReader();
        var row = new object[reader.FieldCount];

        while (reader.Read())
        {
            reader.GetValues(row);
        }
    }

    // The slowest of a few runs counts against the target.
    private static string Line(string name, int? targetMilliseconds, Action action)
    {
        var taken = new long[Times];

        for (var i = 0; i < Times; i++)
        {
            var clock = Stopwatch.StartNew();
            action();
            taken[i] = clock.ElapsedMilliseconds;
        }

        var worst = taken.Max();
        var verdict = targetMilliseconds is { } target
            ? $" Target {target:N0} ms: {(worst <= target ? "met" : "NOT MET")}."
            : "";

        return $"{name}: slowest {worst:N0} ms of {Times} runs.{verdict}";
    }
}
