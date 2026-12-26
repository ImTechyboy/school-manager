using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Shell;

namespace SchoolManager.Desktop.Screens.UI02_Lock;

/// <summary>
/// Locks the app after the set time without mouse or keyboard use, or on Lock / Out. Every window of
/// the app is hidden, not closed, so open work is still there afterwards.
/// </summary>
public sealed class ScreenLock : IDisposable
{
    private const int Hide = 0;
    private const int ShowWithoutActivating = 8;
    private const uint CloseMessage = 0x0010;

    private readonly ShellWindow _shell;
    private readonly SessionLock _session;
    private readonly Func<int> _minutes;
    private readonly Func<long> _now;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly List<IntPtr> _hidden = [];
    private long _lastUse;
    private Point _pointer;

    /// <param name="now">Milliseconds that only go forward. They go on while the PC sleeps.</param>
    public ScreenLock(ShellWindow shell, SessionLock session, Func<int> minutes, Func<long>? now = null)
    {
        _shell = shell;
        _session = session;
        _minutes = minutes;
        _now = now ?? (() => Environment.TickCount64);
        _lastUse = _now();
        _shell.LockAsked += OnAsked;
        InputManager.Current.PreProcessInput += OnInput;
        _timer.Tick += (_, _) => Check();
        _timer.Start();
    }

    /// <summary>The lock screen, while it is up.</summary>
    public LockWindow? Window { get; private set; }

    /// <summary>"Log in as someone else" was chosen, and unsaved work may be lost.</summary>
    public event EventHandler? SomeoneElse;

    /// <summary>Locks if nobody has used the app for the school's lock time.</summary>
    public void Check()
    {
        if (IsDue())
        {
            Lock();
        }
    }

    public void Lock()
    {
        if (Window is not null || _shell.IsClosingDown)
        {
            return;
        }

        _session.Lock();
        EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
        {
            if (IsWindowVisible(window))
            {
                _hidden.Add(window);
            }

            return true;
        }, IntPtr.Zero);

        foreach (var window in _hidden)
        {
            ShowWindow(window, Hide);
        }

        Window = new LockWindow(_session);

        if (_shell.IsPractice)
        {
            Window.PracticeNote.Visibility = System.Windows.Visibility.Visible;
        }

        Window.Opened += (_, _) => Open();
        Window.SomeoneElseAsked += (_, _) => LogInAsSomeoneElse();
        Window.Show();
        Window.Activate();
    }

    /// <summary>Takes the lock screen away and brings back what was there.</summary>
    public void Open()
    {
        if (Window is not { } window)
        {
            return;
        }

        Window = null;

        for (var i = _hidden.Count - 1; i >= 0; i--)
        {
            ShowWindow(_hidden[i], ShowWithoutActivating);
        }

        var front = _hidden.Count > 0 ? _hidden[0] : new WindowInteropHelper(_shell).Handle;
        _hidden.Clear();
        _lastUse = _now();
        window.Finish();
        SetForegroundWindow(front);
    }

    public void Dispose()
    {
        _timer.Stop();
        InputManager.Current.PreProcessInput -= OnInput;
        _shell.LockAsked -= OnAsked;
        Window?.Finish();
        Window = null;
    }

    private void LogInAsSomeoneElse()
    {
        if (_shell.HoldsUnsavedWork && !ConfirmBox.LeaveWithoutSaving(Window))
        {
            return;
        }

        // Boxes still open behind the lock are closed, never shown.
        var shell = new WindowInteropHelper(_shell).Handle;

        foreach (var window in _hidden.Where(window => window != shell))
        {
            PostMessage(window, CloseMessage, IntPtr.Zero, IntPtr.Zero);
        }

        _session.End();
        SomeoneElse?.Invoke(this, EventArgs.Empty);
    }

    private void OnAsked(object? sender, EventArgs e) => Lock();

    private void OnInput(object sender, PreProcessInputEventArgs e)
    {
        switch (e.StagingItem.Input)
        {
            case KeyEventArgs or MouseButtonEventArgs or MouseWheelEventArgs or TouchEventArgs:
                Used(e);
                break;

            // Windows also reports a move when only the screen under a still pointer changed.
            case MouseEventArgs when GetCursorPos(out var at) && (at.X != _pointer.X || at.Y != _pointer.Y):
                _pointer = new Point(at.X, at.Y);
                Used(e);
                break;
        }
    }

    // After sleep, input arrives before the timer runs, so the time is checked before it counts as use
    // (BUG-119). Input that finds the time over is dropped, and the screen locks.
    private void Used(PreProcessInputEventArgs e)
    {
        if (IsDue())
        {
            e.Cancel();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Send, Lock);
        }
        else
        {
            _lastUse = _now();
        }
    }

    private bool IsDue()
    {
        var idle = TimeSpan.FromMilliseconds(_now() - _lastUse);

        // The setting is at least a minute, so it is not read before that.
        return Window is null && !_shell.IsClosingDown && idle >= TimeSpan.FromMinutes(1)
            && SessionLock.IsDue(idle, _minutes());
    }

    private delegate bool WindowFound(IntPtr window, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct Position
    {
        public int X;
        public int Y;
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumThreadWindows(uint thread, WindowFound found, IntPtr data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Position position);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
}
