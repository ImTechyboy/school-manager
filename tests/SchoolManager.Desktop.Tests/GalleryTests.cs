using System.Diagnostics;
using Xunit;

namespace SchoolManager.Desktop.Tests;

/// <summary>
/// The automatic part of TEST-043 and of "the Gallery works by keyboard alone". The Gallery writes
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
            var dump = File.Exists(report) ? File.ReadAllText(report) : "none";
            foreach (var png in Directory.GetFiles(folder, "*.png").Where(p => !p.Contains("-125"))))
            {
                dump += $"\nPNG {Path.GetFileName(png)} {Convert.ToBase64String(File.ReadAllBytes(png))} END";
            }
            Assert.Fail(dump);
            Assert.True(File.Exists(report), $"The Gallery stopped with {app.ExitCode} and wrote no report.");
            Assert.True(app.ExitCode == 0, File.ReadAllText(report));
            Assert.Equal(8, Directory.GetFiles(folder, "*.png").Length);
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
