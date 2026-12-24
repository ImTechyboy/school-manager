using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace SchoolManager.Stage0;

/// <summary>Opens and closes this app 20 times. Each one must open its window and end without an error.</summary>
internal static class StartCheck
{
    public const string Argument = "--start-check";

    private const int Times = 20;

    // Long, because the virtual machine is slow.
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(2);

    public static CheckOutcome Run(string program, Action<string>? progress = null)
    {
        var slowest = TimeSpan.Zero;

        for (var i = 1; i <= Times; i++)
        {
            progress?.Invoke($"Starting and closing: {i} of {Times}.");
            var clock = Stopwatch.StartNew();

            try
            {
                using var app = Process.Start(new ProcessStartInfo(program, [Argument]))!;

                if (!app.WaitForExit(Longest))
                {
                    app.Kill();
                    return new(CheckStatus.Failed, $"Start {i} did not close within 2 minutes.");
                }

                if (app.ExitCode != 0)
                {
                    return new(CheckStatus.Failed, $"Start {i} ended with error {app.ExitCode}.");
                }
            }
            catch (Win32Exception error)
            {
                return new(CheckStatus.Failed, $"Start {i} could not be tried (Windows error {error.NativeErrorCode}).");
            }

            slowest = clock.Elapsed > slowest ? clock.Elapsed : slowest;
        }

        return new(CheckStatus.Passed, string.Create(
            CultureInfo.InvariantCulture,
            $"{Times} of {Times} starts opened and closed. The slowest took {slowest.TotalSeconds:0.0} seconds. "
                + $"The 5-second target is tested later with the real login screen."));
    }
}
