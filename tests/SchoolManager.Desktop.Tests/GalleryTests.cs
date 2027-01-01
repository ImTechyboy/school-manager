using System.Diagnostics;
using System.Text.RegularExpressions;
using Xunit;

namespace SchoolManager.Desktop.Tests;

/// <summary>
/// TEST-044 (amounts typed and pasted into MoneyBox), the automatic part of TEST-043, and of "the Gallery works by keyboard alone". The Gallery writes
/// its pictures in Light and Dark and lists what is cut off or cannot be used with the keyboard.
/// A person still compares the pictures with the approved ones.
/// </summary>
public sealed partial class GalleryTests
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
            limit.CancelAfter(TimeSpan.FromMinutes(12));
            try
            {
                await app.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException) when (!TestContext.Current.CancellationToken.IsCancellationRequested)
            {
                // Stuck: say where. progress.txt has the name of each check as it started.
                app.Kill(entireProcessTree: true);
                var progress = Path.Combine(folder, "progress.txt");
                var last = File.Exists(progress) ? string.Join(Environment.NewLine, File.ReadAllLines(progress).TakeLast(12)) : "(no progress file)";
                Assert.Fail($"The Gallery was stopped after 12 minutes. The last checks that began:{Environment.NewLine}{last}");
            }


            var report = Path.Combine(folder, "report.txt");
            Assert.True(File.Exists(report), $"The Gallery stopped with {app.ExitCode} and wrote no report.");
            Assert.True(app.ExitCode == 0, File.ReadAllText(report));
            // 8 of the small controls, 10 of the page patterns and pop-ups in each theme, 13 of the
            // main window, 5 of classes and subjects, 8 of users, 11 of login and lock, 12 of backups, 6 of
            // the fee setup, 3 of auto-fill, 3 of discounts, 21 of students, 9 of a new admission,
            // 13 of collecting a fee, 6 of unpaid fees, 7 of the history, 11 of receipts (3 of the Print panel), 12 of cheques, 8 of refunds,
            // 8 of the daily book, 12 of an import, 19 of setup, 3 of the quick search, 10 of reports and 6 of the
            // home screens, 4 of the staff, 4 of machines, shifts and leave, 4 of the teacher home and the teachers of a section,
            // 2 of the attendance page, 3 of the staff attendance page (one of a late punch), 1 of the punch import, 4 of the exam setup and the grades, 2 of entering marks, 2 of the results, 2 of the new school year, 4 of the transport page (routes and vehicles in each theme) and 1 of the payroll page, and 6 of the window at half a screen (768 and 546 wide in each theme, and the menu over the page at both), and 2 of a class of 42 at 683 and 546 wide, and 5 of the students list at half a screen (the list at 1920, 683 and 546 wide, and the open panel at 683 and 546; at 1366 and 1080 it is the full-size picture), and 8 of the Settings tabs School, Calendar and holidays, Security and Printing (Light at 1080, Dark at 1366), and 2 of wrapping tabs at 546 wide (one in each theme), and 2 of the admin home (one in each theme), and 8 of receipts and unpaid fees at 683 and 546 wide (the list, and the open panel), and 5 of the home screens at 546 wide (accountant, principal, clerk, receptionist and teacher), and 4 of the cheques at 683 and 546 wide, and 2 of the reports at 683 and 546 wide, and 4 of the history at 683 and 546 wide, and 2 of collecting a fee at 683 and 546 wide, and 2 of an open report, and 2 of the student's profile at 546 wide (Details and Fees), and 1 of the certificates page at 546 wide, and 1 of the student import at 546 wide, and 1 of the refund at 546 wide.
            Assert.Equal(327, Directory.GetFiles(folder, "*.png").Length);
        }
        finally
        {
            // A retry that still passed leaves a line in progress.txt (BUG-665). Keep those lines before the folder goes: in the test output,
            // and, as CI does not show the output of a passing test, on the summary page of the run (BUG-667).
            // They name only the kind of error and made-up amounts, never a file name or a person.
            var noted = Path.Combine(folder, "progress.txt");
            if (File.Exists(noted))
            {
                var retries = File.ReadLines(noted).Where(one => Retry().IsMatch(one)).ToList();
                foreach (var line in retries)
                {
                    TestContext.Current.TestOutputHelper?.WriteLine(line);
                }

                if (retries.Count > 0 && Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } summary)
                {
                    File.AppendAllLines(summary, ["### Gallery retries", "", .. retries.Select(one => "- " + one), ""]);
                }
            }

            Directory.Delete(folder, recursive: true);
        }
    }

    [GeneratedRegex(@", try \d+ of \d+$")]
    private static partial Regex Retry();

    // This test runs from tests/<project>/bin/<configuration>/net10.0, and the app is built beside it.
    private static string Gallery()
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var root = output.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;

        return Path.Combine(root, "tools", "Gallery", "bin", output.Parent.Name, "net10.0-windows", "SchoolManager.Gallery.exe");
    }
}
