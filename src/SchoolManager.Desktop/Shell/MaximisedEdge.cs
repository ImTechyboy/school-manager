using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace SchoolManager.Desktop.Shell;

/// <summary>
/// A maximised window with its own title bar can hang a few pixels off the edges of its screen, which need not be the main screen. How
/// far is measured, not assumed: the window already fits when <see cref="ScreenFit"/> answers the size of the free area of the screen, and
/// then nothing is added. The content is padded by what hangs over, and by nothing else.
/// </summary>
public static class MaximisedEdge
{
    private const uint NearestMonitor = 2;

    /// <summary>What hangs over each edge of the free area of the screen, in device independent pixels. None when the window is not maximised.</summary>
    public static Thickness Of(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var screen = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };

        if (window.WindowState != WindowState.Maximized || handle == IntPtr.Zero
            || !GetWindowRect(handle, out var rect)
            || !GetMonitorInfo(MonitorFromWindow(handle, NearestMonitor), ref screen))
        {
            return default;
        }

        var scale = VisualTreeHelper.GetDpi(window);
        return new Thickness(
            Math.Max(0, screen.Work.Left - rect.Left) / scale.DpiScaleX,
            Math.Max(0, screen.Work.Top - rect.Top) / scale.DpiScaleY,
            Math.Max(0, rect.Right - screen.Work.Right) / scale.DpiScaleX,
            Math.Max(0, rect.Bottom - screen.Work.Bottom) / scale.DpiScaleY);
    }

    /// <summary>The free area of the screen the window is on, in device pixels, for the checks.</summary>
    public static (int Left, int Top, int Right, int Bottom) FreeArea(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var screen = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(MonitorFromWindow(handle, NearestMonitor), ref screen)
            ? (screen.Work.Left, screen.Work.Top, screen.Work.Right, screen.Work.Bottom)
            : default;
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
    private static extern bool GetWindowRect(IntPtr window, out Edges edges);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
