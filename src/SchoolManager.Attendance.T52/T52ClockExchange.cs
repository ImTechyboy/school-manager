namespace SchoolManager.Attendance.T52;

/// <summary>
/// The clock requests over one open stream (docs/T52_READ_PROTOCOL.md, section F). Each reply is read by its exact length and checked:
/// anything that does not agree is a failure. It sends only the frames of <see cref="T52ClockRequests"/>.
/// </summary>
internal sealed class T52ClockExchange(Stream stream, T52Options options)
{
    /// <summary>Reads the clock: acknowledgement, time frame, status.</summary>
    public async Task<DateTime> ReadClockAsync(CancellationToken cancellationToken)
    {
        await SendAsync(T52ClockRequests.ReadClock(), cancellationToken);
        await TakeAckAsync(cancellationToken);
        var frame = await TakeAsync(T52ClockRequests.TimeFrameLength, cancellationToken);
        var time = T52ClockRequests.ReadTimeReply(frame) ?? throw T52Failure.Unreadable();
        await TakeStatusAsync(cancellationToken);
        return time;
    }

    /// <summary>Pause: acknowledgement, status.</summary>
    public async Task PauseAsync(CancellationToken cancellationToken)
    {
        await SendAsync(T52ClockRequests.Pause(), cancellationToken);
        await TakeAckAsync(cancellationToken);
        await TakeStatusAsync(cancellationToken);
    }

    /// <summary>Resume: acknowledgement, status.</summary>
    public async Task ResumeAsync(CancellationToken cancellationToken)
    {
        await SendAsync(T52ClockRequests.Resume(), cancellationToken);
        await TakeAckAsync(cancellationToken);
        await TakeStatusAsync(cancellationToken);
    }

    /// <summary>Part 1, its acknowledgement, then part 2 with the time taken at that moment, then its status. Part 2 never goes before the acknowledgement.</summary>
    public async Task SetAsync(Func<DateTime> now, CancellationToken cancellationToken)
    {
        await SendAsync(T52ClockRequests.SetPartOne(), cancellationToken);
        await TakeAckAsync(cancellationToken);
        await SendAsync(T52ClockRequests.SetPartTwo(now()), cancellationToken);
        await TakeStatusAsync(cancellationToken);
    }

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

    private async Task TakeAckAsync(CancellationToken cancellationToken)
    {
        var frame = await TakeAsync(T52Frames.AckLength, cancellationToken);

        if (!T52Frames.StartsAsAck(frame) || !T52Frames.CheckedOk(frame))
        {
            throw T52Failure.Unreadable();
        }
    }

    private async Task TakeStatusAsync(CancellationToken cancellationToken)
    {
        var frame = await TakeAsync(T52Frames.StatusLength, cancellationToken);

        if (!T52Frames.StartsAsStatus(frame) || !T52Frames.CheckedOk(frame))
        {
            throw T52Failure.Unreadable();
        }

        if (BitConverter.ToUInt16(frame, 6) != 1)
        {
            throw T52Failure.Refused();
        }
    }

    // Exactly this many bytes, with the idle limit for every wait. TCP may cut a frame anywhere.
    private async Task<byte[]> TakeAsync(int length, CancellationToken cancellationToken)
    {
        var frame = new byte[length];
        var got = 0;

        while (got < length)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(options.Idle);
            int read;

            try
            {
                read = await stream.ReadAsync(frame.AsMemory(got), timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw T52Failure.Stopped();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                throw T52Failure.Closed();
            }

            if (read == 0)
            {
                throw T52Failure.Closed();
            }

            got += read;
        }

        return frame;
    }
}
