using SchoolManager.Application.Common;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using SchoolManager.TestSchool;

// Makes a made-up school in the normal data folder, for testers. Never given to schools.
// With --large it is the large set for the speed and memory check (TEST-203), which takes a while.
// With --stage2 it is a small school with exams, results, unpaid fees and two staff, for the hand checks of a new year and a salary month.
// Started by a double-click, it asks which, and stays open so that the passwords can be read.
var asks = args.Length == 0 && !Console.IsInputRedirected;
var large = args is ["--large"];
var stage2 = args is ["--stage2"];

if (args.Length > 0 && !large && !stage2)
{
    Console.WriteLine("Use no words for the small test school, --large for the large set, or --stage2 for the school of the new year and salary checks.");
    return 1;
}

if (!OperatingSystem.IsWindows())
{
    Console.WriteLine("This needs Windows.");
    return 1;
}

if (asks)
{
    Console.WriteLine("Type L and press Enter for the large set, which takes 15 minutes or more.");
    Console.WriteLine("Type S and press Enter for the school of the new year and salary checks (Stage 2).");
    Console.WriteLine("Press Enter alone for the small test school.");
    var chosen = Console.ReadLine()?.Trim();
    large = string.Equals(chosen, "L", StringComparison.OrdinalIgnoreCase);
    stage2 = string.Equals(chosen, "S", StringComparison.OrdinalIgnoreCase);
}

var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SchoolManager");

var result = await MakeAsync();

if (asks)
{
    Console.WriteLine();
    Console.WriteLine(result == 0 ? "Write these down, then press Enter to close." : "Press Enter to close.");
    Console.ReadLine();
}

return result;

async Task<int> MakeAsync()
{
    try
    {
        IReadOnlyList<string> more = [];
        MadeSchool? made;

        if (stage2)
        {
            var set = await Stage2Set.MakeAsync(root, new DpapiProtector(), new SystemClock(), "1.0.0", progress: Console.WriteLine);
            (made, more) = (set?.School, set?.Summary ?? []);
        }
        else
        {
            made = large
                ? await LargeSet.MakeAsync(root, new DpapiProtector(), new SystemClock(), "1.0.0", progress: Console.WriteLine)
                : SchoolMaker.Make(root, new DpapiProtector(), new SystemClock(), "1.0.0");
        }

        if (made is null)
        {
            Console.WriteLine($"There is already data or a key in {root}. Nothing was changed.");
            return 1;
        }

        Console.WriteLine($"Made \"{(large || stage2 ? LargeSet.SchoolName : SchoolMaker.SchoolName)}\" in {root}.");
        Console.WriteLine();

        foreach (var user in made.Users)
        {
            Console.WriteLine($"{user.Role,-15} username: {user.Username,-12} password: {user.Password}"
                + (user.Pin is null ? "  (chooses a new one and a PIN at first login)" : $"  PIN: {user.Pin}"));
        }

        Console.WriteLine();
        Console.WriteLine($"Backup password:     {made.BackupPassword}");
        Console.WriteLine($"Recovery Key:        {made.RecoveryKey}");
        Console.WriteLine($"Password reset code: {made.ResetCode}");

        if (more.Count > 0)
        {
            Console.WriteLine();

            foreach (var line in more)
            {
                Console.WriteLine(line);
            }
        }

        return 0;
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or KeyException or DatabaseException
        or InvalidOperationException)
    {
        Console.WriteLine($"The test school could not be made. {error.Message}");
        return 1;
    }
}
