using System.Globalization;
using System.Text;

namespace SchoolManager.Stage0;

/// <summary>What the report says about the PC. No name of a person, PC or printer.</summary>
internal sealed record PcInfo(string Windows, double MemoryGb, string Processor, int Threads, int ScalingPercent, string Screen);

/// <summary>The one report to send back (TASK-008).</summary>
internal static class ReportWriter
{
    public const string DoesNotCount = "Does not count (virtual machine)";

    /// <summary>"Windows 11" reports itself as version 10.0, so the build number tells them apart.</summary>
    public static string WindowsName(Version version) => version.Build >= 22000 ? "Windows 11" : "Windows 10";

    public static string FileName(Version version) => $"stage0-report-{WindowsName(version).Replace(' ', '-').ToLowerInvariant()}.txt";

    public static string StatusText(Stage0State state, string id) =>
        id == CheckList.SpeedRow && state.VirtualMachine
            ? DoesNotCount
            : state.Result(id).Status switch
            {
                CheckStatus.Passed => "Passed",
                CheckStatus.Failed => "Failed",
                _ => "Not tested",
            };

    /// <summary>
    /// Every result, in the order of the window. <paramref name="twoScreens"/> says whether the
    /// second screen row applies to this PC.
    /// </summary>
    public static string Write(Stage0State state, PcInfo pc, bool twoScreens, DateTime when)
    {
        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture, $"School Manager Stage 0 report, {when.ToString("d MMM yyyy, h:mm tt", CultureInfo.InvariantCulture)}");
        report.AppendLine(CultureInfo.InvariantCulture, $"Windows: {pc.Windows}");
        report.AppendLine(CultureInfo.InvariantCulture, $"Virtual machine: {(state.VirtualMachine ? "yes (speed does not count)" : "no")}");
        report.AppendLine(CultureInfo.InvariantCulture, $"Memory: {pc.MemoryGb:0.0} GB");
        report.AppendLine(CultureInfo.InvariantCulture, $"Processor: {pc.Processor} ({pc.Threads} threads)");
        report.AppendLine(CultureInfo.InvariantCulture, $"Screen: {pc.Screen} at {pc.ScalingPercent}% scaling");
        report.AppendLine(CultureInfo.InvariantCulture,
            $"Printer driver: {(state.PrinterDrivers.Count == 0 ? "none chosen" : string.Join("; ", state.PrinterDrivers))}");
        report.AppendLine();

        foreach (var row in CheckList.Rows)
        {
            if (row.Id == CheckList.SecondScreenRow && !twoScreens && !state.Results.ContainsKey(row.Id))
            {
                report.AppendLine(CultureInfo.InvariantCulture, $"[Not tested] {row.Title} (this PC has one screen)");
                continue;
            }

            var result = state.Result(row.Id);
            report.AppendLine(CultureInfo.InvariantCulture, $"[{StatusText(state, row.Id)}] {row.Title}");

            foreach (var line in result.Details)
            {
                report.AppendLine(CultureInfo.InvariantCulture, $"    {line}");
            }

            if (!string.IsNullOrWhiteSpace(result.Note))
            {
                report.AppendLine(CultureInfo.InvariantCulture, $"    Note: {result.Note.ReplaceLineEndings(" ").Trim()}");
            }
        }

        report.AppendLine("[Not tested] 80mm receipt on a real thermal printer (no printer yet)");
        return report.ToString();
    }
}
