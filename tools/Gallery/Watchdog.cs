using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Gallery;

/// <summary>
/// The Gallery runs every check on one thread, so one question that nobody answers, or one wait that never ends, stops it for good
/// (the CI job then waited 8 minutes and could only say "SettingsCheck.Run"). This names the check that is stuck, and does not wait:
/// a question of the app (ConfirmBox, ApprovalBox) that stays open is closed and reported, and a check that takes too long ends the
/// Gallery with a report that says which check it was, which windows were open, and whether the screen still answered.
/// </summary>
internal static class Watchdog
{
    private const int CheckSeconds = 120;
    private const int QuestionSeconds = 10;

    private static readonly object Lock = new();
    private static readonly Dictionary<Window, DateTime> Open = [];
    private static readonly List<string> Found = [];
    private static string _check = "(not started)";
    private static DateTime _since = DateTime.UtcNow;
    private static string _folder = string.Empty;
    private static Dispatcher? _screen;
    private static uint _screenThread;
    private static System.Threading.Timer? _clock;
    private static DispatcherTimer? _questions;

    /// <summary>What the watchdog found. Added to the report at the end.</summary>
    internal static IReadOnlyList<string> Problems
    {
        get
        {
            lock (Lock)
            {
                return [.. Found];
            }
        }
    }

    /// <summary>Called on the thread of the screen, once, before the first check.</summary>
    internal static void Start(string folder)
    {
        _folder = folder;
        _screen = Dispatcher.CurrentDispatcher;
        _screenThread = GetCurrentThreadId();
        _since = DateTime.UtcNow;
        _questions = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(1) };
        _questions.Tick += (_, _) => Questions();
        _questions.Start();
        _clock = new System.Threading.Timer(_ => Tick(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    /// <summary>A new check begins, so its time starts again.</summary>
    internal static void Begin(string check)
    {
        lock (Lock)
        {
            _check = check;
            _since = DateTime.UtcNow;
        }
    }

    internal static void Stop()
    {
        _clock?.Dispose();
        _questions?.Stop();
    }

    // On the thread of the screen: a question that nobody answers is closed, and the check that asked it is named.
    private static void Questions()
    {
        if (System.Windows.Application.Current is not { } app)
        {
            return;
        }

        var now = DateTime.UtcNow;

        foreach (var window in app.Windows.OfType<Window>().Where(one => one is ConfirmBox or ApprovalBox && one.IsVisible).ToList())
        {
            Open.TryAdd(window, now);

            if ((now - Open[window]).TotalSeconds < QuestionSeconds)
            {
                continue;
            }

            string check;

            lock (Lock)
            {
                check = _check;
                Found.Add($"{check}: a question stayed open for {QuestionSeconds} seconds and nobody answered it: \"{Words(window)}\"");
            }

            Open.Remove(window);

            try
            {
                window.DialogResult = false;
            }
            catch (InvalidOperationException)
            {
                window.Close();
            }
        }

        foreach (var gone in Open.Keys.Where(one => !one.IsVisible).ToList())
        {
            Open.Remove(gone);
        }
    }

    // On a thread of its own: the check has run too long.
    private static void Tick()
    {
        string check;
        DateTime since;

        lock (Lock)
        {
            (check, since) = (_check, _since);
        }

        if ((DateTime.UtcNow - since).TotalSeconds < CheckSeconds)
        {
            return;
        }

        var text = new StringBuilder();
        text.AppendLine($"The check \"{check}\" ran for more than {CheckSeconds} seconds and was stopped.");

        try
        {
            var windows = (string)_screen!.Invoke(
                () => string.Join("; ", System.Windows.Application.Current.Windows.OfType<Window>().Select(one => $"{one.GetType().Name} \"{one.Title}\" {(one.IsVisible ? "shown" : "hidden")}")),
                DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(5));
            text.AppendLine($"The screen still answers. Windows of the app: {windows}");
        }
        catch (TimeoutException)
        {
            text.AppendLine("The screen does not answer: the check is in a loop that never ends, or a window of the system waits for a click.");
        }

        // Written first: if reading the windows of the system hangs, the report still names the check.
        File.WriteAllText(Path.Combine(_folder, "report.txt"), text.ToString());
        text.AppendLine($"Windows of the system on the screen's thread: {Native()}");
        text.AppendLine("The last checks that began:");

        try
        {
            text.AppendLine(string.Join(Environment.NewLine, File.ReadAllLines(Path.Combine(_folder, "progress.txt")).TakeLast(8)));
            text.AppendLine(string.Join(Environment.NewLine, Problems));
        }
        catch (IOException)
        {
            text.AppendLine("(no progress file)");
        }

        File.WriteAllText(Path.Combine(_folder, "report.txt"), text.ToString());
        Environment.Exit(3);
    }

    private static string Words(Window window) =>
        (window.FindName("Heading") as TextBlock)?.Text ?? window.Title;

    private static string Native()
    {
        var found = new List<string>();

        EnumThreadWindows(_screenThread, (handle, _) =>
        {
            var title = new StringBuilder(200);
            var type = new StringBuilder(100);
            _ = InternalGetWindowText(handle, title, title.Capacity);
            _ = GetClassName(handle, type, type.Capacity);
            found.Add($"{type} \"{title}\" {(IsWindowVisible(handle) ? "shown" : "hidden")}");
            return true;
        }, IntPtr.Zero);

        return string.Join("; ", found);
    }

    private delegate bool EnumWindows(IntPtr handle, IntPtr state);

    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint thread, EnumWindows each, IntPtr state);

    // Only reads the title: GetWindowText sends a message to the thread of the window and waits, which never ends in a loop.
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int InternalGetWindowText(IntPtr handle, StringBuilder text, int most);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr handle, StringBuilder text, int most);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
