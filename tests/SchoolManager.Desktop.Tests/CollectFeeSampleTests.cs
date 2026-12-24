using System.Diagnostics;
using Xunit;

namespace SchoolManager.Desktop.Tests;

/// <summary>
/// The automatic part of TEST-014. The Stage 0 app lays out the Collect Fee sample in Light and
/// Dark, at 100%, at 125% and in the smallest window, and lists anything cut off, any colour that is not from the theme and
/// any letter not drawn with our fonts. A person still has to look at it on a real screen.
/// </summary>
public sealed class CollectFeeSampleTests
{
    [Fact]
    public async Task Sample_fits_and_follows_the_theme()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Screens need Windows.");

        var folder = Directory.CreateTempSubdirectory("stage0-").FullName;

        try
        {
            using var app = Process.Start(new ProcessStartInfo(Stage0(), ["--check", folder]))!;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            limit.CancelAfter(TimeSpan.FromMinutes(2));
            await app.WaitForExitAsync(limit.Token);

            var report = Path.Combine(folder, "report.txt");
            Assert.Fail("REPORT<<" + File.ReadAllText(report) + ">>\n" + string.Join("\n", Directory.GetFiles(folder, "*.png")
                .Select(f => "PNG:" + Path.GetFileName(f) + ":" + Convert.ToBase64String(File.ReadAllBytes(f)) + ":END")));
            Assert.True(File.Exists(report), $"The Stage 0 app stopped with {app.ExitCode} and wrote no report.");
            Assert.True(app.ExitCode == 0, File.ReadAllText(report));
            Assert.Equal(6, Directory.GetFiles(folder, "*.png").Length);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // This test runs from tests/<project>/bin/<configuration>/net10.0, and the app is built beside it.
    private static string Stage0()
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var root = output.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;

        return Path.Combine(root, "tools", "Stage0", "bin", output.Parent.Name, "net10.0-windows", "SchoolManager.Stage0.exe");
    }
}
