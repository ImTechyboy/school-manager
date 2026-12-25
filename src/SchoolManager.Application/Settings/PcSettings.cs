using System.Text.Json;
using System.Text.Json.Serialization;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.SchoolSettings;

public enum ReceiptLayout
{
    A4,
    Thermal,
}

/// <summary>What is kept for each PC, in <c>pc.json</c> and not in the database.</summary>
/// <param name="Printer">The chosen printer's name, or null before one is chosen.</param>
public sealed record PcSettings(
    string? Printer,
    [property: JsonPropertyName("receiptLayout")] ReceiptLayout Layout);

public interface IPcSettings
{
    PcSettings Read();

    Result Save(PcSettings settings);
}

public sealed record TestPrint(bool Printed, string Message);

public interface IReceiptPrinter
{
    IReadOnlyList<string> Printers();

    /// <summary>Slow, so it is not called on the screen's thread.</summary>
    TestPrint PrintTestPage(ReceiptLayout layout, string printer);
}

/// <summary>
/// <c>pc.json</c> (ARCHITECTURE.md section 4). A file that is missing or cannot be read gives the
/// starting values: A4, and no printer chosen.
/// </summary>
public sealed class PcSettingsFile(string path) : IPcSettings
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper) },
    };

    public PcSettings Read()
    {
        var starting = new PcSettings(Printer: null, ReceiptLayout.A4);

        try
        {
            var read = JsonSerializer.Deserialize<PcSettings>(File.ReadAllText(path), Json);

            return read is not null && Enum.IsDefined(read.Layout) ? read : starting;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return starting;
        }
    }

    public Result Save(PcSettings settings)
    {
        try
        {
            var full = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);

            // Written beside it first, so that a power cut leaves the old file whole.
            var next = full + ".new";

            using (var file = File.Create(next))
            {
                JsonSerializer.Serialize(file, settings, Json);
                file.Flush(flushToDisk: true);
            }

            File.Move(next, full, overwrite: true);
            return Result.Success();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Result.Failure(new AppError(
                AppErrorKind.Outside, "This PC's printer settings could not be saved. Please try again."));
        }
    }
}

/// <summary>The Printing section as it is shown.</summary>
public sealed record PrintingSettings(string? Printer, ReceiptLayout Layout, bool ReceiptHindi, IReadOnlyList<string> Printers);

/// <summary>
/// The layout may be changed by anyone who opens Settings, and the Hindi names by those allowed an
/// item marked A.
/// </summary>
public sealed class ReadPrintingAction(IUnitOfWorkFactory work, IPcSettings pc, IReceiptPrinter printer) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.View);

    public async Task<Result<PrintingSettings>> RunAsync(CurrentUser user)
    {
        var allowed = SettingsAccess.Check(user, Permission, Settings.ReceiptHindi.Owner);

        return allowed.IsSuccess
            ? await Task.Run(() => work.Run(unit =>
            {
                var here = pc.Read();

                return Result.Success(new PrintingSettings(
                    here.Printer, here.Layout, unit.Settings.Get(Settings.ReceiptHindi), printer.Printers()));
            }))
            : Result.Failure<PrintingSettings>(allowed.Error!);
    }
}

public sealed class SavePrintingAction(IUnitOfWorkFactory work, IPcSettings pc) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, PcSettings here, bool receiptHindi)
    {
        ArgumentNullException.ThrowIfNull(here);
        var allowed = SettingsAccess.Check(user, Permission, Settings.ReceiptHindi.Owner);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (!Enum.IsDefined(here.Layout))
        {
            return Result.Failure(new AppError(AppErrorKind.Input, "Choose A4 or 80mm."));
        }

        return await Task.Run(() => work.Run(unit =>
        {
            var change = new SettingChange.Recorder(unit, user);
            change.Change(Settings.ReceiptHindi, receiptHindi, "Choose whether receipts show Hindi names.");

            if (change.Refused is { } refused)
            {
                return Result.Failure<bool>(refused);
            }

            var before = pc.Read();

            if (before != here)
            {
                unit.History.Add(user, new HistoryEntry(
                    "EDIT", "pc_setting",
                    OldValues: new { printer = before.Printer, receiptLayout = before.Layout.ToString() },
                    NewValues: new { printer = here.Printer, receiptLayout = here.Layout.ToString() }));

                // The file is written before the history is kept, so a failure keeps neither.
                var saved = pc.Save(here);

                if (!saved.IsSuccess)
                {
                    return Result.Failure<bool>(saved.Error!);
                }
            }

            unit.Commit();
            return Result.Success(true);
        }));
    }
}
