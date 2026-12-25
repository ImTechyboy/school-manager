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
            var names = new[] { "sections-0-1080", "sections-1-1080", "sections-2-1080", "sections-3-1366", "sections-4-1080", "sections-5-1366" };
            Assert.Fail(
                (File.Exists(report) ? File.ReadAllText(report) : "no report " + app.ExitCode) + "\n"
                + string.Join("\n", names.Select(n => Path.Combine(folder, n + ".png")).Where(File.Exists)
                    .Select(f => "PNG " + Path.GetFileNameWithoutExtension(f) + " " + Convert.ToBase64String(File.ReadAllBytes(f)))));
            Assert.True(File.Exists(report), $"The Gallery stopped with {app.ExitCode} and wrote no report.");
            Assert.True(app.ExitCode == 0, File.ReadAllText(report));
            // 8 of the small controls, 10 of the page patterns and pop-ups in each theme, 11 of the
            // main window and 5 of classes and subjects.
            Assert.Equal(44, Directory.GetFiles(folder, "*.png").Length);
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
