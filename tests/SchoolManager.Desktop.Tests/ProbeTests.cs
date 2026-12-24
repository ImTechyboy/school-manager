using System.Diagnostics;
using Xunit;

namespace SchoolManager.Desktop.Tests;

public sealed class ProbeTests
{
    [Fact]
    public async Task Probe_publish_and_pictures()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows.");
        var root = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.Parent!.Parent!.FullName;

        var info = new ProcessStartInfo(@"C:\Program Files\Git\bin\bash.exe", ["build/publish-stage0.sh"])
        { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true };
        using var publish = Process.Start(info)!;
        var errors = publish.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        var said = await publish.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await publish.WaitForExitAsync(TestContext.Current.CancellationToken);

        var folder = Directory.CreateTempSubdirectory("probe-").FullName;
        var exe = Path.Combine(root, "artifacts", "SchoolManagerStage0", "SchoolManager.Stage0.exe");
        var start = new ProcessStartInfo(exe, ["--run-checks", folder]);
        // No installed .NET may be used.
        start.Environment["DOTNET_ROOT"] = folder;
        using var app = Process.Start(start)!;
        await app.WaitForExitAsync(TestContext.Current.CancellationToken);

        var text = $"PUBLISH {publish.ExitCode} {said.Split('\n').Length} {await errors}\nAPP {app.ExitCode}\n"
            + string.Join("", Directory.GetFiles(folder, "*.txt").Select(File.ReadAllText))
            + string.Join("", Directory.GetFiles(folder, "*.png").Select(f => $"\nPNG {Path.GetFileName(f)} {Convert.ToBase64String(File.ReadAllBytes(f))}"));
        var writer = Path.Combine(root, "artifacts", "SchoolManagerStage0", "CrashWriter.exe");
        using var crash = Process.Start(new ProcessStartInfo(writer, [folder]) { RedirectStandardInput = true, RedirectStandardOutput = true })!;
        var wrote = await crash.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.Fail($"WRITER {wrote}\n{text}");
    }
}
