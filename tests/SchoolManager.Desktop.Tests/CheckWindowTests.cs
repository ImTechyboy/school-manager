using System.Diagnostics;
using Xunit;

namespace SchoolManager.Desktop.Tests;

/// <summary>The window with the power-cut and speed checks opens, and CrashWriter can run beside it.</summary>
public sealed class CheckWindowTests
{
    [Fact]
    public async Task The_check_window_opens()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Screens need Windows.");

        using var app = Process.Start(new ProcessStartInfo(Path.Combine(Stage0Folder(), "SchoolManager.Stage0.exe"), ["--checks"]))!;

        try
        {
            for (var tries = 0; tries < 100 && !app.HasExited && app.MainWindowTitle.Length == 0; tries++)
            {
                await Task.Delay(200, TestContext.Current.CancellationToken);
                app.Refresh();
            }

            Assert.False(app.HasExited, "The window closed by itself.");
            Assert.Equal("School Manager - power-cut and speed checks", app.MainWindowTitle);
        }
        finally
        {
            app.Kill();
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
