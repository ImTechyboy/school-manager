using System.Diagnostics;
using System.Globalization;
using SchoolManager.Attendance.Contracts;

namespace SchoolManager.Attendance.T52;

/// <summary>
/// One read over one open stream. It keeps one growing buffer and parses each frame once, so a frame may arrive
/// split or joined with others. A reply is accepted only if the count, the length and every checksum agree.
/// </summary>
internal sealed class T52Exchange(Stream stream, T52Options options)
{
    private static readonly DateTime Epoch = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly byte[] _chunk = new byte[16 * 1024];
    private byte[] _buffer = new byte[1024];
    private int _start;
    private int _end;
    private TimeSpan _limit = options.OverallBase;
    private byte[]? _firstBlock;
    private bool _fallbackSent;

    private enum Wait { Got, Quiet }

    private int Held => _end - _start;

    private ReadOnlySpan<byte> Bytes => _buffer.AsSpan(_start, Held);

    /// <summary>Open, open: the two requests that prove the link.</summary>
    public async Task OpenAsync(CancellationToken cancellationToken)
    {
        await SendAsync(T52Requests.OpenFirst(), cancellationToken);
        await TakeAckAndStatusAsync(cancellationToken);
        await SendAsync(T52Requests.OpenSecond(), cancellationToken);
        await TakeAckAndStatusAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<MachineRecord>> ReadLogAsync(CancellationToken cancellationToken)
    {
        await SendAsync(T52Requests.AskForLog(), cancellationToken);
        await TakeAckAsync(cancellationToken);
        var count = await TakeStatusAsync(cancellationToken);

        if (count > T52Frames.MaxRecords)
        {
            throw T52Failure.TooMany();
        }

        _limit = Min(options.OverallMax, options.OverallBase + options.PerRecord * count);

        // Every later status must give the same count, and an empty log has no block: anything else behind it is refused (BUG-468).
        if (count == 0)
        {
            await TakeTrailingAsync(0, cancellationToken);
            return [];
        }

        var records = await TakeBlockAsync(count, cancellationToken);
        await TakeTrailingAsync(count, cancellationToken);
        return records;
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private async Task SendAsync(byte[] request, CancellationToken cancellationToken)
    {
        try
        {
            await stream.WriteAsync(request, cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            throw T52Failure.Closed();
        }
    }

    private async Task TakeAckAndStatusAsync(CancellationToken cancellationToken)
    {
        await TakeAckAsync(cancellationToken);
        await TakeStatusAsync(cancellationToken);
    }

    private async Task TakeAckAsync(CancellationToken cancellationToken)
    {
        await NeedAsync(T52Frames.AckLength, cancellationToken);

        if (!T52Frames.StartsAsAck(Bytes) || !T52Frames.CheckedOk(Bytes[..T52Frames.AckLength]))
        {
            throw T52Failure.Unreadable();
        }

        Consume(T52Frames.AckLength);
    }

    /// <summary>Takes one status frame and returns its value. A result other than 1 is a refusal.</summary>
    private async Task<uint> TakeStatusAsync(CancellationToken cancellationToken)
    {
        await NeedAsync(T52Frames.StatusLength, cancellationToken);
        return ReadStatus();
    }

    private uint ReadStatus()
    {
        var frame = Bytes[..T52Frames.StatusLength];

        if (!T52Frames.StartsAsStatus(frame) || !T52Frames.CheckedOk(frame))
        {
            throw T52Failure.Unreadable();
        }

        var result = BitConverter.ToUInt16(frame.Slice(6, 2));
        var value = BitConverter.ToUInt32(frame.Slice(8, 4));
        Consume(T52Frames.StatusLength);

        return result == 1 ? value : throw T52Failure.Refused();
    }

    private async Task<IReadOnlyList<MachineRecord>> TakeBlockAsync(uint count, CancellationToken cancellationToken)
    {
        var length = T52Frames.BlockLength((int)count);
        var ackTaken = false;

        while (true)
        {
            // The machine may answer the fallback as it answers every request: an acknowledgement first (BUG-472). A block is at
            // least 18 bytes, so with 8 bytes held, a good acknowledgement checksum means it is the acknowledgement.
            var maybeAck = _fallbackSent && !ackTaken && T52Frames.StartsAsAck(Bytes);

            if (maybeAck && Held >= T52Frames.AckLength && T52Frames.CheckedOk(Bytes[..T52Frames.AckLength]))
            {
                Consume(T52Frames.AckLength);
                ackTaken = true;
                continue;
            }

            if (maybeAck && Held < T52Frames.AckLength)
            {
                // Not yet known: wait for more bytes.
            }
            else if (T52Frames.StartsAsBlock(Bytes))
            {
                if (Held >= length)
                {
                    return ReadBlock((int)count, length);
                }
            }
            else if (T52Frames.StartsAsStatus(Bytes))
            {
                if (Held >= T52Frames.StatusLength)
                {
                    if (ReadStatus() != count)
                    {
                        throw T52Failure.Disagrees();
                    }

                    continue;
                }
            }
            else if (Held >= 6 || !IsStartOfKnownFrame(Bytes))
            {
                throw T52Failure.Unreadable();
            }

            // The fallback needs silence after a complete count reply with no byte of the block started.
            var quiet = !_fallbackSent && Held == 0 ? options.FallbackQuiet : (TimeSpan?)null;

            if (await FillAsync(quiet, cancellationToken) == Wait.Quiet)
            {
                await SendAsync(T52Requests.AskForBlock((int)count), cancellationToken);
                _fallbackSent = true;
            }
        }
    }

    /// <summary>
    /// What may come after the block, or after the count of an empty log: statuses with the same count, and, once the fallback was
    /// sent, the acknowledgement of its answer and a block exactly like the first (a slow machine that answers twice, BUG-472).
    /// Anything else is refused.
    /// </summary>
    private async Task TakeTrailingAsync(uint count, CancellationToken cancellationToken)
    {
        var closing = false;
        var length = T52Frames.BlockLength((int)count);

        while (true)
        {
            if (Held == 0)
            {
                // After the records, the closing status ends the reply. An empty log has no block, so the quiet wait shows that nothing
                // else follows (BUG-468).
                if (closing && count != 0)
                {
                    return;
                }

                try
                {
                    await FillAsync(null, cancellationToken, options.TrailingGrace);
                }
                catch (T52Failure)
                {
                    return;
                }

                continue;
            }

            if (T52Frames.StartsAsStatus(Bytes) || (Held < 6 && IsStatusPrefix(Bytes)))
            {
                await NeedAsync(T52Frames.StatusLength, cancellationToken);

                if (ReadStatus() != count)
                {
                    throw T52Failure.Disagrees();
                }

                closing = true;
                continue;
            }

            if (_fallbackSent && _firstBlock is not null && T52Frames.StartsAsAck(Bytes))
            {
                await NeedAsync(T52Frames.AckLength, cancellationToken);

                if (!T52Frames.CheckedOk(Bytes[..T52Frames.AckLength]))
                {
                    throw T52Failure.Unreadable();
                }

                Consume(T52Frames.AckLength);
                continue;
            }

            if (_fallbackSent && _firstBlock is not null && T52Frames.StartsAsBlock(Bytes))
            {
                await NeedAsync(length, cancellationToken);

                if (!Bytes[..length].SequenceEqual(_firstBlock))
                {
                    throw T52Failure.Unreadable();
                }

                Consume(length);
                continue;
            }

            // A block behind a count of zero: the two do not agree.
            throw count == 0 && T52Frames.StartsAsBlock(Bytes) ? T52Failure.Disagrees() : T52Failure.Unreadable();
        }
    }

    private IReadOnlyList<MachineRecord> ReadBlock(int count, int length)
    {
        var block = Bytes[..length];

        if (!T52Frames.CheckedOk(block))
        {
            throw T52Failure.Unreadable();
        }

        var records = new List<MachineRecord>(count);

        for (var i = 0; i < count; i++)
        {
            var record = block.Slice(4 + i * T52Frames.RecordLength, T52Frames.RecordLength);
            var seconds = BitConverter.ToUInt32(record[..4]);
            var enroll = BitConverter.ToUInt32(record.Slice(4, 4));

            records.Add(new MachineRecord(
                Epoch.AddSeconds(seconds),
                enroll.ToString(CultureInfo.InvariantCulture),
                Convert.ToHexString(record.Slice(8, 4))));
        }

        _firstBlock = _fallbackSent ? block.ToArray() : null;
        Consume(length);
        return records;
    }

    private static bool IsStatusPrefix(ReadOnlySpan<byte> held)
    {
        ReadOnlySpan<byte> status = [0xAA, 0x55, 0x01, 0x00, 0x00, 0x00];

        return held.Length < status.Length && held.SequenceEqual(status[..held.Length]);
    }

    private static bool IsStartOfKnownFrame(ReadOnlySpan<byte> held)
    {
        ReadOnlySpan<byte> status = [0xAA, 0x55, 0x01, 0x00, 0x00, 0x00];
        ReadOnlySpan<byte> block = [0x5A, 0xA5, 0x01, 0x00];
        var n = Math.Min(held.Length, status.Length);
        var m = Math.Min(held.Length, block.Length);

        return held[..n].SequenceEqual(status[..n]) || held[..m].SequenceEqual(block[..m]);
    }

    private async Task NeedAsync(int length, CancellationToken cancellationToken)
    {
        while (Held < length)
        {
            await FillAsync(null, cancellationToken);
        }
    }

    /// <summary>Waits for more bytes. A quiet wait that ends with no byte returns Quiet; every other silence is a failure.</summary>
    private async Task<Wait> FillAsync(TimeSpan? quiet, CancellationToken cancellationToken, TimeSpan? idle = null)
    {
        var remaining = _limit - _clock.Elapsed;

        if (remaining <= TimeSpan.Zero)
        {
            throw T52Failure.Stopped();
        }

        var wait = Min(idle ?? options.Idle, remaining);
        var isQuiet = quiet is { } q && q < wait;

        if (isQuiet)
        {
            wait = quiet!.Value;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(wait);

        int read;

        try
        {
            read = await stream.ReadAsync(_chunk, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return isQuiet ? Wait.Quiet : throw T52Failure.Stopped();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            throw T52Failure.Closed();
        }

        if (read == 0)
        {
            throw T52Failure.Closed();
        }

        Append(read);
        return Wait.Got;
    }

    private void Append(int read)
    {
        // The most a good reply can hold: a block of the largest log, with a little room for the frames around it (BUG-470).
        var most = T52Frames.BlockLength(T52Frames.MaxRecords) + 4096;

        if (_end + read > _buffer.Length)
        {
            var kept = Held;

            if (kept + read > most)
            {
                throw T52Failure.Unreadable();
            }

            var size = Math.Max(_buffer.Length, 1024);

            while (size < kept + read)
            {
                size *= 2;
            }

            size = Math.Min(size, most);
            var grown = size == _buffer.Length ? _buffer : new byte[size];
            Buffer.BlockCopy(_buffer, _start, grown, 0, kept);
            _buffer = grown;
            _start = 0;
            _end = kept;
        }

        Buffer.BlockCopy(_chunk, 0, _buffer, _end, read);
        _end += read;
    }

    private void Consume(int length)
    {
        _start += length;

        if (_start == _end)
        {
            _start = 0;
            _end = 0;
        }
    }
}
