using System.Diagnostics;
using Xunit;

namespace SchoolManager.Desktop.Tests;

/// <summary>The Stage 0 window opens, its automatic checks run, and CrashWriter can run beside it.</summary>
public sealed class CheckWindowTests
{
    [Fact]
    public async Task The_check_window_opens()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Screens need Windows.");

        using var app = Process.Start(new ProcessStartInfo(Path.Combine(Stage0Folder(), "SchoolManager.Stage0.exe"), []))!;

        try
        {
            for (var tries = 0; tries < 100 && !app.HasExited && app.MainWindowTitle.Length == 0; tries++)
            {
                await Task.Delay(200, TestContext.Current.CancellationToken);
                app.Refresh();
            }

            Assert.False(app.HasExited, "The window closed by itself.");
            Assert.Equal("School Manager - Stage 0 checks", app.MainWindowTitle);
        }
        finally
        {
            app.Kill();
        }
    }

    // The start-up, locked database and Windows key checks, with the real app and real DPAPI.
    [Fact]
    public async Task The_automatic_checks_pass_and_are_written_to_the_report()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Screens need Windows.");

        var folder = Directory.CreateTempSubdirectory("stage0-checks-").FullName;

        try
        {
            using var app = Process.Start(new ProcessStartInfo(Path.Combine(Stage0Folder(), "SchoolManager.Stage0.exe"), ["--run-checks", folder]))!;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            limit.CancelAfter(TimeSpan.FromMinutes(5));
            await app.WaitForExitAsync(limit.Token);

            var report = await File.ReadAllTextAsync(
                Assert.Single(Directory.GetFiles(folder, "stage0-report-*.txt")), TestContext.Current.CancellationToken);
            Assert.Contains("[Passed] Starts and closes cleanly 20 times", report);
            Assert.Contains("[Passed] Locked database saves, reads and refuses a wrong key", report);
            Assert.Contains("[Passed] Windows protects the key and gives it back (DPAPI)", report);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task CrashWriter_beside_the_app_starts_and_says_what_is_wrong_in_plain_words()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Stage 0 runs on Windows.");

        var empty = Directory.CreateTempSubdirectory("writer-").FullName;

        try
        {
            using var writer = Process.Start(new ProcessStartInfo(Path.Combine(Stage0Folder(), "CrashWriter.exe"), [empty])
            {
                // Held open, as CrashCheck holds it: CrashWriter ends when its input does.
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
            })!;
            var said = await writer.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            await writer.WaitForExitAsync(TestContext.Current.CancellationToken);

            Assert.Equal(2, writer.ExitCode);
            Assert.StartsWith("The saved key was not found.", said);
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
        }
    }

    // This test runs from tests/<project>/bin/<configuration>/net10.0, and the app is built beside it.
    private static string Stage0Folder()
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var root = output.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;

        return Path.Combine(root, "tools", "Stage0", "bin", output.Parent.Name, "net10.0-windows");
    }
}
