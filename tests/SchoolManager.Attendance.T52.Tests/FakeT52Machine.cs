using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using SchoolManager.Attendance.T52;

namespace SchoolManager.Attendance.T52.Tests;

/// <summary>A pretend T-52: a small TCP listener on 127.0.0.1 with made-up numbers (TEST-185, TEST-186).</summary>
internal sealed class FakeT52Machine : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _serving;

    public FakeT52Machine(IEnumerable<(uint Seconds, uint Enroll, uint Flag)> records)
    {
        Records = [.. records];
        _listener.Start();
        _serving = ServeAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public List<(uint Seconds, uint Enroll, uint Flag)> Records { get; }

    public ConcurrentQueue<byte[]> Requests { get; } = new();

    /// <summary>Bytes per write. 1 sends the reply in pieces of one byte.</summary>
    public int Piece { get; set; } = int.MaxValue;

    public TimeSpan PieceDelay { get; set; }

    /// <summary>When true each frame is a separate write; when false the whole reply is one write.</summary>
    public bool SeparateFrames { get; set; }

    /// <summary>Changes the finished reply before it is sent (altered, cut, extra bytes).</summary>
    public Func<byte[], byte[]> Alter { get; set; } = bytes => bytes;

    /// <summary>The count announced, if not the real one.</summary>
    public uint? AnnouncedCount { get; set; }

    public ushort StatusResult { get; set; } = 1;

    /// <summary>The values of the first status, the second status and the closing status, if not the count (BUG-468).</summary>
    public uint? FirstStatus { get; set; }

    public uint? SecondStatus { get; set; }

    public uint? ClosingStatus { get; set; }

    /// <summary>The answer to the fallback starts with an acknowledgement and a status, as every other answer does (BUG-472).</summary>
    public bool AckOnFallback { get; set; }

    /// <summary>Bytes sent after the count of an empty log, and after everything else.</summary>
    public byte[] Rubbish { get; set; } = [];

    public bool Silent { get; set; }

    public bool CloseAfterBlockStarts { get; set; }

    public bool SendBlockOnAsk { get; set; } = true;

    public bool SendBlockOnFallback { get; set; } = true;

    public TimeSpan BlockDelay { get; set; }

    public bool SendAckOnly { get; set; }

    /// <summary>The pretend machine's own clock (TASK-082). Setting it moves it to the time that came, and it then runs on from there.</summary>
    public DateTime Clock { get; set; } = new(2026, 12, 28, 0, 23, 40);

    /// <summary>True from a pause until a resume. While it is true the machine takes no punches.</summary>
    public bool Paused { get; private set; }

    /// <summary>The 10-byte frames of "set clock, part 2" that came.</summary>
    public ConcurrentQueue<byte[]> SetFrames { get; } = new();

    /// <summary>How many resume requests are ignored (no reply) before one is answered. 1 pretends the machine needs a new connection.</summary>
    public int ResumeIgnored { get; set; }

    /// <summary>Wait this long between taking the pause and answering it (the answer is still on its way when a cancel comes).</summary>
    public TimeSpan PauseAnswerDelay { get; set; }

    /// <summary>Wait this long before a resume is taken (the machine is still paused until then, and the answer comes after it).</summary>
    public TimeSpan ResumeTakenDelay { get; set; }

    /// <summary>A pause that is answered with a refusal.</summary>
    public bool RefusePause { get; set; }

    /// <summary>Closes the link after the acknowledgement of part 1 (a cable pulled in the middle).</summary>
    public bool CloseAfterPartOne { get; set; }

    /// <summary>The time the machine takes when the clock is set, if not the one that came (a machine that sets it wrong).</summary>
    public TimeSpan? SetsOff { get; set; }

    /// <summary>Wait this long before the acknowledgement of part 1. Used to see whether part 2 is sent without waiting for it.</summary>
    public TimeSpan PartOneAckDelay { get; set; }

    /// <summary>True if bytes were already waiting when the acknowledgement of part 1 was sent: part 2 came before it.</summary>
    public bool PartTwoCameEarly { get; private set; }

    /// <summary>The machine does not answer a read of the clock (but still answers the other requests).</summary>
    public bool SilentClockRead { get; set; }

    public int Fallbacks => Requests.Count(r => r[12] == 1 && r[6] == 0x07);

    public static (uint, uint, uint)[] Made(int count, uint enroll = 1) =>
        [.. Enumerable.Range(0, count).Select(i => ((uint)(800_000_000 + i * 60), enroll + (uint)(i % 9), 0x90000001u))];

    public async ValueTask DisposeAsync()
    {
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        await _stop.CancelAsync();
        _listener.Stop();

        try
        {
            await _serving;
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException or InvalidOperationException)
        {
            // The listener is stopped just before the loop asks it for the next client: "Not listening" is the end of serving too (BUG-768).
        }

        _stop.Dispose();
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            var client = await _listener.AcceptTcpClientAsync(_stop.Token);
            _ = Task.Run(() => TalkAsync(client));
        }
    }

    private async Task TalkAsync(TcpClient client)
    {
        using var _ = client;
        client.NoDelay = true;
        var stream = client.GetStream();
        var request = new byte[16];

        try
        {
            while (true)
            {
                await stream.ReadExactlyAsync(request, _stop.Token);
                Requests.Enqueue((byte[])request.Clone());

                if (Silent)
                {
                    continue;
                }

                if (request[7] == 0x01 && request[6] is 0x0E or 0x0B or 0x0C or 0x0F)
                {
                    await AnswerClockAsync(stream, request[6]);
                    continue;
                }

                var fallback = request[6] == 0x07 && request[12] == 1;
                var ask = request[6] == 0x07 && request[12] == 0;

                if (request[6] == 0x52)
                {
                    await SendAsync(stream, [Ack(), Status(0)]);
                }
                else if (ask)
                {
                    await AnswerAskAsync(stream);
                }
                else if (fallback && SendBlockOnFallback)
                {
                    await SendAsync(stream, AckOnFallback
                        ? [Ack(), Status((uint)Records.Count), Block(), Status((uint)Records.Count)]
                        : [Block(), Status((uint)Records.Count)]);
                }
            }
        }
        catch (Exception ex) when (ex is EndOfStreamException or IOException or OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    private async Task AnswerClockAsync(NetworkStream stream, byte command)
    {
        switch (command)
        {
            case 0x0E when SilentClockRead:
                break;
            case 0x0E:
                await SendAsync(stream, [Ack(), T52ClockRequests.TimeReply(Clock), Status(0)]);
                break;
            case 0x0B when RefusePause:
                // The refusal is in this one answer only: a field set and reset around the send is seen by a request on another link.
                await SendAsync(stream, [Ack(), Status(0, 0)]);
                break;
            case 0x0B:
                Paused = true;
                await Task.Delay(PauseAnswerDelay, _stop.Token);
                await SendAsync(stream, [Ack(), Status(0)]);
                break;
            case 0x0C when ResumeIgnored > 0:
                ResumeIgnored--;
                break;
            case 0x0C:
                await Task.Delay(ResumeTakenDelay, _stop.Token);
                Paused = false;
                await SendAsync(stream, [Ack(), Status(0)]);
                break;
            default:
                await Task.Delay(PartOneAckDelay, _stop.Token);
                PartTwoCameEarly = stream.DataAvailable;
                await SendAsync(stream, [Ack()]);

                if (CloseAfterPartOne)
                {
                    stream.Socket.Close();
                    return;
                }

                var frame = new byte[T52ClockRequests.TimeFrameLength];
                await stream.ReadExactlyAsync(frame, _stop.Token);
                Requests.Enqueue((byte[])frame.Clone());
                SetFrames.Enqueue((byte[])frame.Clone());
                Clock = new DateTime(2000, 1, 1).AddSeconds(BitConverter.ToUInt32(frame.AsSpan(4, 4))) + (SetsOff ?? TimeSpan.Zero);
                await SendAsync(stream, [Status(0)]);
                break;
        }
    }

    private async Task AnswerAskAsync(NetworkStream stream)
    {
        var count = AnnouncedCount ?? (uint)Records.Count;
        await SendAsync(stream, SendAckOnly ? [Ack()] : [Ack(), Status(FirstStatus ?? count), Status(SecondStatus ?? count)]);

        if (Rubbish.Length > 0 && Records.Count == 0)
        {
            await SendAsync(stream, [Rubbish]);
        }

        if (SendAckOnly || !SendBlockOnAsk || Records.Count == 0)
        {
            return;
        }

        await Task.Delay(BlockDelay, _stop.Token);
        await SendAsync(stream, [Block(), Status(ClosingStatus ?? count)]);

        if (CloseAfterBlockStarts)
        {
            stream.Socket.Close();
        }
    }

    private async Task SendAsync(NetworkStream stream, byte[][] frames)
    {
        var all = SeparateFrames ? frames.Select(f => Alter(f)).ToArray() : [Alter([.. frames.SelectMany(f => f)])];

        foreach (var bytes in all)
        {
            for (var at = 0; at < bytes.Length; at += Piece)
            {
                var length = (int)Math.Min((long)Piece, bytes.Length - at);
                await stream.WriteAsync(bytes.AsMemory(at, length), _stop.Token);
                await stream.FlushAsync(_stop.Token);

                if (PieceDelay > TimeSpan.Zero)
                {
                    await Task.Delay(PieceDelay, _stop.Token);
                }
            }
        }
    }

    private static byte[] Ack() => WithSum([0x5A, 0xA5, 0x01, 0x00, 0x01, 0x00]);

    private byte[] Status(uint value, ushort? result = null)
    {
        var bytes = new byte[12];
        new byte[] { 0xAA, 0x55, 0x01, 0x00, 0x00, 0x00 }.CopyTo(bytes, 0);
        BitConverter.TryWriteBytes(bytes.AsSpan(6, 2), result ?? StatusResult);
        BitConverter.TryWriteBytes(bytes.AsSpan(8, 4), value);
        return WithSum(bytes);
    }

    private byte[] Block()
    {
        var bytes = new byte[4 + 12 * Records.Count];
        new byte[] { 0x5A, 0xA5, 0x01, 0x00 }.CopyTo(bytes, 0);

        for (var i = 0; i < Records.Count; i++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(4 + 12 * i, 4), Records[i].Seconds);
            BitConverter.TryWriteBytes(bytes.AsSpan(8 + 12 * i, 4), Records[i].Enroll);
            BitConverter.TryWriteBytes(bytes.AsSpan(12 + 12 * i, 4), Records[i].Flag);
        }

        return WithSum(bytes);
    }

    private static byte[] WithSum(byte[] bytes)
    {
        var full = new byte[bytes.Length + 2];
        bytes.CopyTo(full, 0);
        BitConverter.TryWriteBytes(full.AsSpan(bytes.Length, 2), T52Frames.Checksum(bytes));
        return full;
    }
}
