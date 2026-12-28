namespace SchoolManager.Attendance.T52;

/// <summary>
/// The clock requests (docs/T52_READ_PROTOCOL.md, section F, TASK-082). They are kept apart from the reader, which never builds them.
/// Only these five frames can be built. Nothing here takes bytes from outside: the only input is a time.
/// </summary>
public static class T52ClockRequests
{
    private const ushort ReadClockCode = 0x010E;
    private const ushort PauseCode = 0x010B;
    private const ushort ResumeCode = 0x010C;
    private const ushort SetPartOneCode = 0x010F;

    /// <summary>The time frames are 10 bytes: a 4-byte start, the time, a 2-byte checksum.</summary>
    public const int TimeFrameLength = 10;

    private static readonly DateTime Epoch = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);

    public static byte[] ReadClock() => T52Requests.Build(ReadClockCode, 4, 0);

    public static byte[] Pause() => T52Requests.Build(PauseCode, 0, 0);

    public static byte[] Resume() => T52Requests.Build(ResumeCode, 0, 0);

    /// <summary>Set clock, part 1: it announces the 4 bytes of time that follow.</summary>
    public static byte[] SetPartOne() => T52Requests.Build(SetPartOneCode, 4, 0);

    /// <summary>Set clock, part 2: <c>5A A5 01 00</c>, the time, the checksum.</summary>
    public static byte[] SetPartTwo(DateTime time) => TimeFrame([0x5A, 0xA5, 0x01, 0x00], time);

    /// <summary>The reply to a clock read: <c>A5 5A 01 00</c>, the time, the checksum. Used by tests of the reader of the reply.</summary>
    public static byte[] TimeReply(DateTime time) => TimeFrame([0xA5, 0x5A, 0x01, 0x00], time);

    /// <summary>The time in a 10-byte frame, or null if the frame is not a time reply or its checksum is wrong.</summary>
    public static DateTime? ReadTimeReply(ReadOnlySpan<byte> frame)
    {
        if (frame.Length != TimeFrameLength || !frame.StartsWith(new byte[] { 0xA5, 0x5A, 0x01, 0x00 }) || !T52Frames.CheckedOk(frame))
        {
            return null;
        }

        return Epoch.AddSeconds(BitConverter.ToUInt32(frame.Slice(4, 4)));
    }

    private static byte[] TimeFrame(byte[] start, DateTime time)
    {
        var seconds = (time - Epoch).TotalSeconds;

        if (seconds is < 0 or > uint.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(time));
        }

        var frame = new byte[TimeFrameLength];
        start.CopyTo(frame, 0);
        BitConverter.TryWriteBytes(frame.AsSpan(4, 4), (uint)seconds);
        BitConverter.TryWriteBytes(frame.AsSpan(8, 2), T52Frames.Checksum(frame.AsSpan(0, 8)));
        return frame;
    }
}
