using System.Windows.Threading;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// Calls <see cref="MachineJob.TickAsync"/> about once a minute while the app is open (TASK-078 part 2). It runs on the app's own
/// timer, so it goes on while the screen is locked: the lock only hides the windows and the database stays open. It stops when the
/// window of the signed-in user closes (another user signs in, or the app ends). Ticks never overlap.
/// </summary>
public sealed class MachineJobTimer : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(20) };
    private readonly MachineJob _job;
    private readonly CurrentUser _user;
    private bool _running;

    public MachineJobTimer(MachineJob job, CurrentUser user)
    {
        _job = job;
        _user = user;
        _timer.Tick += async (_, _) => await TickAsync();
        _timer.Start();
    }

    /// <summary>One tick: the machines that are due are read. A tick that finds the last one still running does nothing.</summary>
    public async Task TickAsync()
    {
        if (_running)
        {
            return;
        }

        _running = true;
        _timer.Interval = TimeSpan.FromMinutes(1);

        try
        {
            await _job.TickAsync(_user);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A failed tick is tried again at the next one. The reads write their own errors to the machine's row.
        }
        finally
        {
            _running = false;
        }
    }

    public void Dispose() => _timer.Stop();
}
