using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SchoolManager.Desktop.Shell;

/// <summary>
/// Keeps the window inside the free area of the screen it is on, which need not be the main screen
/// (DEC-20, BUG-023). All sizes here are screen pixels until they are divided by the scale.
/// </summary>
public static class ScreenFit
{
    private const int GetMinMaxInfoMessage = 0x0024;
    private const uint NearestMonitor = 2;

    public static void Attach(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var largest = new Size(window.Width, window.Height);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            HwndSource.FromHwnd(handle).AddHook(MaximiseInside);
            Open(window, handle, largest);
        };
    }

    /// <summary>The size to open at, in WPF units, for a free area of this size.</summary>
    public static Size SizeFor(Size free) => SizeFor(free, new Size(1366, 720));

    /// <summary>The same, for a window that never needs to be larger than <paramref name="largest"/>.</summary>
    public static Size SizeFor(Size free, Size largest) =>
        new(Math.Min(largest.Width, free.Width), Math.Min(largest.Height, free.Height));

    // On the screen with the mouse, which is where the user started the app.
    private static void Open(Window window, IntPtr handle, Size largest)
    {
        var screen = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };

        if (!GetCursorPos(out var mouse) || !GetMonitorInfo(MonitorFromPoint(mouse, NearestMonitor), ref screen))
        {
            return;
        }

        // Moving there first makes the window take that screen's scale.
        SetWindowPos(handle, IntPtr.Zero, screen.Work.Left, screen.Work.Top, 0, 0, 0x0001 | 0x0004 | 0x0010);
        var scale = GetDpiForWindow(handle) / 96.0;
        var free = new Size((screen.Work.Right - screen.Work.Left) / scale, (screen.Work.Bottom - screen.Work.Top) / scale);
        var size = SizeFor(free, largest);

        // On a screen too small even for the smallest window, the screen wins.
        window.MinWidth = Math.Min(window.MinWidth, free.Width);
        window.MinHeight = Math.Min(window.MinHeight, free.Height);
        window.Width = size.Width;
        window.Height = size.Height;

        var width = (int)Math.Round(size.Width * scale);
        var height = (int)Math.Round(size.Height * scale);
        SetWindowPos(
            handle,
            IntPtr.Zero,
            screen.Work.Left + ((screen.Work.Right - screen.Work.Left - width) / 2),
            screen.Work.Top + ((screen.Work.Bottom - screen.Work.Top - height) / 2),
            width,
            height,
            0x0004 | 0x0010);
    }

    // A window with its own title bar would otherwise cover the taskbar, or hang off the screen.
    private static IntPtr MaximiseInside(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        var screen = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };

        if (message == GetMinMaxInfoMessage && GetMonitorInfo(MonitorFromWindow(window, NearestMonitor), ref screen))
        {
            var limits = Marshal.PtrToStructure<MinMaxInfo>(l);
            limits.MaxPosition.X = screen.Work.Left - screen.Screen.Left;
            limits.MaxPosition.Y = screen.Work.Top - screen.Screen.Top;
            limits.MaxSize.X = screen.Work.Right - screen.Work.Left;
            limits.MaxSize.Y = screen.Work.Bottom - screen.Work.Top;
            Marshal.StructureToPtr(limits, l, false);
        }

        // Left unhandled, so that WPF still adds the smallest size.
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public Point32 Reserved;
        public Point32 MaxSize;
        public Point32 MaxPosition;
        public Point32 MinTrackSize;
        public Point32 MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Edges Screen;
        public Edges Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point32 point);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point32 point, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
