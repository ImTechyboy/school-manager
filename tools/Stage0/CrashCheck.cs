using System.IO;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.Sqlite;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;

namespace SchoolManager.Stage0;

internal sealed record DataState(bool Good, long Receipts, string Message);

internal sealed record CrashResult(int Rounds, int GoodRounds, long Receipts, string Message)
{
    public bool Passed => GoodRounds == Rounds;
}

/// <summary>Stops CrashWriter suddenly, again and again, and checks what it left behind (TEST-021).</summary>
internal static class CrashCheck
{
    private const long NeededFreeBytes = 500L * 1024 * 1024;

    /// <summary>CrashWriter is built beside the program that uses it.</summary>
    public static string Writer => Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "CrashWriter.exe" : "CrashWriter");

    /// <summary>
    /// Checks the data after any stop: the database is sound, every receipt has all its lines, and
    /// the receipt numbers have no gaps.
    /// </summary>
    public static DataState Check(string folder)
    {
        if (!SampleData.Exists(folder))
        {
            return new(false, 0, "There is no sample data to check. Press Keep saving first.");
        }

        try
        {
            using var connection = SampleData.Open(folder);

            using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA integrity_check;";

                if (command.ExecuteScalar() is not "ok")
                {
                    return new(false, 0, "The database is damaged.");
                }

                command.CommandText = "PRAGMA foreign_key_check;";
                using var broken = command.ExecuteReader();

                if (broken.Read())
                {
                    return new(false, 0, "Some rows point to rows that are not there.");
                }
            }

            var receipts = SampleData.Scalar(connection, "SELECT count(*) FROM receipt;");

            var half = SampleData.Scalar(
                connection,
                """
                SELECT count(*) FROM receipt r
                WHERE r.total_paise IS NOT (SELECT sum(l.amount_paise) FROM receipt_line l WHERE l.receipt_id = r.id);
                """);

            // A fee saved without its receipt line would also be half a payment.
            var alone = SampleData.Scalar(
                connection,
                "SELECT count(*) FROM charge c WHERE NOT EXISTS (SELECT 1 FROM receipt_line l WHERE l.charge_id = c.id);");

            var highest = SampleData.Scalar(connection, "SELECT ifnull(max(CAST(substr(receipt_no, 9) AS INTEGER)), 0) FROM receipt;");
            var next = SampleData.Scalar(connection, "SELECT next_number FROM number_series WHERE series = 'RECEIPT';");

            if (half > 0 || alone > 0)
            {
                return new(false, receipts, $"Half saved: {half} receipts do not match their lines, and {alone} fees have no receipt.");
            }

            // Numbers cannot repeat, so these two show that none is missing.
            return highest == receipts && next == receipts + 1
                ? new(true, receipts, $"Good: {receipts} receipts, each whole, with no missing number.")
                : new(false, receipts, $"A receipt number is missing: {receipts} receipts, highest number {highest}, next {next}.");
        }
        catch (Exception error) when (error is SqliteException or DatabaseException or KeyException or IOException or UnauthorizedAccessException)
        {
            return new(false, 0, SampleData.PlainMessage(error));
        }
    }

    /// <summary>
    /// Makes new data in <paramref name="folder"/>, then starts and kills the writer
    /// <paramref name="rounds"/> times. The data is removed afterwards.
    /// </summary>
    public static CrashResult Run(string folder, int rounds, string writer, Action<string>? progress = null)
    {
        var good = 0;
        var receipts = 0L;

        try
        {
            Directory.CreateDirectory(folder);

            if (SampleData.FreeBytes(folder) < NeededFreeBytes)
            {
                return new(rounds, 0, 0, SampleData.DiskFull);
            }

            // The fees of a "payment" are made with it, so the sample starts with students alone.
            SampleData.Create(folder, students: 20, feesEach: 0, receiptsEach: 0);
            var random = new Random();

            for (var round = 1; round <= rounds; round++)
            {
                var saved = SaveUntilKilled(folder, writer, TimeSpan.FromMilliseconds(random.Next(0, 300)));
                var state = Check(folder);

                // A receipt that was confirmed before the stop must still be there.
                if (saved is null || !state.Good || state.Receipts < saved)
                {
                    var why = saved is null ? "The writer did not save anything."
                        : state.Good ? $"Receipt {saved} was confirmed and is gone."
                        : state.Message;

                    return new(rounds, good, state.Receipts, $"Stop {round} failed. {why}");
                }

                receipts = state.Receipts;
                good++;
                progress?.Invoke($"{round} of {rounds} sudden stops left good data.");
            }

            return new(rounds, good, receipts, $"{good} of {rounds} sudden stops left good data ({receipts} receipts).");
        }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException
            or DatabaseException or KeyException or System.ComponentModel.Win32Exception)
        {
            return new(rounds, good, receipts, SampleData.PlainMessage(error));
        }
        finally
        {
            SampleData.Delete(folder);
        }
    }

    /// <summary>Starts the writer. Its input is held open, so that it ends if this program does.</summary>
    public static Process Start(string folder, string writer, Action<string> said)
    {
        var process = new Process
        {
            StartInfo = new ProcessStartInfo(writer, [folder])
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            },
        };
        process.OutputDataReceived += (_, line) =>
        {
            if (line.Data is { } text)
            {
                said(text);
            }
        };
        process.Start();
        process.BeginOutputReadLine();
        return process;
    }

    // Returns the last receipt the writer confirmed, or null if it confirmed none.
    private static long? SaveUntilKilled(string folder, string writer, TimeSpan after)
    {
        long last = 0;
        using var first = new ManualResetEventSlim();

        using var process = Start(folder, writer, line =>
        {
            if (line.StartsWith("saved ", StringComparison.Ordinal))
            {
                Interlocked.Exchange(ref last, long.Parse(line.AsSpan(6), CultureInfo.InvariantCulture));
                first.Set();
            }
        });

        var started = first.Wait(TimeSpan.FromSeconds(60));
        Thread.Sleep(after);
        process.Kill();

        // Also waits until everything the writer wrote has been read.
        process.WaitForExit();
        return started ? Interlocked.Read(ref last) : null;
    }
}
