using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Application.Attendance;

/// <summary>One punch as a machine's link gave it: the machine's clock to the second, the enroll number as text, and the flag as text.</summary>
public sealed record LanPunch(DateTime Time, string EnrollNumber, string Flags);

/// <summary>What one read of a machine's link gave. A failed read holds a plain message and no punches (TASK-077).</summary>
public sealed record LinkRead(bool Succeeded, IReadOnlyList<LanPunch> Punches, string Message);

/// <summary>
/// The link to one machine over the network. Application knows only this; the T-52 reader is joined to it in App.xaml.cs
/// (ARCHITECTURE.md section 3). It only reads.
/// </summary>
public interface IMachineLink
{
    Task<LinkRead> ReadAsync(MachineRow machine, CancellationToken cancellationToken);

    /// <summary>Opens the link and asks the machine nothing else: "Test connection" on UI-29.</summary>
    Task<LinkTest> TestAsync(MachineRow machine, CancellationToken cancellationToken);

    /// <summary>
    /// Sets the clock of the machine to the PC time that <paramref name="pcNow"/> gives (TASK-082), and starts the machine again also after an error.
    /// Only <see cref="FixMachineClockAction"/> calls it.
    /// </summary>
    Task<LinkClockFix> FixClockAsync(MachineRow machine, Func<DateTime> pcNow, CancellationToken cancellationToken);
}

/// <summary>What setting the clock of a machine did: its time read back, the PC time at that moment, and whether the machine takes punches again.</summary>
public sealed record LinkClockFix(bool Succeeded, DateTime? MachineTime, DateTime? PcTime, bool Resumed, string Message);

/// <summary>What a test of a machine's link said, in plain words.</summary>
public sealed record LinkTest(bool Succeeded, string Message, DateTime? MachineTime = null);

/// <summary>
/// One read at a time for the whole app: a second read, from the timer or from a button, is skipped while one runs (TASK-078).
/// One instance is made at start-up and given to every <see cref="GetFromMachineAction"/>.
/// </summary>
public sealed class MachineReadGate
{
    private readonly SemaphoreSlim _one = new(1, 1);

    public bool TryEnter() => _one.Wait(0);

    public void Leave() => _one.Release();
}

/// <summary>What a read of a machine did.</summary>
/// <param name="Held">How many punches the machine holds. Every read gives all of them.</param>
/// <param name="Added">Punches that were new. The rest were saved already and are skipped.</param>
/// <param name="Smaller">The machine holds fewer punches than at the last good read: somebody cleared it, or it was reset.</param>
public sealed record MachineRead(
    int Held, int Added, int Skipped, int DaysWorkedOut, int BadDates, bool Smaller, IReadOnlyList<UnknownId> Unknown);

/// <summary>
/// Reads the punches of a machine over the network and saves them with the same code as a file import (TASK-059, TASK-078): one batch
/// for each read that adds something, source LAN, and a punch that is saved already is skipped by the unique key. Every punch is saved
/// as it came, bad dates and IDs that are not matched too. A repeat of the same ID and second inside one read keeps both flags.
/// The days that are not final are worked out again for the last 2 days and for everybody with a new punch.
/// </summary>
public sealed class GetFromMachineAction(IUnitOfWorkFactory data, IMachineLink link, MachineReadGate gate, IClock clock) : IAction
{
    public const string NotFound = "This machine was not found.";
    public const string NoAddress = "This machine has no address yet.";
    public const string NotLan = "This machine is read from a file, not over the network.";
    public const string Running = "A read of the machine is running already.";

    public const string LanCodeText = "REALTIME_T52_LAN";

    public static string LanCode => LanCodeText;

    public static Permission Permission => PunchImportRules.Permission;

    public async Task<Result<MachineRead>> RunAsync(CurrentUser user, long machineId, CancellationToken cancellationToken = default)
    {
        var allowed = AttendanceRules.Allowed<MachineRead>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var machine = await Task.Run(() => data.Run(unit => Result.Success(unit.Attendance.Machines().FirstOrDefault(one => one.Id == machineId))), cancellationToken);

        if (!machine.IsSuccess)
        {
            return Result.Failure<MachineRead>(machine.Error!);
        }

        if (machine.Value is not { } row)
        {
            return AttendanceRules.Rule<MachineRead>(NotFound);
        }

        if (!row.IsActive)
        {
            return AttendanceRules.Rule<MachineRead>(PunchImportRules.MachineOff);
        }

        if (row.AdapterCode != LanCode)
        {
            return AttendanceRules.Rule<MachineRead>(NotLan);
        }

        if (row.Details.IpAddress is null)
        {
            return AttendanceRules.Rule<MachineRead>(NoAddress);
        }

        if (!gate.TryEnter())
        {
            return AttendanceRules.Rule<MachineRead>(Running);
        }

        try
        {
            var read = await link.ReadAsync(row, cancellationToken);

            if (!read.Succeeded)
            {
                await Task.Run(() => data.Run(unit =>
                {
                    unit.Attendance.NoteMachineRead(machineId, false, read.Message, null, clock.UtcNow);
                    unit.Commit();
                    return Result.Success(true);
                }), CancellationToken.None);

                return AttendanceRules.Rule<MachineRead>(read.Message);
            }

            return await Task.Run(() => Store(user, row, read.Punches), CancellationToken.None);
        }
        finally
        {
            gate.Leave();
        }
    }

    private Result<MachineRead> Store(CurrentUser user, MachineRow machine, IReadOnlyList<LanPunch> held) => data.Run(unit =>
    {
        // The same ID and second twice in one read keeps both flags, sorted and without a repeat (TASK-078).
        var all = held
            .GroupBy(punch => (punch.EnrollNumber, At: Second(punch.Time)))
            .Select(group => new FilePunch(
                group.Key.EnrollNumber, group.Key.At, null, 0,
                string.Join(',', group.Select(punch => punch.Flags).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))))
            .OrderBy(punch => punch.At).ThenBy(punch => punch.MachineUserId, StringComparer.Ordinal)
            .ToList();

        var by = machine.SavedBy ?? user.Id;
        var smaller = false;
        PunchesAdded done = new(0, 0, 0);
        var days = 0;
        List<FilePunch> fresh = [];

        if (all.Count > 0)
        {
            var stored = unit.Attendance.StoredPunches(machine.Id, all.Min(punch => punch.At), all.Max(punch => punch.At));
            fresh = all.Where(punch => !stored.Contains((punch.MachineUserId, punch.At))).ToList();

            // A read that adds nothing makes no batch.
            done = fresh.Count == 0
                ? new PunchesAdded(0, 0, all.Count)
                : unit.Attendance.AddPunches(machine.Id, "Network read", Fingerprint(fresh), fresh, by, clock.UtcNow, "LAN");
            done = done with { Skipped = all.Count - done.Added };
        }

        var matched = unit.Attendance.MachineUsers().Where(one => one.MachineId == machine.Id).ToDictionary(one => one.MachineUserId, StringComparer.Ordinal);
        var today = clock.Today;

        // BUG-492 and BUG-494: everyone is worked out for the last 2 days, and for everyone from the first to the last day of the
        // punches added now (not bad dates), so that staff who did not punch are Absent like after a file import.
        var firstValid = unit.Settings.Get(Settings.FirstValidDate);
        var now = clock.UtcNow.ToLocalTime().DateTime;
        days += WorkOutDaysAction.Refresh(unit, user, clock, today.AddDays(-2), today).Saved;

        if (done.Added > 0 && matched.Count > 0)
        {
            var good = fresh.Where(punch => !BadDates.IsBad(punch.At, firstValid, now)).ToList();

            if (good.Count > 0)
            {
                days += WorkOutDaysAction.Refresh(
                    unit, user, clock, DateOnly.FromDateTime(good.Min(punch => punch.At)), DateOnly.FromDateTime(good.Max(punch => punch.At))).Saved;
            }
        }

        var bad = all.Count(punch => BadDates.IsBad(punch.At, firstValid, now));
        var before = unit.Attendance.Machines().First(one => one.Id == machine.Id);
        smaller = LastCount(unit, machine.Id) is { } last && held.Count < last;
        unit.Attendance.NoteMachineRead(
            machine.Id, true, null, held.Count, clock.UtcNow,
            smaller ? $"On {IndianFormat.Date(DateOnly.FromDateTime(clock.UtcNow.ToLocalTime().DateTime))} the machine held fewer punches than at the read before ({LastCount(unit, machine.Id)} before, {held.Count} now). Was it cleared? It stays here until the link is switched on again." : null);

        if (done.Added > 0)
        {
            unit.History.Add(user, new HistoryEntry(
                "ADD", "import_batch", done.BatchId,
                NewValues: new { fileName = "Network read", machine = before.Name, punchesAdded = done.Added, punchesSkipped = done.Skipped }));
        }

        unit.Commit();

        var unknown = all.Where(punch => !matched.ContainsKey(punch.MachineUserId)).GroupBy(punch => punch.MachineUserId)
            .Select(group => new UnknownId(group.Key, group.Count())).OrderBy(one => one.MachineUserId, StringComparer.Ordinal).ToList();

        return Result.Success(new MachineRead(all.Count, done.Added, done.Skipped, days, bad, smaller, unknown));
    });

    private static int? LastCount(IUnitOfWork unit, long machineId) => unit.Attendance.LastRecordCount(machineId);

    private static DateTime Second(DateTime time) => new(time.Year, time.Month, time.Day, time.Hour, time.Minute, time.Second);

    // A made-up name for the batch: the punches of this read, so that the table keeps a fixed-size fingerprint like a file's.
    private static string Fingerprint(IReadOnlyList<FilePunch> punches)
    {
        var text = new StringBuilder();

        foreach (var punch in punches)
        {
            text.Append(punch.MachineUserId).Append('|').Append(punch.At.ToString("s", CultureInfo.InvariantCulture)).Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
    }
}
