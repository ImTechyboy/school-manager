using System.Net.Sockets;
using SchoolManager.Attendance.Contracts;

namespace SchoolManager.Attendance.T52;

/// <summary>
/// Reads the Realtime T-52 over plain TCP (DEC-124). It only reads. Every failure becomes a plain message
/// that never holds the address. The address and port come from the Machines tab and are never logged here.
/// </summary>
public sealed class T52Adapter(string host, int port, T52Options? options = null) : IAttendanceMachineAdapter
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
            await new T52Exchange(client.GetStream(), _options).ProveAsync(cancellationToken);
            return MachineTestResult.Success();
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
