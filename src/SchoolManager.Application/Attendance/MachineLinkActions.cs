using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Application.Attendance;

/// <summary>The words and limits of the direct link (TASK-078 part 2).</summary>
public static class MachineLinkRules
{
    public const string FileCode = "FILE_ONLY";
    public const string WrongType = "Choose how this machine is read.";
    public const string WrongNumber = "The machine number is a whole number from 1 to 65535.";
    public const string WrongMinutes = "Check every 1 to 60 minutes.";
    /// <summary>What is wrong with the settings of a link, or null. The screen asks it before anything is saved.</summary>
    public static string? Problem(MachineLinkSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return settings.AdapterCode is not (FileCode or GetFromMachineAction.LanCodeText) ? WrongType
            : settings.MachineNumber is < 1 or > 65535 ? WrongNumber
            : settings.CheckMinutes is < 1 or > 60 ? WrongMinutes
            : null;
    }

    public const string OnlyPrincipal = "Only the Principal can switch the direct link on or off.";
    public const string NeedsAddress = "Save the address and the port of the machine first.";
    public const string NotOnNetwork = "Choose the type Realtime T-52 on the network first.";
    public const string OffMachine = "Switch the machine on first.";
    public const string Busy = "A read of the machine is running now. Try again in a moment.";
    public const string NotProven = "Not yet proven with a full log.";
    public const string ConfirmPc = "Confirm that the time of this PC is right first.";
    public const string PcBeforeFirstValid = "The time of this PC is before the first date that is accepted. Fix the PC clock first.";

    /// <summary>The page warns when the machine is more than this many seconds away from the PC (DEC-129).</summary>
    public const int ClockWarnSeconds = 120;

    /// <summary>Fix Clock is a success only when the machine is within this many seconds of the PC after the set.</summary>
    public const int ClockOkSeconds = 5;

    /// <summary>After this many failed reads in a row the banner shows.</summary>
    public const int FailedReadsForBanner = 3;

    public static Permission ViewPermission => new(Area.StaffAttendance, Verb.View);
}

/// <summary>What the Machines tab may change about the link of one machine: how it is read, its number and the minutes.</summary>
public sealed record MachineLinkSettings(string AdapterCode, int MachineNumber, int CheckMinutes);

/// <summary>Saves how a machine is read. A machine that is not read over the network any more is switched off (TASK-078).</summary>
public sealed class SaveMachineLinkAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.MachinesAndShifts, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long machineId, MachineLinkSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var allowed = AttendanceRules.Allowed<bool>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var problem = MachineLinkRules.Problem(settings);

        if (problem is not null)
        {
            return AttendanceRules.Wrong<bool>(problem);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var machine = unit.Attendance.Machines().FirstOrDefault(one => one.Id == machineId);

            if (machine is null)
            {
                return AttendanceRules.Rule<bool>(AttendanceRules.NotFound);
            }

            var old = unit.Attendance.MachineLinks().First(one => one.MachineId == machineId);

            if (machine.AdapterCode == settings.AdapterCode && old.MachineNumber == settings.MachineNumber && old.CheckMinutes == settings.CheckMinutes)
            {
                return Result.Success(true);
            }

            unit.Attendance.ChangeMachineLink(machineId, settings.AdapterCode, settings.MachineNumber, settings.CheckMinutes, user.Id, clock.UtcNow);
            unit.History.Add(user, new HistoryEntry(
                "EDIT", "attendance_machine", machineId,
                OldValues: new { adapter = machine.AdapterCode, machineNumber = old.MachineNumber, checkMinutes = old.CheckMinutes },
                NewValues: new { adapter = settings.AdapterCode, machineNumber = settings.MachineNumber, checkMinutes = settings.CheckMinutes }));
            unit.Commit();
            return Result.Success(true);
        }));
    }
}

/// <summary>
/// The Principal switches the timer of one machine on or off. Nobody else can, the Admin included. A change of the address by anyone
/// switches it off (see the repository), and the Principal turns it on again (TASK-078).
/// </summary>
public sealed class SetMachineLinkAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => SaveMachineLinkAction.Permission;

    public async Task<Result> RunAsync(CurrentUser user, long machineId, bool on)
    {
        ArgumentNullException.ThrowIfNull(user);
        var allowed = AttendanceRules.Allowed<bool>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (user.Role != Role.Principal)
        {
            return AttendanceRules.Rule<bool>(MachineLinkRules.OnlyPrincipal);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var machine = unit.Attendance.Machines().FirstOrDefault(one => one.Id == machineId);

            if (machine is null)
            {
                return AttendanceRules.Rule<bool>(AttendanceRules.NotFound);
            }

            var link = unit.Attendance.MachineLinks().First(one => one.MachineId == machineId);

            if (on && !machine.IsActive)
            {
                return AttendanceRules.Rule<bool>(MachineLinkRules.OffMachine);
            }

            if (on && machine.AdapterCode != GetFromMachineAction.LanCodeText)
            {
                return AttendanceRules.Rule<bool>(MachineLinkRules.NotOnNetwork);
            }

            if (on && (machine.Details.IpAddress is null || machine.Details.Port is null))
            {
                return AttendanceRules.Rule<bool>(MachineLinkRules.NeedsAddress);
            }

            if (link.LinkOn != on)
            {
                unit.Attendance.SetMachineLinkOn(machineId, on, user.Id, clock.UtcNow);
                unit.History.Add(user, new HistoryEntry(
                    "EDIT", "attendance_machine", machineId,
                    OldValues: new { name = machine.Name, linkOn = link.LinkOn }, NewValues: new { name = machine.Name, linkOn = on }));
                unit.Commit();
            }

            return Result.Success(true);
        }));
    }
}

/// <summary>What "Test connection" found: the answer of the machine, the PC time, and the machine's own time when it gave it (TASK-082).</summary>
public sealed record MachineTest(bool Succeeded, string Message, DateTime PcTime, DateTime? MachineTime = null)
{
    /// <summary>Seconds the machine is ahead of the PC (negative: behind), or null if its time was not read.</summary>
    public int? SecondsOff => MachineTime is { } machine ? (int)Math.Round((machine - PcTime).TotalSeconds) : null;

    /// <summary>The machine is more than 2 minutes wrong. The page says so; it never fixes it by itself (DEC-129).</summary>
    public bool ClockIsWrong => SecondsOff is { } off && Math.Abs(off) > MachineLinkRules.ClockWarnSeconds;

    /// <summary>The time of this PC, the time of the machine and the difference, in plain words.</summary>
    public string ClockWords
    {
        get
        {
            var pc = $"The time of this PC is {Stamp(PcTime)}.";

            if (SecondsOff is not { } off || MachineTime is not { } machine)
            {
                return $"{pc} The time of the machine could not be read.";
            }

            var away = Math.Abs(off);
            var how = away <= MachineLinkRules.ClockOkSeconds ? "The machine is right." : $"The machine is {Size(away)} {(off > 0 ? "ahead of" : "behind")} this PC.";

            return $"{pc} The machine shows {Stamp(machine)}. {how}";
        }
    }

    /// <summary>The day and the time, so that a wrong date can be seen too (BUG-554).</summary>
    public static string Stamp(DateTime time) => time.ToString("dd MMM yyyy, HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A difference in plain words: seconds, minutes, hours, or days and hours for a machine that is far away.</summary>
    public static string Size(int seconds)
    {
        static string Unit(long count, string one) => count == 1 ? $"1 {one}" : $"{count} {one}s";

        return seconds < 60 ? Unit(seconds, "second")
            : seconds < 3600 ? (seconds % 60 == 0 ? Unit(seconds / 60, "minute") : $"{Unit(seconds / 60, "minute")} {Unit(seconds % 60, "second")}")
            : seconds < 86400 ? (seconds % 3600 / 60 == 0 ? Unit(seconds / 3600, "hour") : $"{Unit(seconds / 3600, "hour")} {Unit(seconds % 3600 / 60, "minute")}")
            : seconds % 86400 / 3600 == 0 ? Unit(seconds / 86400, "day") : $"{Unit(seconds / 86400, "day")} {Unit(seconds % 86400 / 3600, "hour")}";
    }
}

/// <summary>Opens the link to a machine and nothing more (UI-29 Test connection). It does not run while a read runs.</summary>
public sealed class TestMachineAction(IUnitOfWorkFactory data, IMachineLink link, MachineReadGate gate, IClock clock) : IAction
{
    public static Permission Permission => SaveMachineLinkAction.Permission;

    public async Task<Result<MachineTest>> RunAsync(CurrentUser user, long machineId, CancellationToken cancellationToken = default)
    {
        var allowed = AttendanceRules.Allowed<MachineTest>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var machine = await Task.Run(() => data.Run(unit => Result.Success(unit.Attendance.Machines().FirstOrDefault(one => one.Id == machineId))), cancellationToken);

        if (!machine.IsSuccess)
        {
            return Result.Failure<MachineTest>(machine.Error!);
        }

        if (machine.Value is not { } row)
        {
            return AttendanceRules.Rule<MachineTest>(AttendanceRules.NotFound);
        }

        if (row.AdapterCode != GetFromMachineAction.LanCodeText)
        {
            return AttendanceRules.Rule<MachineTest>(GetFromMachineAction.NotLan);
        }

        if (row.Details.IpAddress is null)
        {
            return AttendanceRules.Rule<MachineTest>(GetFromMachineAction.NoAddress);
        }

        if (!gate.TryEnter())
        {
            return AttendanceRules.Rule<MachineTest>(MachineLinkRules.Busy);
        }

        try
        {
            var test = await link.TestAsync(row, cancellationToken);
            return Result.Success(new MachineTest(test.Succeeded, test.Message, clock.UtcNow.ToLocalTime().DateTime, test.MachineTime));
        }
        finally
        {
            gate.Leave();
        }
    }
}

/// <summary>What Fix Clock did: the times it read back and the plain words for the person.</summary>
public sealed record ClockFixed(DateTime MachineTime, DateTime PcTime, int SecondsOff, string Message);

/// <summary>
/// Sets the clock of a machine right (TASK-082, DEC-129). The Principal and the Admin only, never on a timer, never while a read runs (the
/// one shared gate), and only after the person confirmed that the time of this PC is right: the app has no other time source. It refuses
/// a PC time before the first date that is accepted. Success only if the machine is within 5 seconds of the PC when it is read back.
/// Who pressed it, when, which machine and the result are written to the history, a refused attempt too, and never the address.
/// </summary>
public sealed class FixMachineClockAction(IUnitOfWorkFactory data, IMachineLink link, MachineReadGate gate, IClock clock) : IAction
{
    public const string Done = "The clock of the machine is right now.";

    public static Permission Permission => SaveMachineLinkAction.Permission;

    public async Task<Result<ClockFixed>> RunAsync(CurrentUser user, long machineId, bool pcTimeIsRight, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var allowed = AttendanceRules.Allowed<ClockFixed>(user, Permission);

        if (!allowed.IsSuccess)
        {
            // A role without the right is logged. Without a licence key nothing is written at all (TEST-213).
            if (RolePermissions.For(user.Role, Permission) == Grant.No)
            {
                await Log(user, machineId, "refused: not allowed", null, cancellationToken);
            }

            return allowed;
        }

        if (!pcTimeIsRight)
        {
            return AttendanceRules.Wrong<ClockFixed>(MachineLinkRules.ConfirmPc);
        }

        var loaded = await Task.Run(() => data.Run(unit => Result.Success((
            Machine: unit.Attendance.Machines().FirstOrDefault(one => one.Id == machineId), First: unit.Settings.Get(Settings.FirstValidDate)))), cancellationToken);

        if (!loaded.IsSuccess)
        {
            return Result.Failure<ClockFixed>(loaded.Error!);
        }

        if (loaded.Value.Machine is not { } row)
        {
            return AttendanceRules.Rule<ClockFixed>(AttendanceRules.NotFound);
        }

        if (row.AdapterCode != GetFromMachineAction.LanCodeText)
        {
            return AttendanceRules.Rule<ClockFixed>(GetFromMachineAction.NotLan);
        }

        if (row.Details.IpAddress is null)
        {
            return AttendanceRules.Rule<ClockFixed>(GetFromMachineAction.NoAddress);
        }

        if (DateOnly.FromDateTime(PcNow()) < loaded.Value.First)
        {
            return AttendanceRules.Rule<ClockFixed>(MachineLinkRules.PcBeforeFirstValid);
        }

        if (!gate.TryEnter())
        {
            return AttendanceRules.Rule<ClockFixed>(MachineLinkRules.Busy);
        }

        try
        {
            var fix = await link.FixClockAsync(row, PcNow, cancellationToken);

            if (!fix.Succeeded || fix.MachineTime is not { } machineTime || fix.PcTime is not { } pcTime)
            {
                await Log(user, machineId, "failed", null, cancellationToken);
                return AttendanceRules.Rule<ClockFixed>(fix.Message.Length > 0 ? fix.Message : "The clock of the machine could not be set.");
            }

            var off = (int)Math.Round((machineTime - pcTime).TotalSeconds);
            var good = Math.Abs(off) <= MachineLinkRules.ClockOkSeconds;
            await Log(user, machineId, good ? "done" : "failed", off, cancellationToken);

            return good
                ? Result.Success(new ClockFixed(machineTime, pcTime, off, Done))
                : AttendanceRules.Rule<ClockFixed>($"The clock was set, but the machine is still {MachineTest.Size(Math.Abs(off))} {(off > 0 ? "ahead of" : "behind")} this PC. Try again.");
        }
        finally
        {
            gate.Leave();
        }
    }

    private DateTime PcNow() => clock.UtcNow.ToLocalTime().DateTime;

    private async Task Log(CurrentUser user, long machineId, string result, int? seconds, CancellationToken cancellationToken) =>
        await Task.Run(() => data.Run(unit =>
        {
            var name = unit.Attendance.Machines().FirstOrDefault(one => one.Id == machineId)?.Name ?? string.Empty;
            unit.History.Add(user, new HistoryEntry(
                "FIX_CLOCK", "attendance_machine", machineId, NewValues: new { name, result, seconds }));
            unit.Commit();
            return Result.Success(true);
        }), cancellationToken);
}

/// <summary>The machines the banner on UI-27 and the Principal's Home speaks of: on a timer and silent for 3 reads in a row.</summary>
public sealed class ReadLinkAlertsAction(IUnitOfWorkFactory data) : IAction
{
    public static Permission Permission => MachineLinkRules.ViewPermission;

    public async Task<Result<IReadOnlyList<string>>> RunAsync(CurrentUser user)
    {
        var allowed = AttendanceRules.Allowed<IReadOnlyList<string>>(user, MachineLinkRules.ViewPermission);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => data.Run(unit =>
            {
                var machines = unit.Attendance.Machines();
                var links = unit.Attendance.MachineLinks().Where(link => link.LinkOn).ToList();
                var late = links.Where(link => link.FailedReads >= MachineLinkRules.FailedReadsForBanner).ToList();
                IReadOnlyList<string> lines =
                [
                    .. late.Select(link => Line(machines.First(one => one.Id == link.MachineId).Name, link, links.Count > 1)),
                    .. links.Where(link => link.LastWarning is not null).Select(link => Warning(machines.First(one => one.Id == link.MachineId).Name, link, links.Count > 1)),
                ];
                return Result.Success(lines);
            }));
    }

    private static string Line(string name, MachineLinkRow link, bool several)
    {
        var who = several ? $"The machine {name}" : "The machine";
        return link.LastReadOkAt is { } at
            ? $"{who} has not answered since {IndianFormat.Date(DateOnly.FromDateTime(at.ToLocalTime().DateTime))}, {at.ToLocalTime():HH:mm}"
            : $"{who} has not answered since it was switched on";
    }

    private static string Warning(string name, MachineLinkRow link, bool several) => several ? $"{name}: {link.LastWarning}" : link.LastWarning!;
}

/// <summary>An ID that has punched but is not matched yet, with the name of its machine, for the Review list.</summary>
public sealed record UnmatchedLine(long MachineId, string Machine, string MachineUserId, int Punches);

/// <summary>What the Review list on UI-27 shows: punches with a bad date, and IDs that are not matched yet (with the staff to match them to).</summary>
public sealed record PunchReview(
    IReadOnlyList<BadPunch> BadDates, bool MoreBadDates, IReadOnlyList<UnmatchedLine> Unmatched, IReadOnlyList<StaffRow> Staff);

public sealed class ReadPunchReviewAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public const int Shown = 200;

    public static Permission Permission => MachineLinkRules.ViewPermission;

    public async Task<Result<PunchReview>> RunAsync(CurrentUser user)
    {
        var allowed = AttendanceRules.Allowed<PunchReview>(user, MachineLinkRules.ViewPermission);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => data.Run(unit =>
            {
                var first = unit.Settings.Get(Settings.FirstValidDate);
                var latest = clock.UtcNow.ToLocalTime().DateTime + BadDates.Ahead;
                var bad = unit.Attendance.BadPunches(first, latest, Shown + 1);
                var machines = unit.Attendance.Machines().ToDictionary(one => one.Id, one => one.Name);
                return Result.Success(new PunchReview(
                    [.. bad.Take(Shown)], bad.Count > Shown,
                    [.. unit.Attendance.UnmatchedIds().Select(one => new UnmatchedLine(one.MachineId, machines.GetValueOrDefault(one.MachineId, string.Empty), one.MachineUserId, one.Punches))],
                    [.. unit.Staff.List().Where(staff => !staff.HasLeft)]));
            }));
    }
}

/// <summary>The machines that "Get from machine" read, one after the other. A machine is read when it is in use, over the network, and has an address.</summary>
public sealed record MachinesRead(IReadOnlyList<(string Machine, Result<MachineRead> Read)> Reads)
{
    /// <summary>What to tell the person: the machines that were read, and the ones that were not, each on its own line.</summary>
    public (string Done, string Problem) Words()
    {
        var done = new List<string>();
        var problems = new List<string>();

        foreach (var (machine, read) in Reads)
        {
            if (!read.IsSuccess)
            {
                problems.Add($"{machine}: {read.Error!.Message}");
                continue;
            }

            var value = read.Value;
            var line = value.Added == 0 ? $"{machine}: no new punches ({value.Held} on the machine)." : $"{machine}: {value.Added} new punches ({value.Held} on the machine).";

            if (value.BadDates > 0)
            {
                line += $" {value.BadDates} have a bad date: see Review.";
            }

            if (value.Smaller)
            {
                line += " The machine holds fewer punches than at the last read.";
            }

            done.Add(line);
        }

        return (string.Join(" ", done), string.Join(" ", problems));
    }
}

/// <summary>UI-27 "Get from machine": reads every machine that is read over the network and is in use (TASK-078 part 2). It saves through <see cref="GetFromMachineAction"/>.</summary>
public sealed class GetFromMachinesAction(IUnitOfWorkFactory data, GetFromMachineAction read) : IAction
{
    public const string NoneToRead = "No machine is read over the network. Set one up in Settings, on the Machines tab.";

    public static Permission Permission => GetFromMachineAction.Permission;

    public async Task<Result<MachinesRead>> RunAsync(CurrentUser user, CancellationToken cancellationToken = default)
    {
        var allowed = AttendanceRules.Allowed<MachinesRead>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var machines = await Task.Run(() => data.Run(unit => Result.Success(unit.Attendance.Machines()
            .Where(one => one.IsActive && one.AdapterCode == GetFromMachineAction.LanCodeText && one.Details.IpAddress is not null).ToList())), cancellationToken);

        if (!machines.IsSuccess)
        {
            return Result.Failure<MachinesRead>(machines.Error!);
        }

        if (machines.Value.Count == 0)
        {
            return AttendanceRules.Rule<MachinesRead>(NoneToRead);
        }

        var reads = new List<(string, Result<MachineRead>)>();

        foreach (var machine in machines.Value)
        {
            reads.Add((machine.Name, await read.RunAsync(user, machine.Id, cancellationToken)));
        }

        return Result.Success(new MachinesRead(reads));
    }
}

/// <summary>The link to the machines and the one gate, made once when the app starts. Null in Practice mode, which never reads a machine.</summary>
public sealed record MachineLinkServices(IMachineLink Link, MachineReadGate Gate);
