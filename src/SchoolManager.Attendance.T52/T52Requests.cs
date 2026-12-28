namespace SchoolManager.Attendance.T52;

/// <summary>
/// Every request the reader can build (docs/T52_READ_PROTOCOL.md, sections A to C). Reading only:
/// nothing here changes the machine, and the builder is private.
/// </summary>
public static class T52Requests
{
    private const ushort OpenCommand = 0x0052;
    private const ushort LogCommand = 0x0107;

    /// <summary>Open, argument 0.</summary>
    public static byte[] OpenFirst() => Build(OpenCommand, 0, 0);

    /// <summary>Open, argument 1.</summary>
    public static byte[] OpenSecond() => Build(OpenCommand, 0, 1);

    /// <summary>Ask for the log.</summary>
    public static byte[] AskForLog() => Build(LogCommand, 0, 0);

    /// <summary>The one fallback: ask for the block of records, once, when only the count came.</summary>
    public static byte[] AskForBlock(int count) => Build(LogCommand, (uint)count, 1);

    /// <summary>The three fixed requests, in the order they are sent.</summary>
    public static IReadOnlyList<byte[]> Fixed { get; } = [OpenFirst(), OpenSecond(), AskForLog()];

    internal static byte[] Build(ushort command, uint value, ushort argument)
    {
        var frame = new byte[16];
        frame[0] = 0x55;
        frame[1] = 0xAA;
        frame[2] = 0x01;
        frame[3] = 0x00;
        frame[4] = 0x79;
        frame[5] = 0x19;
        BitConverter.TryWriteBytes(frame.AsSpan(6, 2), command);
        BitConverter.TryWriteBytes(frame.AsSpan(8, 4), value);
        BitConverter.TryWriteBytes(frame.AsSpan(12, 2), argument);
        BitConverter.TryWriteBytes(frame.AsSpan(14, 2), T52Frames.Checksum(frame.AsSpan(0, 14)));
        return frame;
    }
}
