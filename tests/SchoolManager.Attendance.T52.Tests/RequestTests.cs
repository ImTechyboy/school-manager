using SchoolManager.Attendance.Contracts;
using Xunit;

namespace SchoolManager.Attendance.T52.Tests;

/// <summary>TEST-186: the reader may build only the read requests of docs/T52_READ_PROTOCOL.md.</summary>
public sealed class RequestTests
{
    [Fact]
    public void The_three_fixed_requests_are_exactly_those_of_the_protocol_notes()
    {
        Assert.Equal(Convert.FromHexString("55AA010079195200000000000000E401"), T52Requests.OpenFirst());
        Assert.Equal(Convert.FromHexString("55AA010079195200000000000100E501"), T52Requests.OpenSecond());
        Assert.Equal(Convert.FromHexString("55AA010079190701000000000000" + "9A01"), T52Requests.AskForLog());
    }

    [Fact]
    public void The_fallback_is_the_log_command_with_the_count_and_argument_1()
    {
        var request = T52Requests.AskForBlock(59);

        Assert.Equal(16, request.Length);
        Assert.Equal(0x0107, BitConverter.ToUInt16(request, 6));
        Assert.Equal(59u, BitConverter.ToUInt32(request, 8));
        Assert.Equal(1, BitConverter.ToUInt16(request, 12));
        Assert.Equal(T52Frames.Checksum(request.AsSpan(0, 14)), BitConverter.ToUInt16(request, 14));
    }

    [Fact]
    public async Task A_full_read_and_a_fallback_send_only_allowed_requests()
    {
        await using var machine = new FakeT52Machine(FakeT52Machine.Made(3)) { SendBlockOnAsk = false };
        var reader = new T52Adapter("127.0.0.1", machine.Port, new T52Options { Idle = TimeSpan.FromSeconds(3) });

        Assert.True((await reader.ReadRecordsAsync(TestContext.Current.CancellationToken)).Succeeded);
        Assert.True((await reader.TestConnectionAsync(TestContext.Current.CancellationToken)).Succeeded);

        var allowed = new List<byte[]>([.. T52Requests.Fixed, T52Requests.AskForBlock(3), T52ClockRequests.ReadClock()]);

        foreach (var request in machine.Requests)
        {
            Assert.Contains(allowed, a => a.SequenceEqual(request));
        }

        Assert.Equal(1, machine.Fallbacks);
    }

    [Fact]
    public void The_reader_source_names_only_two_commands()
    {
        var folder = Path.Combine(FindRoot(), "src", "SchoolManager.Attendance.T52");
        // The clock requests are in files of their own (TASK-082); their commands are counted in ClockTests.
        var text = string.Join('\n', Directory.GetFiles(folder, "*.cs").Where(file => !Path.GetFileName(file).StartsWith("T52Clock", StringComparison.Ordinal)).Select(File.ReadAllText));
        var commands = System.Text.RegularExpressions.Regex.Matches(text, @"Command = (0x[0-9A-Fa-f]+)")
            .Select(m => m.Groups[1].Value).Order().ToArray();

        Assert.Equal(["0x0052", "0x0107"], commands);
        Assert.DoesNotContain("Delete", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Clear", text, StringComparison.OrdinalIgnoreCase);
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
