using System.Net.Sockets;
using SchoolManager.Attendance.Contracts;

namespace SchoolManager.Attendance.T52;

/// <summary>
/// Reads the Realtime T-52 over plain TCP (DEC-124). It only reads. Every failure becomes a plain message
/// that never holds the address. The address and port come from the Machines tab and are never logged here.
/// </summary>
public sealed class T52Adapter(string host, int port, T52Options? options = null) : IAttendanceMachineAdapter, IMachineClock
{
    private readonly T52Options _options = options ?? T52Options.Default;

    public async Task<MachineReadResult> ReadRecordsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var client = await ConnectAsync(cancellationToken);
            var exchange = new T52Exchange(client.GetStream(), _options);
            await exchange.OpenAsync(cancellationToken);
            return MachineReadResult.Success(await exchange.ReadLogAsync(cancellationToken));
        }
        catch (T52Failure failure)
        {
            return MachineReadResult.Failure(failure.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException)
        {
            return MachineReadResult.Failure(T52Failure.Unreadable().Message);
        }
    }

    public async Task<MachineTestResult> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var client = await ConnectAsync(cancellationToken);
            var stream = client.GetStream();
            await new T52Exchange(stream, _options).OpenAsync(cancellationToken);

            // The machine's own time, if it gives it (TASK-082). A machine that does not answer the clock is still a working link.
            try
            {
                return MachineTestResult.Success(await new T52ClockExchange(stream, _options).ReadClockAsync(cancellationToken));
            }
            catch (T52Failure)
            {
                return MachineTestResult.Success(null, "The machine answered. Its own time could not be read.");
            }
        }
        catch (T52Failure failure)
        {
            return MachineTestResult.Failure(failure.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException)
        {
            return MachineTestResult.Failure(T52Failure.Unreadable().Message);
        }
    }

    public async Task<MachineClockResult> ReadClockAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var client = await ConnectAsync(cancellationToken);
            var stream = client.GetStream();
            await new T52Exchange(stream, _options).OpenAsync(cancellationToken);
            return MachineClockResult.Success(await new T52ClockExchange(stream, _options).ReadClockAsync(cancellationToken));
        }
        catch (T52Failure failure)
        {
            return MachineClockResult.Failure(failure.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException)
        {
            return MachineClockResult.Failure(T52Failure.Unreadable().Message);
        }
    }

    /// <summary>Open, pause, set, resume, read the clock back (section F). The machine is always resumed, once more after a new connection if the first try fails.</summary>
    public async Task<MachineClockFixResult> FixClockAsync(Func<DateTime> pcNow, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pcNow);
        string? problem = null;
        var resumed = false;
        var reached = false;
        DateTime? machine = null;
        DateTime? pc = null;
        TcpClient? client = null;

        try
        {
            client = await ConnectAsync(cancellationToken);
            var clock = await OpenClockAsync(client, cancellationToken);
            reached = true;

            try
            {
                await clock.PauseAsync(cancellationToken);
                await clock.SetAsync(pcNow, cancellationToken);
            }
            catch (T52Failure failure)
            {
                problem = failure.Message;
            }

            // Always started again, also after an error: on the same link, then once more on a new one.
            resumed = await TryResumeAsync(clock, cancellationToken);

            if (!resumed)
            {
                client.Dispose();
                client = null;
                client = await ConnectAsync(cancellationToken);
                resumed = await TryResumeAsync(await OpenClockAsync(client, cancellationToken), cancellationToken);
            }

            if (problem is null && resumed)
            {
                client.Dispose();
                client = null;
                client = await ConnectAsync(cancellationToken);
                var again = await OpenClockAsync(client, cancellationToken);
                machine = await again.ReadClockAsync(cancellationToken);
                pc = pcNow();
            }
        }
        catch (T52Failure failure)
        {
            problem ??= failure.Message;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException)
        {
            problem ??= T52Failure.Unreadable().Message;
        }
        finally
        {
            client?.Dispose();
        }

        if (reached && !resumed)
        {
            problem = (problem is null ? string.Empty : problem + " ") + "The machine may not take punches until it is switched off and on, or Fix clock is tried again.";
        }

        return new MachineClockFixResult(problem is null, machine, pc, resumed, problem ?? string.Empty);
    }

    private async Task<T52ClockExchange> OpenClockAsync(TcpClient client, CancellationToken cancellationToken)
    {
        var stream = client.GetStream();
        await new T52Exchange(stream, _options).OpenAsync(cancellationToken);
        return new T52ClockExchange(stream, _options);
    }

    private static async Task<bool> TryResumeAsync(T52ClockExchange clock, CancellationToken cancellationToken)
    {
        try
        {
            await clock.ResumeAsync(cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is T52Failure or IOException or ObjectDisposedException)
        {
            return false;
        }
    }

    private async Task<TcpClient> ConnectAsync(CancellationToken cancellationToken)
    {
        var client = new TcpClient { NoDelay = true };

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_options.Connect);
            await client.ConnectAsync(host, port, timeout.Token);
            return client;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or ArgumentException or InvalidOperationException)
        {
            client.Dispose();

            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            throw T52Failure.NoAnswer();
        }
    }
}
