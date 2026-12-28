namespace SchoolManager.Attendance.T52;

/// <summary>Checks and cuts the reply frames (docs/T52_READ_PROTOCOL.md, section C).</summary>
public static class T52Frames
{
    public const int AckLength = 8;
    public const int StatusLength = 14;
    public const int RecordLength = 12;
    public const int MaxRecords = 200_000;

    private static readonly byte[] AckStart = [0x5A, 0xA5, 0x01, 0x00, 0x01, 0x00];
    private static readonly byte[] StatusStart = [0xAA, 0x55, 0x01, 0x00, 0x00, 0x00];
    private static readonly byte[] BlockStart = [0x5A, 0xA5, 0x01, 0x00];

    /// <summary>The sum of all bytes, modulo 65536.</summary>
    public static ushort Checksum(ReadOnlySpan<byte> bytes)
    {
        uint sum = 0;

        foreach (var b in bytes)
        {
            sum += b;
        }

        return (ushort)(sum & 0xFFFF);
    }

    public static bool CheckedOk(ReadOnlySpan<byte> frame) =>
        frame.Length >= 3 && BitConverter.ToUInt16(frame[^2..]) == Checksum(frame[..^2]);

    public static bool StartsAsAck(ReadOnlySpan<byte> buffer) => buffer.StartsWith(AckStart);

    public static bool StartsAsStatus(ReadOnlySpan<byte> buffer) => buffer.StartsWith(StatusStart);

    public static bool StartsAsBlock(ReadOnlySpan<byte> buffer) => buffer.StartsWith(BlockStart);

    public static int BlockLength(int count) => 4 + RecordLength * count + 2;
}
