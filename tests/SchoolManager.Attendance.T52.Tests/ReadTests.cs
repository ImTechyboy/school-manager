using SchoolManager.Attendance.Contracts;
using Xunit;

namespace SchoolManager.Attendance.T52.Tests;

/// <summary>TEST-185: the reader against the pretend T-52.</summary>
public sealed class ReadTests
{
    // Short waits so the failure cases are quick. The fallback wait keeps its real 2 seconds.
    private static readonly T52Options Quick = new()
    {
        Connect = TimeSpan.FromSeconds(2),
        Idle = TimeSpan.FromMilliseconds(600),
        TrailingGrace = TimeSpan.FromMilliseconds(100),
    };

    internal static T52Adapter Reader(FakeT52Machine machine, T52Options? options = null) =>
        new("127.0.0.1", machine.Port, options ?? Quick);

    private static void NothingSaved(MachineReadResult result)
    {
        Assert.False(result.Succeeded);
        Assert.Empty(result.Records);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        Assert.StartsWith("The machine", result.Message);
    }

    [Fact]
    public async Task A_good_log_gives_the_punches_and_two_reads_give_identical_data()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(9));

        var first = await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken);
        var second = await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken);

        Assert.True(first.Succeeded);
        Assert.Equal(9, first.Records.Count);
        Assert.Equal(new DateTime(2000, 1, 1).AddSeconds(800_000_000), first.Records[0].Time);
        Assert.Equal(DateTimeKind.Unspecified, first.Records[0].Time.Kind);
        Assert.Equal("1", first.Records[0].EnrollNumber);
        Assert.Equal("01000090", first.Records[0].Flag);
        Assert.Equal(first.Records, second.Records);
    }

    [Fact]
    public async Task Two_reads_one_after_the_other_on_one_connection_owner_work()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(3));
        var reader = Reader(machine);

        var a = await reader.ReadRecordsAsync(TestContext.Current.CancellationToken);
        var b = await reader.ReadRecordsAsync(TestContext.Current.CancellationToken);

        Assert.True(a.Succeeded && b.Succeeded);
        Assert.Equal(a.Records, b.Records);
    }

    [Fact]
    public async Task A_reply_in_pieces_of_one_byte_is_read_in_full()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(4)) { Piece = 1 };

        var result = await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(4, result.Records.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Frames_joined_in_one_write_or_sent_apart_are_read_the_same(bool separate)
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(5)) { SeparateFrames = separate };

        var result = await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(5, result.Records.Count);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(40)]
    [InlineData(50)]
    public async Task A_changed_byte_in_a_checksummed_frame_gives_a_plain_error(int at)
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(5))
        {
            Alter = bytes => at < bytes.Length ? [.. bytes.Select((b, i) => i == at ? (byte)(b ^ 0x01) : b)] : bytes,
            SeparateFrames = false,
        };

        var result = await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken);

        NothingSaved(result);
    }

    [Fact]
    public async Task A_block_with_a_wrong_checksum_gives_a_plain_error()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(5))
        {
            SeparateFrames = true,
            Alter = bytes => bytes.Length == 4 + 12 * 5 + 2 ? [.. bytes[..^1], (byte)(bytes[^1] ^ 0xFF)] : bytes,
        };

        NothingSaved(await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_block_that_is_cut_off_and_then_silent_gives_a_plain_error()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(5))
        {
            SeparateFrames = true,
            Alter = bytes => bytes.Length == 4 + 12 * 5 + 2 ? bytes[..30] : bytes,
        };

        NothingSaved(await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_link_closed_in_the_middle_of_the_block_gives_a_plain_error()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(5))
        {
            SeparateFrames = true,
            CloseAfterBlockStarts = true,
            Alter = bytes => bytes.Length == 4 + 12 * 5 + 2 ? bytes[..30] : bytes,
        };

        var result = await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken);

        NothingSaved(result);
        Assert.Equal("The machine closed the link before it finished.", result.Message);
    }

    [Theory]
    [InlineData(3u)]
    [InlineData(7u)]
    public async Task A_count_that_does_not_match_the_block_gives_a_plain_error(uint announced)
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(5)) { AnnouncedCount = announced };

        NothingSaved(await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_empty_log_with_no_block_gives_no_records_and_no_fallback()
    {
        await using var machine = new FakeT52Machine([]);

        var result = await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Records);
        Assert.Equal(0, machine.Fallbacks);
    }

    [Fact]
    public async Task A_silent_machine_gives_a_plain_error()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(2)) { Silent = true };

        var result = await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken);

        NothingSaved(result);
        Assert.Equal("The machine stopped answering before it finished.", result.Message);
    }

    [Fact]
    public async Task A_machine_that_cannot_be_reached_says_it_did_not_answer()
    {
        var port = new FakeT52Machine([]).Port;
        await using var gone = new FakeT52Machine([]);
        var closed = gone.Port;
        await gone.DisposeAsync();

        var result = await new T52Adapter("127.0.0.1", closed, Quick).ReadRecordsAsync(TestContext.Current.CancellationToken);

        NothingSaved(result);
        Assert.Equal("The machine did not answer.", result.Message);
        Assert.NotEqual(0, port);
    }

    [Fact]
    public async Task A_status_that_is_not_ok_gives_a_plain_error()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(2)) { StatusResult = 2 };

        var result = await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken);

        NothingSaved(result);
        Assert.Equal("The machine refused the request.", result.Message);
    }

    [Fact]
    public async Task A_reply_announcing_more_than_200000_records_is_refused()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(2)) { AnnouncedCount = 200_001 };

        var result = await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken);

        NothingSaved(result);
        Assert.Equal("The machine reported more records than can be read.", result.Message);
    }

    [Fact]
    public async Task A_reply_with_extra_bytes_after_it_gives_a_plain_error()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(2))
        {
            Alter = bytes => bytes.Length > 40 ? [.. bytes, 1, 2, 3, 4, 5, 6, 7] : bytes,
        };

        NothingSaved(await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_block_that_comes_600_ms_after_the_count_does_not_trigger_the_fallback()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(3)) { BlockDelay = TimeSpan.FromMilliseconds(600) };

        var result = await Reader(machine, new T52Options { Idle = TimeSpan.FromSeconds(5) }).ReadRecordsAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(3, result.Records.Count);
        Assert.Equal(0, machine.Fallbacks);
    }

    [Fact]
    public async Task A_block_that_never_comes_triggers_the_fallback_once_and_then_gives_a_plain_error()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(3)) { SendBlockOnAsk = false, SendBlockOnFallback = false };

        var result = await Reader(machine, new T52Options { Idle = TimeSpan.FromSeconds(3) }).ReadRecordsAsync(TestContext.Current.CancellationToken);

        NothingSaved(result);
        await WaitForAsync(() => machine.Fallbacks == 1);
        Assert.Equal(1, machine.Fallbacks);
    }

    [Fact]
    public async Task A_block_sent_only_after_the_fallback_is_read()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(3)) { SendBlockOnAsk = false };

        var result = await Reader(machine, new T52Options { Idle = TimeSpan.FromSeconds(3) }).ReadRecordsAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(3, result.Records.Count);
        await WaitForAsync(() => machine.Fallbacks == 1);
        Assert.Equal(1, machine.Fallbacks);
    }

    [Fact]
    public async Task Edge_values_are_kept_as_they_are()
    {
        await using var machine = new FakeT52Machine([(0u, 4_000_000_000u, 0u), (uint.MaxValue, 2u, 0x90000001u)]);

        var result = await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(new DateTime(2000, 1, 1), result.Records[0].Time);
        Assert.Equal("4000000000", result.Records[0].EnrollNumber);
        Assert.Equal("00000000", result.Records[0].Flag);
        Assert.Equal(new DateTime(2000, 1, 1).AddSeconds(uint.MaxValue), result.Records[1].Time);
    }

    [Fact]
    public async Task A_5000_record_log_sent_slowly_in_small_pieces_is_read_in_full()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(5000)) { Piece = 700, PieceDelay = TimeSpan.FromMilliseconds(2) };

        var result = await Reader(machine, new T52Options()).ReadRecordsAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(5000, result.Records.Count);
    }

    [Fact]
    public async Task A_50000_record_log_is_parsed_in_a_few_seconds()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(50_000));
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var result = await Reader(machine, new T52Options()).ReadRecordsAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(50_000, result.Records.Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Took {watch.Elapsed}.");
    }

    [Fact]
    public async Task The_time_limits_are_the_ones_in_the_task()
    {
        var options = T52Options.Default;

        Assert.Equal(TimeSpan.FromSeconds(5), options.Connect);
        Assert.Equal(TimeSpan.FromSeconds(8), options.Idle);
        Assert.Equal(TimeSpan.FromSeconds(8), options.OverallBase);
        Assert.Equal(TimeSpan.FromMilliseconds(5), options.PerRecord);
        Assert.Equal(TimeSpan.FromSeconds(120), options.OverallMax);
        Assert.Equal(TimeSpan.FromSeconds(2), options.FallbackQuiet);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task The_connection_test_proves_the_link_or_says_why_not()
    {
        await using var good = new FakeT52Machine(FakeT52Machine.Made(2));
        await using var silent = new FakeT52Machine([]) { Silent = true };

        var ok = await Reader(good).TestConnectionAsync(TestContext.Current.CancellationToken);
        var bad = await Reader(silent).TestConnectionAsync(TestContext.Current.CancellationToken);

        Assert.True(ok.Succeeded);
        Assert.False(bad.Succeeded);
        Assert.Equal("The machine stopped answering before it finished.", bad.Message);
    }

    [Fact]
    public async Task No_message_holds_the_address_or_a_stack_trace()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(2)) { Silent = true };
        var reader = Reader(machine);

        var read = await reader.ReadRecordsAsync(TestContext.Current.CancellationToken);
        var test = await reader.TestConnectionAsync(TestContext.Current.CancellationToken);

        foreach (var message in new[] { read.Message, test.Message })
        {
            Assert.DoesNotContain("127.0.0.1", message);
            Assert.DoesNotContain(machine.Port.ToString(), message);
            Assert.DoesNotContain(" at ", message);
            Assert.DoesNotContain("Exception", message);
        }
    }

    // BUG-468: every status must give the same count, and an empty log has nothing behind it.
    [Theory]
    [InlineData(0u, 5u, 5u)]
    [InlineData(0u, 0u, 5u)]
    [InlineData(5u, 7u, 5u)]
    [InlineData(5u, 5u, 7u)]
    public async Task Statuses_that_do_not_agree_with_the_count_give_a_plain_error(uint first, uint second, uint closing)
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(5))
        {
            FirstStatus = first, SecondStatus = second, ClosingStatus = closing, AnnouncedCount = null,
        };

        var result = await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken);

        NothingSaved(result);
        Assert.Equal("The machine's reply did not agree with itself.", result.Message);
    }

    [Fact]
    public async Task Bytes_behind_the_count_of_an_empty_log_give_a_plain_error()
    {
        await using var machine = new FakeT52Machine([]) { Rubbish = [1, 2, 3, 4, 5, 6, 7, 8] };

        NothingSaved(await Reader(machine).ReadRecordsAsync(TestContext.Current.CancellationToken));
    }

    // BUG-470: the largest log the limit allows can be read.
    [Theory]
    [InlineData(175_000)]
    [InlineData(200_000)]
    public async Task A_log_of_up_to_200000_records_is_read_in_full(int count)
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(count));

        var result = await Reader(machine, new T52Options()).ReadRecordsAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(count, result.Records.Count);
    }

    // BUG-472: the fallback may be answered like any other request, and a slow machine may answer twice.
    [Fact]
    public async Task A_fallback_answered_with_an_acknowledgement_and_a_status_first_is_read()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(3)) { SendBlockOnAsk = false, AckOnFallback = true };

        var result = await Reader(machine, new T52Options { Idle = TimeSpan.FromSeconds(3) }).ReadRecordsAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(3, result.Records.Count);
        await WaitForAsync(() => machine.Fallbacks == 1);
        Assert.Equal(1, machine.Fallbacks);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Records_that_come_twice_after_a_slow_start_are_read_once(bool ackOnFallback)
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(3))
        {
            BlockDelay = TimeSpan.FromMilliseconds(900), AckOnFallback = ackOnFallback,
        };

        // The fallback wait is made short so that the slow block comes after it, with room to spare on a busy PC.
        var result = await Reader(machine, new T52Options { Idle = TimeSpan.FromSeconds(4), FallbackQuiet = TimeSpan.FromMilliseconds(300) })
            .ReadRecordsAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(3, result.Records.Count);
        await WaitForAsync(() => machine.Fallbacks == 1);
        Assert.Equal(1, machine.Fallbacks);
    }

    [Fact]
    public async Task The_connection_test_sends_both_opens_and_reads_the_clock()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(2));

        Assert.True((await Reader(machine).TestConnectionAsync(TestContext.Current.CancellationToken)).Succeeded);

        Assert.Equal([T52Requests.OpenFirst(), T52Requests.OpenSecond(), T52ClockRequests.ReadClock()], machine.Requests.ToArray());
    }

    /// <summary>BUG-490: the pretend machine writes down the request after it answers, so wait a few seconds for it.</summary>
    private static async Task WaitForAsync(Func<bool> done)
    {
        for (var tries = 0; tries < 100 && !done(); tries++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }
}
