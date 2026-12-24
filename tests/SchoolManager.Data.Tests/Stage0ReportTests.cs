using SchoolManager.Data.Keys;
using SchoolManager.Stage0;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TASK-008: the Stage 0 results, report, force-stop rules and key checks, which need no screen.</summary>
public sealed class Stage0ReportTests : IDisposable
{
    private static readonly DateTime Started = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Rebooted = Started.AddMinutes(5);
    private static readonly PcInfo Pc = new("Windows 11 (version 10.0.26100.0)", 7.9, "Sample CPU", 8, 125, "1366x768");

    private readonly string _folder = Directory.CreateTempSubdirectory("stage0-report-").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    private static DataState Good(long receipts) => new(true, receipts, $"Good: {receipts} receipts.");

    private static string Stop(Stage0State state, DataState data, long writtenDown, DateTime booted)
    {
        state.SavingStarted = Started;
        return PowerCut.Judge(state, data, writtenDown, booted);
    }

    [Fact]
    public void Three_good_force_stops_pass_and_no_fewer()
    {
        var state = new Stage0State();

        Stop(state, Good(100), 100, Rebooted);
        Stop(state, Good(200), 150, Rebooted);
        Assert.Equal(CheckStatus.NotTested, state.Result("force-stop").Status);

        Assert.Contains("3 of 3", Stop(state, Good(300), 300, Rebooted));
        Assert.Equal(CheckStatus.Passed, state.Result("force-stop").Status);
        Assert.Null(state.SavingStarted);
    }

    // TEST-023: fewer receipts than the number written down means a confirmed receipt was lost.
    [Fact]
    public void A_lost_receipt_fails_and_stays_failed_until_the_test_is_started_again()
    {
        var state = new Stage0State();

        Assert.StartsWith("FAILED. ", Stop(state, Good(99), 100, Rebooted));
        Stop(state, Good(100), 1, Rebooted);
        Stop(state, Good(100), 1, Rebooted);
        Stop(state, Good(100), 1, Rebooted);
        Assert.Equal(CheckStatus.Failed, state.Result("force-stop").Status);

        PowerCut.StartAgain(state, Path.Combine(_folder, "power-cut"));

        Assert.Equal(CheckStatus.NotTested, state.Result("force-stop").Status);
        Assert.Equal(0, state.GoodForceStops);
        Assert.Contains(state.Result("force-stop").Details, d => d.Contains("FAILED. "));
    }

    [Fact]
    public void A_check_without_a_restart_does_not_count()
    {
        var state = new Stage0State();

        Assert.Contains("does not count", Stop(state, Good(10), 10, Started.AddHours(-1)));

        Assert.Equal(0, state.GoodForceStops);
        Assert.False(PowerCut.RestartedSince(Started, Started.AddHours(-1)));
        Assert.True(PowerCut.RestartedSince(Started, Rebooted));
    }

    // BUG-033: pressing the check too early stops the saving, so a restart after that proves nothing.
    [Fact]
    public void A_restart_after_saving_was_stopped_does_not_count()
    {
        var state = new Stage0State();

        Assert.Contains(PowerCut.SavingStopped, Stop(state, Good(100), 100, Started.AddHours(-1)));
        PowerCut.Judge(state, Good(100), 100, Rebooted);

        Assert.Equal(0, state.GoodForceStops);
    }

    // BUG-035: damaged data is kept to be studied, and saving starts again with new data.
    [Fact]
    public void Starting_again_after_damaged_data_keeps_it_aside_and_saves_new_data()
    {
        var folder = Path.Combine(_folder, "power-cut");
        Assert.Null(CrashCheck.Prepare(folder, neededFreeBytes: 0));
        var damaged = Enumerable.Repeat((byte)7, 8192).ToArray();
        File.WriteAllBytes(Path.Combine(folder, SampleData.FileName), damaged);
        Assert.NotNull(CrashCheck.Prepare(folder, neededFreeBytes: 0));

        PowerCut.StartAgain(new Stage0State(), folder);

        Assert.Null(CrashCheck.Prepare(folder, neededFreeBytes: 0));
        Assert.True(CrashCheck.Check(folder).Good);
        var aside = Assert.Single(Directory.GetDirectories(_folder, "power-cut-old-*"));
        Assert.Equal(damaged, File.ReadAllBytes(Path.Combine(aside, SampleData.FileName)));
    }

    [Fact]
    public void A_check_before_keep_saving_does_not_count()
    {
        var state = new Stage0State();

        Assert.Contains(PowerCut.PressKeepSaving, PowerCut.Judge(state, Good(10), 10, Rebooted));
        Assert.Equal(0, state.GoodForceStops);
    }

    [Theory]
    [InlineData("1234", true)]
    [InlineData(" 1,234 ", true)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("-5", false)]
    [InlineData("12.5", false)]
    public void The_written_number_is_a_whole_number(string typed, bool accepted)
    {
        Assert.Equal(accepted, PowerCut.TryReadNumber(typed, out var number));
        Assert.True(!accepted || number == 1234);
    }

    [Fact]
    public void Results_are_still_there_after_the_app_is_stopped()
    {
        var file = Path.Combine(_folder, "results.json");
        var state = new Stage0State { VirtualMachine = true, SavingStarted = Started, GoodForceStops = 2 };
        state.Result("light").Status = CheckStatus.Passed;
        state.Result("light").Note = "हाँ, ठीक";

        CheckList.Save(file, state);
        var loaded = CheckList.Load(file, out var problem);

        Assert.Null(problem);
        Assert.True(loaded.VirtualMachine);
        Assert.Equal(Started, loaded.SavingStarted);
        Assert.Equal(2, loaded.GoodForceStops);
        Assert.Equal(CheckStatus.Passed, loaded.Result("light").Status);
        Assert.Equal("हाँ, ठीक", loaded.Result("light").Note);
    }

    [Fact]
    public void A_damaged_results_file_is_kept_and_a_new_list_starts()
    {
        var file = Path.Combine(_folder, "results.json");
        File.WriteAllText(file, "{ half");

        var state = CheckList.Load(file, out var problem);

        Assert.NotNull(problem);
        Assert.Empty(state.Results);
        Assert.Equal("{ half", File.ReadAllText(file + ".unreadable"));
    }

    [Fact]
    public void The_report_lists_the_PC_and_every_row()
    {
        var state = new Stage0State();
        state.PrinterDrivers.Add("HP LaserJet 1005");
        state.Result("a4-print").Status = CheckStatus.Failed;
        state.Result("a4-print").Note = "page cut\r\nat the bottom";

        var report = ReportWriter.Write(state, Pc, twoScreens: false, Started);

        Assert.Contains("Windows: Windows 11 (version 10.0.26100.0)", report);
        Assert.Contains("Memory: 7.9 GB", report);
        Assert.Contains("Processor: Sample CPU (8 threads)", report);
        Assert.Contains("Screen: 1366x768 at 125% scaling", report);
        Assert.Contains("Printer driver: HP LaserJet 1005", report);
        Assert.Contains("[Failed] Hindi A4 receipt on the HP LaserJet 1005", report);
        Assert.Contains("Note: page cut at the bottom", report);
        Assert.Contains("(this PC has one screen)", report);
        Assert.All(CheckList.Rows, row => Assert.Contains(row.Title, report));
    }

    // BUG-034: the memory target is judged like the time targets.
    [Theory]
    [InlineData(350, "Passed")]
    [InlineData(351, "Failed")]
    public void Too_much_memory_fails_the_speed_check(int megabytes, string expected) =>
        Assert.Equal(expected, SpeedCheck.Judge(["Data", SpeedCheck.MemoryLine(megabytes)]).ToString());

    [Fact]
    public void A_speed_check_that_could_not_run_is_not_tested() =>
        Assert.Equal(CheckStatus.NotTested, SpeedCheck.Judge([SampleData.DiskFull]));

    [Fact]
    public void Speed_in_the_virtual_machine_does_not_count()
    {
        var state = new Stage0State { VirtualMachine = true };
        state.Result(CheckList.SpeedRow).Status = CheckStatus.Passed;

        Assert.Contains($"[{ReportWriter.DoesNotCount}] Speed", ReportWriter.Write(state, Pc, twoScreens: true, Started));
    }

    [Theory]
    [InlineData(19045, "stage0-report-windows-10.txt")]
    [InlineData(26100, "stage0-report-windows-11.txt")]
    public void Each_PC_names_its_own_report(int build, string name) =>
        Assert.Equal(name, ReportWriter.FileName(new Version(10, 0, build)));

    [Fact]
    public void The_locked_database_check_passes_and_leaves_nothing()
    {
        Assert.Equal(CheckStatus.Passed, DatabaseChecks.LockedDatabase(_folder).Status);
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
    }

    [Fact]
    public void The_Windows_key_check_fails_in_plain_words_if_the_key_is_not_given_back()
    {
        Assert.Equal(CheckStatus.Passed, DatabaseChecks.WindowsKey(_folder, new StandIn()).Status);

        var changed = DatabaseChecks.WindowsKey(_folder, new StandIn { Spoil = true });

        Assert.Equal(CheckStatus.Failed, changed.Status);
        Assert.DoesNotContain(_folder, changed.Message);
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
    }

    // TEST-026. "Another PC" is one that did not make the test.
    [Fact]
    public void The_key_test_opens_only_with_its_code_and_counts_only_on_another_PC()
    {
        var (code, id) = DatabaseChecks.SaveKeyTest(_folder, new StandIn());

        CheckOutcome Open(string folder, string typed, params string[] madeHere) =>
            DatabaseChecks.OpenKeyTest(folder, typed, new StandIn(), madeHere);

        Assert.Equal(CheckStatus.Passed, Open(_folder, code.ToLowerInvariant()).Status);
        Assert.Equal(CheckStatus.Passed, Open(Path.Combine(_folder, DatabaseChecks.KeyTestFolder), code).Status);
        Assert.Equal(new CheckOutcome(CheckStatus.NotTested, DatabaseChecks.SamePc), Open(_folder, code, id));
        Assert.Equal(CheckStatus.Failed, Open(_folder, RecoveryKey.Create().PrintedForm).Status);
        Assert.Equal(
            new CheckOutcome(CheckStatus.NotTested, DatabaseChecks.NoKeyTest),
            Open(Path.Combine(_folder, "elsewhere"), code));

        // The code is written down by the person and kept nowhere.
        var bare = code.Replace("-", "");
        Assert.All(
            Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories),
            file => Assert.DoesNotContain(bare, File.ReadAllText(file)));
    }

    private sealed class StandIn : IKeyProtector
    {
        public bool Spoil { get; init; }

        public string UserId => "S-1-5-21-1";

        public byte[] Protect(byte[] data) => [.. data.Select(b => (byte)(b ^ 0x5A))];

        public byte[] Unprotect(byte[] data) =>
            Spoil ? throw new System.Security.Cryptography.CryptographicException() : Protect(data);
    }
}
