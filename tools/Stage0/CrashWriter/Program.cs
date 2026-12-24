using Microsoft.Data.Sqlite;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using SchoolManager.Stage0;

// CrashWriter <folder>
// Saves receipts into the sample data in <folder>, one transaction each, until it is stopped.
// It writes "saved N" after receipt N is confirmed on disk.
const int MostReceipts = 200_000; // So that "Keep saving" left running cannot fill the disk.
const long LeastFreeBytes = 500L * 1024 * 1024;

if (args is not [var folder])
{
    Console.Error.WriteLine("Give the folder of the sample data.");
    return 1;
}

// The program that started this one holds its input open. If that program ends, so does this one.
if (Console.IsInputRedirected)
{
    new Thread(() =>
    {
        while (Console.In.Read() >= 0)
        {
        }

        Environment.Exit(0);
    }) { IsBackground = true }.Start();
}

try
{
    using var connection = SampleData.Open(folder);
    var random = new Random();

    while (true)
    {
        var number = SampleData.SaveReceipt(connection, random);
        Console.WriteLine($"saved {number}");

        if (number >= MostReceipts)
        {
            Console.WriteLine($"Stopped after {MostReceipts:N0} receipts. That is enough for this test.");
            return 0;
        }

        if (number % 1000 == 0 && SampleData.FreeBytes(folder) < LeastFreeBytes)
        {
            Console.WriteLine(SampleData.DiskFull);
            return 2;
        }
    }
}
catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException
    or DatabaseException or KeyException)
{
    Console.WriteLine(SampleData.PlainMessage(error));
    return 2;
}
