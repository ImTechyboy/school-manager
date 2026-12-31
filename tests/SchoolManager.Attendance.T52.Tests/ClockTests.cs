using System.Text.RegularExpressions;
using SchoolManager.Attendance.Contracts;
using Xunit;

namespace SchoolManager.Attendance.T52.Tests;

/// <summary>TEST-187 and TEST-188 (no new IDs): the clock requests of the T-52 against the pretend machine (TASK-082).</summary>
public sealed class ClockTests
{
    private static readonly T52Options Quick = new()
    {
        Connect = TimeSpan.FromSeconds(2),
        Idle = TimeSpan.FromMilliseconds(600),
        TrailingGrace = TimeSpan.FromMilliseconds(100),
    };

    private static T52Adapter Reader(FakeT52Machine machine) => new("127.0.0.1", machine.Port, Quick);

    private static byte[] Hex(string text) => Convert.FromHexString(text);

    [Fact]
    public void The_five_clock_requests_are_exactly_those_of_the_protocol_notes()
    {
        Assert.Equal(Hex("55AA010079190E010400000000" + "00A501"), T52ClockRequests.ReadClock());
        Assert.Equal(Hex("55AA010079190B01000000000000" + "9E01"), T52ClockRequests.Pause());
        Assert.Equal(Hex("55AA010079190F010400000000" + "00A601"), T52ClockRequests.SetPartOne());
        Assert.Equal(Hex("55AA010079190C01000000000000" + "9F01"), T52ClockRequests.Resume());
        Assert.Equal(Hex("5AA50100EA67C43247" + "03"), T52ClockRequests.SetPartTwo(new DateTime(2026, 12, 28, 0, 20, 58)));
        Assert.Equal(Hex("A55A01008C68C432EA02"), T52ClockRequests.TimeReply(new DateTime(2026, 12, 28, 0, 23, 40)));
        Assert.Equal(new DateTime(2026, 12, 28, 0, 23, 40), T52ClockRequests.ReadTimeReply(Hex("A55A01008C68C432EA02")));
        Assert.Null(T52ClockRequests.ReadTimeReply(Hex("A55A01008C68C432EA03")));
    }

    [Fact]
    public void The_clock_source_names_exactly_four_commands_and_the_reader_none_of_them()
    {
        var folder = Path.Combine(FindRoot(), "src", "SchoolManager.Attendance.T52");
        var clock = File.ReadAllText(Path.Combine(folder, "T52ClockRequests.cs"));
        var codes = Regex.Matches(clock, @"Code = (0x[0-9A-Fa-f]+)").Select(m => m.Groups[1].Value).Order().ToArray();

        Assert.Equal(["0x010B", "0x010C", "0x010E", "0x010F"], codes);

        var reader = string.Join('\n', new[] { "T52Requests.cs", "T52Exchange.cs", "T52Frames.cs" }.Select(name => File.ReadAllText(Path.Combine(folder, name))));

        foreach (var code in codes)
        {
            Assert.DoesNotContain(code, reader, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain("Reset", clock, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Delete", clock, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_clock_is_read_and_the_connection_test_shows_it()
    {
        await using var machine = new FakeT52Machine([]) { Clock = new DateTime(2026, 12, 28, 0, 23, 40) };

        var read = await Reader(machine).ReadClockAsync(TestContext.Current.CancellationToken);
        var test = await Reader(machine).TestConnectionAsync(TestContext.Current.CancellationToken);

        Assert.True(read.Succeeded);
        Assert.Equal(new DateTime(2026, 12, 28, 0, 23, 40), read.Time);
        Assert.Equal(DateTimeKind.Unspecified, read.Time!.Value.Kind);
        Assert.Equal(read.Time, test.MachineTime);
        Assert.False(machine.Paused);
    }

    [Fact]
    public async Task Fix_clock_sends_open_pause_set_resume_and_reads_the_clock_back_in_that_order()
    {
        await using var machine = new FakeT52Machine([]) { Clock = new DateTime(2020, 5, 5, 9, 0, 0) };
        var pc = new DateTime(2026, 12, 28, 10, 15, 30);

        var fix = await Reader(machine).FixClockAsync(() => pc, TestContext.Current.CancellationToken);

        Assert.True(fix.Succeeded, fix.Message);
        Assert.True(fix.Resumed);
        Assert.Equal(pc, machine.Clock);
        Assert.Equal(pc, fix.MachineTime);
        Assert.False(machine.Paused);

        // First link: both opens, pause, part 1, part 2, resume. A new link: both opens, the clock read.
        await WaitForAsync(() => machine.Requests.Count >= 10);
        Assert.Equal(
            [
                T52Requests.OpenFirst(), T52Requests.OpenSecond(), T52ClockRequests.Pause(), T52ClockRequests.SetPartOne(),
                T52ClockRequests.SetPartTwo(pc), T52ClockRequests.Resume(),
                T52Requests.OpenFirst(), T52Requests.OpenSecond(), T52ClockRequests.ReadClock(),
            ],
            machine.Requests.ToArray());
    }

    [Fact]
    public async Task Part_two_is_never_sent_before_the_acknowledgement_of_part_one()
    {
        await using var machine = new FakeT52Machine([]) { Piece = 1, PieceDelay = TimeSpan.FromMilliseconds(2) };

        var fix = await Reader(machine).FixClockAsync(() => new DateTime(2026, 12, 28, 11, 0, 0), TestContext.Current.CancellationToken);

        Assert.True(fix.Succeeded, fix.Message);
        Assert.Single(machine.SetFrames);
    }

    [Fact]
    public async Task Part_two_waits_for_the_acknowledgement_of_part_one()
    {
        await using var machine = new FakeT52Machine([]) { PartOneAckDelay = TimeSpan.FromMilliseconds(300) };

        var fix = await Reader(machine).FixClockAsync(() => new DateTime(2026, 12, 28, 11, 0, 0), TestContext.Current.CancellationToken);

        Assert.True(fix.Succeeded, fix.Message);
        Assert.False(machine.PartTwoCameEarly);
    }

    [Fact]
    public async Task A_cancel_after_the_pause_still_resumes_the_machine()
    {
        await using var machine = new FakeT52Machine([]) { PartOneAckDelay = TimeSpan.FromSeconds(5) };
        using var stop = new CancellationTokenSource();
        var task = Reader(machine).FixClockAsync(() => new DateTime(2026, 12, 28, 11, 0, 0), stop.Token);

        await WaitForAsync(() => machine.Paused);
        await stop.CancelAsync();
        var fix = await task;

        Assert.False(fix.Succeeded);
        Assert.True(fix.Resumed);
        Assert.False(machine.Paused);
        Assert.Contains("stopped", fix.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cancel_while_the_pause_is_still_being_answered_does_not_take_that_answer_for_the_resume()
    {
        await using var machine = new FakeT52Machine([]) { PauseAnswerDelay = TimeSpan.FromMilliseconds(300), ResumeTakenDelay = TimeSpan.FromMilliseconds(150) };
        using var stop = new CancellationTokenSource();
        var task = Reader(machine).FixClockAsync(() => new DateTime(2026, 12, 28, 11, 0, 0), stop.Token);

        await WaitForAsync(() => machine.Paused);
        await stop.CancelAsync();
        var fix = await task;

        Assert.False(fix.Succeeded);
        Assert.True(fix.Resumed);
        Assert.False(machine.Paused);
    }

    [Fact]
    public async Task A_refused_pause_and_a_first_resume_that_gets_no_reply_still_end_with_a_resume()
    {
        await using var machine = new FakeT52Machine([]) { RefusePause = true, ResumeIgnored = 1 };

        var fix = await Reader(machine).FixClockAsync(() => new DateTime(2026, 12, 28, 11, 0, 0), TestContext.Current.CancellationToken);

        Assert.False(fix.Succeeded);
        Assert.True(fix.Resumed);
        Assert.False(machine.Paused);
    }

    [Fact]
    public async Task A_cancel_after_part_one_and_a_first_resume_that_gets_no_reply_still_end_with_a_resume()
    {
        await using var machine = new FakeT52Machine([]) { PartOneAckDelay = TimeSpan.FromSeconds(1), ResumeIgnored = 1 };
        using var stop = new CancellationTokenSource();
        var task = Reader(machine).FixClockAsync(() => new DateTime(2026, 12, 28, 11, 0, 0), stop.Token);

        await WaitForAsync(() => machine.Requests.Any(request => request[6] == 0x0F));
        await stop.CancelAsync();
        var fix = await task;

        Assert.False(fix.Succeeded);
        Assert.True(fix.Resumed);
        Assert.False(machine.Paused);
    }

    [Fact]
    public async Task A_clock_that_was_set_but_cannot_be_read_back_says_so()
    {
        await using var machine = new FakeT52Machine([]) { SilentClockRead = true };

        var fix = await Reader(machine).FixClockAsync(() => new DateTime(2026, 12, 28, 11, 0, 0), TestContext.Current.CancellationToken);

        Assert.False(fix.Succeeded);
        Assert.True(fix.Resumed);
        Assert.Contains("probably set", fix.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_pause_still_ends_with_a_resume_and_nothing_is_set()
    {
        await using var machine = new FakeT52Machine([]) { RefusePause = true, Clock = new DateTime(2020, 5, 5, 9, 0, 0) };

        var fix = await Reader(machine).FixClockAsync(() => new DateTime(2026, 12, 28, 11, 0, 0), TestContext.Current.CancellationToken);

        Assert.False(fix.Succeeded);
        Assert.True(fix.Resumed);
        Assert.Equal("The machine refused the request.", fix.Message);
        Assert.Empty(machine.SetFrames);
        Assert.Equal(new DateTime(2020, 5, 5, 9, 0, 0), machine.Clock);
        Assert.False(machine.Paused);
        Assert.Contains(machine.Requests, request => request.SequenceEqual(T52ClockRequests.Resume()));
    }

    [Fact]
    public async Task A_cable_pulled_after_part_one_is_a_plain_failure_and_the_machine_takes_punches_again()
    {
        await using var machine = new FakeT52Machine([]) { CloseAfterPartOne = true, Clock = new DateTime(2020, 5, 5, 9, 0, 0) };

        var fix = await Reader(machine).FixClockAsync(() => new DateTime(2026, 12, 28, 11, 0, 0), TestContext.Current.CancellationToken);

        Assert.False(fix.Succeeded);
        Assert.StartsWith("The machine", fix.Message);
        Assert.True(fix.Resumed);
        Assert.False(machine.Paused);
        Assert.DoesNotContain("127.0.0.1", fix.Message);
        Assert.Empty(machine.SetFrames);
    }

    [Fact]
    public async Task A_resume_that_gets_no_reply_is_tried_once_more_on_a_new_connection()
    {
        await using var machine = new FakeT52Machine([]) { ResumeIgnored = 1 };

        var fix = await Reader(machine).FixClockAsync(() => new DateTime(2026, 12, 28, 11, 0, 0), TestContext.Current.CancellationToken);

        Assert.True(fix.Succeeded, fix.Message);
        Assert.True(fix.Resumed);
        Assert.False(machine.Paused);
        Assert.Equal(2, machine.Requests.Count(request => request.SequenceEqual(T52ClockRequests.Resume())));
    }

    [Fact]
    public async Task A_machine_that_never_resumes_is_reported_plainly()
    {
        await using var machine = new FakeT52Machine([]) { ResumeIgnored = 99 };

        var fix = await Reader(machine).FixClockAsync(() => new DateTime(2026, 12, 28, 11, 0, 0), TestContext.Current.CancellationToken);

        Assert.False(fix.Succeeded);
        Assert.False(fix.Resumed);
        Assert.Contains("may not take punches", fix.Message, StringComparison.Ordinal);
        Assert.True(machine.Paused);
    }

    [Fact]
    public async Task A_machine_that_does_not_answer_gives_a_plain_message_and_no_resume_claim()
    {
        await using var machine = new FakeT52Machine([]) { Silent = true };

        var fix = await Reader(machine).FixClockAsync(() => new DateTime(2026, 12, 28, 11, 0, 0), TestContext.Current.CancellationToken);

        Assert.False(fix.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(fix.Message));
        Assert.DoesNotContain("127.0.0.1", fix.Message);
        Assert.Empty(machine.SetFrames);
    }

    private static async Task WaitForAsync(Func<bool> done)
    {
        for (var tries = 0; tries < 100 && !done(); tries++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    private static string FindRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "SchoolManager.sln")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException("SchoolManager.sln was not found above the test folder.");
    }
}
