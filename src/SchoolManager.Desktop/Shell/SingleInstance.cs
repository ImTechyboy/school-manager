using System.Runtime.InteropServices;
using System.Security.Principal;

namespace SchoolManager.Desktop.Shell;

/// <summary>
/// One running copy on the whole PC, also across Windows users (DEC-36). Windows drops the lock by
/// itself when the app ends, however it ends.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string Lock = @"Global\SchoolManager.Running";

    private readonly string _call;
    private Mutex? _mutex;
    private EventWaitHandle? _event;
    private RegisteredWaitHandle? _waiting;

    public SingleInstance()
    {
        using var user = WindowsIdentity.GetCurrent();
        // One name for each Windows user, so a second start can call only its own user's window.
        _call = $@"Global\SchoolManager.Show.{user.User?.Value}";
    }

    /// <summary>Takes the lock. True if another copy already has it.</summary>
    public bool IsTaken()
    {
        try
        {
            _mutex = new Mutex(false, Lock, out var made);
            return !made;
        }
        catch (UnauthorizedAccessException)
        {
            // It belongs to another Windows user.
            return true;
        }
    }

    /// <summary>Asks this Windows user's running copy to come to the front. False if there is none.</summary>
    public bool CallMine()
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(_call, out var call))
            {
                return false;
            }

            using (call)
            {
                // This start was just clicked, so it may hand the front to the other one.
                AllowSetForegroundWindow(AnyProcess);
                call.Set();
            }

            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Runs <paramref name="show"/>, on another thread, each time a second start calls.</summary>
    public void Answer(Action show)
    {
        _event = new EventWaitHandle(false, EventResetMode.AutoReset, _call);
        _waiting = ThreadPool.RegisterWaitForSingleObject(_event, (_, _) => show(), null, Timeout.Infinite, false);
    }

    public void Dispose()
    {
        _waiting?.Unregister(null);
        _event?.Dispose();
        _mutex?.Dispose();
    }

    private const int AnyProcess = -1;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int process);
}
