using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Stage0;

public partial class SampleWindow : Window
{
    public SampleWindow(ThemeService themes)
    {
        InitializeComponent();

        // At 125% a 1366x768 screen is only about 1093x576, so the window may not be larger than the screen.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);

        // Shown in the theme in use, so that its Light or Dark button says the right thing.
        var sample = new CollectFeeSample(themes);
        sample.ShowTheme(themes.Current);
        Content = sample;
        SizeChanged += (_, _) => KeepInsideScreen();
        StateChanged += (_, _) => KeepInsideScreen();
    }

    // A maximised window with its own title bar hangs a few pixels off each edge of its screen,
    // which need not be the main screen.
    private void KeepInsideScreen()
    {
        var content = (FrameworkElement)Content;
        content.Margin = default;
        var handle = new WindowInteropHelper(this).Handle;
        var screen = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };

        if (WindowState != WindowState.Maximized
            || !GetWindowRect(handle, out var window)
            || !GetMonitorInfo(MonitorFromWindow(handle, NearestMonitor), ref screen))
        {
            return;
        }

        var scale = VisualTreeHelper.GetDpi(this);
        content.Margin = new Thickness(
            Math.Max(0, screen.Work.Left - window.Left) / scale.DpiScaleX,
            Math.Max(0, screen.Work.Top - window.Top) / scale.DpiScaleY,
            Math.Max(0, window.Right - screen.Work.Right) / scale.DpiScaleX,
            Math.Max(0, window.Bottom - screen.Work.Bottom) / scale.DpiScaleY);
    }

    private const uint NearestMonitor = 2;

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

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
