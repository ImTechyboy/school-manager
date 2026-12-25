using System.Diagnostics;
using Xunit;

namespace SchoolManager.Desktop.Tests;

/// <summary>
/// TEST-044 (amounts typed and pasted into MoneyBox), the automatic part of TEST-043, and of "the Gallery works by keyboard alone". The Gallery writes
/// its pictures in Light and Dark and lists what is cut off or cannot be used with the keyboard.
/// A person still compares the pictures with the approved ones.
/// </summary>
public sealed class GalleryTests
{
    [Fact]
    public async Task Gallery_fits_and_works_by_keyboard()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Screens need Windows.");

        var folder = Directory.CreateTempSubdirectory("gallery-").FullName;

        try
        {
            using var app = Process.Start(new ProcessStartInfo(Gallery(), ["--check", folder]))!;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            limit.CancelAfter(TimeSpan.FromMinutes(2));
            await app.WaitForExitAsync(limit.Token);

            var report = Path.Combine(folder, "report.txt");
            var dump = string.Join("\n", new[] { "Light-list-Rows", "Light-drawer", "Light-list-Error", "Light-approval", "Dark-drawer", "Dark-report", "Light-confirm" }
                .Select(n => Path.Combine(folder, $"pages-{n}.png")).Where(File.Exists)
                .Select(f => "PIC " + Path.GetFileName(f) + " " + Convert.ToBase64String(File.ReadAllBytes(f))));
            Assert.Fail((File.Exists(report) ? File.ReadAllText(report) : "no report") + "\nPICTURES\n" + dump);
            Assert.True(File.Exists(report), $"The Gallery stopped with {app.ExitCode} and wrote no report.");
            Assert.True(app.ExitCode == 0, File.ReadAllText(report));
            // 8 of the small controls, and 10 of the page patterns and pop-ups in each theme.
            Assert.Equal(26, Directory.GetFiles(folder, "*.png").Length);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // This test runs from tests/<project>/bin/<configuration>/net10.0, and the app is built beside it.
    private static string Gallery()
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var root = output.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;

        return Path.Combine(root, "tools", "Gallery", "bin", output.Parent.Name, "net10.0-windows", "SchoolManager.Gallery.exe");
    }
}
