using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Serilog;
using Serilog.Core;
using SchoolManager.Application.Backup;

namespace SchoolManager.Desktop.Shell;

/// <summary>An error of the app's own, which adds a few safe words to its log line.</summary>
public interface ILogNote
{
    /// <summary>Only numbers and names from the code. Never anything a user typed or stored.</summary>
    string Note { get; }
}

/// <summary>A start that did not get to the main window, for the log.</summary>
public sealed class StartProblem(StartState state, int? code) : Exception("The app did not start."), ILogNote
{
    public string Note => code is null ? $"{state}" : $"{state} code {code}";
}

/// <summary>
/// The log (ARCHITECTURE.md section 4): one file a day, kept 30 days, at most 10 MB each. It holds
/// no names, amounts, keys or SQL values, so an error's own words are never written: they can hold
/// any of those, and a file path holds the Windows user's name.
/// </summary>
public sealed class AppLog : IDisposable
{
    private readonly Logger _log;

    public AppLog(string folder) => _log = new LoggerConfiguration()
        .WriteTo.File(
            Path.Combine(folder, "app-.log"),
            formatProvider: CultureInfo.InvariantCulture,
            rollingInterval: RollingInterval.Day,
            fileSizeLimitBytes: 10 * 1024 * 1024,
            retainedFileCountLimit: null,
            retainedFileTimeLimit: TimeSpan.FromDays(30))
        .CreateLogger();

    /// <summary>Writes the error and gives the short number it can be found by.</summary>
    public string Unexpected(Exception error)
    {
        var number = Convert.ToHexString(RandomNumberGenerator.GetBytes(2));
        _log.Error("Error {Number}: {Details}", number, Describe(error));
        return number;
    }

    public void Problem(Exception error) => _log.Warning("Problem: {Details}", Describe(error));

    public void Dispose() => _log.Dispose();

    /// <summary>The kinds of error and where they happened, without any of their words.</summary>
    public static string Describe(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var text = new StringBuilder();

        for (var at = error; at is not null; at = at.InnerException)
        {
            text.Append(at.GetType().FullName).Append(CultureInfo.InvariantCulture, $" (0x{at.HResult:X8})");

            if (at is ILogNote noted)
            {
                text.Append(' ').Append(noted.Note);
            }

            // Method names only. The full trace can name folders on the PC that built the app.
            foreach (var frame in new System.Diagnostics.StackTrace(at).GetFrames())
            {
                if (frame.GetMethod() is { } method)
                {
                    text.AppendLine().Append("  at ").Append(method.DeclaringType?.FullName).Append('.').Append(method.Name);
                }
            }

            text.AppendLine();
        }

        return text.ToString();
    }
}
