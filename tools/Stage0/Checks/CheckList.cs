using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SchoolManager.Stage0;

internal enum CheckStatus
{
    NotTested,
    Passed,
    Failed,
}

/// <summary>One row of the window. A <see cref="Question"/> is for a check that a person must judge.</summary>
internal sealed record CheckRow(string Id, string Title, string Help, string? Question = null);

internal sealed class CheckResult
{
    public CheckStatus Status { get; set; }

    public string Note { get; set; } = "";

    /// <summary>What an automatic check found. Never a password, key, path or name.</summary>
    public List<string> Details { get; set; } = [];
}

/// <summary>Everything that must still be there after the app or the PC is stopped.</summary>
internal sealed class Stage0State
{
    public bool VirtualMachine { get; set; }

    public Dictionary<string, CheckResult> Results { get; set; } = [];

    /// <summary>When "Keep saving" was last pressed, until "Check after restart" has looked at its data.</summary>
    public DateTime? SavingStarted { get; set; }

    public int GoodForceStops { get; set; }

    public List<string> PrinterDrivers { get; set; } = [];

    /// <summary>Key tests made on this PC, which therefore cannot be passed on this PC.</summary>
    public List<string> KeyTestsMadeHere { get; set; } = [];

    public CheckResult Result(string id) => Results.TryGetValue(id, out var found) ? found : Results[id] = new();
}

/// <summary>The rows (ARCHITECTURE.md section 13), and the file that remembers their results.</summary>
internal static class CheckList
{
    public const string SecondScreenRow = "second-screen";
    public const string SpeedRow = "speed";

    public static readonly IReadOnlyList<CheckRow> Rows =
    [
        new("start", "Starts and closes cleanly 20 times", "Small windows open and close by themselves. Wait until they stop."),
        new("database", "Locked database saves, reads and refuses a wrong key", "Uses made-up data."),
        new("stops", "Locked database survives 50 sudden stops during a save", "Takes a few minutes. Longer in the virtual machine."),
        new("windows-key", "Windows protects the key and gives it back (DPAPI)", "Uses a made-up key."),
        new("recovery-key", "Recovery Key opens a copy on the other PC",
            "First PC: press Save key test, choose a USB stick and write down the code. Second PC: press Open key test, choose the same folder and type the code."),
        new("force-stop", "Force-stop the virtual machine 3 times",
            "Virtual machine only. The steps are in README-STAGE0.md."),
        new("light", "Collect Fee sample, Light", "Open the sample.",
            "Does Light look right, with nothing cut off?"),
        new("dark", "Collect Fee sample, Dark", "In the sample, press Dark at the top.",
            "Does Dark look right, with nothing cut off?"),
        new("scale-100", "Collect Fee sample at 100%", "Windows Settings > System > Display > Scale 100%. Then open the sample.",
            "At 100%, does everything fit?"),
        new("scale-125", "Collect Fee sample at 125%", "Windows Settings > System > Display > Scale 125%. Then open the sample.",
            "At 125%, is nothing cut off?"),
        new("high-contrast", "High Contrast", "Press Left Alt + Left Shift + Print Screen, or use Windows Settings > Accessibility > Contrast themes. Open the sample, then switch it off again.",
            "With High Contrast on, can you read every part and see where you are?"),
        new("tab-order", "Tab order", "In the sample, press Tab again and again.",
            "Does Tab go: Student, Amount received, Fill, Paid by, Reference, Also pay January, Change split, Save and print?"),
        new("window-buttons", "Minimise, maximise and close", "Use the three buttons at the top right of the sample.",
            "Do all three work, with nothing lost off the screen when maximised?"),
        new(SecondScreenRow, "Maximise on the second screen", "Drag the sample to the second screen and maximise it.",
            "Is nothing lost off the edges of the second screen?"),
        new("a4-print", "Hindi A4 receipt on the HP LaserJet 1005", "Choose the printer at the top, then press Print.",
            "Is the page complete, at true size, with correct Hindi?"),
        new("a4-pdf", "A4 receipt saved as a PDF", "Press Save PDF. Open the file in two viewers, for example Edge and Chrome.",
            "Does the Hindi look right in both viewers?"),
        new("receipt-80mm", "80mm sample at true size on A4", "Press Print 80mm, then measure the printed width with a ruler.",
            "Is the black and white receipt correct, 72 mm wide, with small Hindi that can be read?"),
        new(SpeedRow, "Speed", "Close the app, open it again and run this first. It fills a large made-up school and times it, which takes several minutes."),
    ];

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    /// <summary>
    /// The saved results, or empty ones. A file that cannot be read is kept under another name and
    /// <paramref name="problem"/> says so.
    /// </summary>
    public static Stage0State Load(string file, out string? problem)
    {
        problem = null;

        try
        {
            if (!File.Exists(file))
            {
                return new();
            }

            return JsonSerializer.Deserialize<Stage0State>(File.ReadAllText(file), Options) ?? throw new JsonException();
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            problem = "The earlier results could not be read, so the list starts empty.";

            try
            {
                File.Move(file, file + ".unreadable", overwrite: true);
            }
            catch (Exception moving) when (moving is IOException or UnauthorizedAccessException)
            {
            }

            return new();
        }
    }

    /// <summary>Written beside the file and renamed, so a force-stop leaves the old or the new one.</summary>
    public static void Save(string file, Stage0State state) => WriteWhole(file, JsonSerializer.Serialize(state, Options));

    public static void WriteWhole(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var temporary = file + ".tmp";

        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(Encoding.UTF8.GetBytes(text));
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, file, overwrite: true);
    }
}
