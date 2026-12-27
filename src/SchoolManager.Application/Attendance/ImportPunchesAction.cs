using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.Attendance;

/// <summary>An ID of a file that is not matched to a staff member yet, with the number of its punches in the file.</summary>
public sealed record UnknownId(string MachineUserId, int Punches);

/// <summary>What UI-28 shows before anything is saved.</summary>
/// <param name="New">Punches that are not saved yet.</param>
/// <param name="AlreadyThere">Punches that were imported before, in this file or another.</param>
/// <param name="Unknown">IDs that are not matched to anyone on this machine. Their punches are kept, and used once the ID is matched.</param>
/// <param name="Samples">Three days of the file as the chosen order reads them, so that a swapped day and month is seen.</param>
/// <param name="SameFileBefore">The exact same file was imported before. Importing it again adds nothing.</param>
public sealed record PunchCheck(
    int New, int AlreadyThere, IReadOnlyList<UnknownId> Unknown, IReadOnlyList<BadPunchRow> Bad, IReadOnlyList<string> Samples,
    IReadOnlyList<string> NotRead, bool SameFileBefore, DateOnly? First, DateOnly? Last);

/// <summary>What an import did.</summary>
/// <param name="DaysWorkedOut">Days that were worked out or changed from the new punches.</param>
public sealed record PunchesImported(int Added, int Skipped, int Unreadable, int DaysWorkedOut, IReadOnlyList<UnknownId> Unknown);

/// <summary>Rules of importing punches (TASK-059).</summary>
public static class PunchImportRules
{
    public const string NoMachineChosen = "Choose the machine.";
    public const string MachineOff = "This machine is switched off. Switch it on first, or choose another.";
    public const string NothingToRead = "No row of this file could be read. Check the columns and the order of day and month.";
    public const string Future = "The machine says this punch is after today. Check the date and time of the machine.";

    public static Permission Permission => new(Area.StaffAttendance, Verb.Create);
}

/// <summary>Checks a file against the machine's saved punches. Nothing is saved.</summary>
public sealed class ReadPunchCheckAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => PunchImportRules.Permission;

    public async Task<Result<PunchCheck>> RunAsync(CurrentUser user, long machineId, PunchTable table, ColumnMap map)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(map);
        var allowed = AttendanceRules.Allowed<PunchCheck>(user, PunchImportRules.Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var read = PunchFileReader.Punches(table, map);

        if (!read.IsSuccess)
        {
            return Result.Failure<PunchCheck>(read.Error!);
        }

        var (punches, bad) = Split(read.Value, clock);

        if (punches.Count == 0)
        {
            return AttendanceRules.Wrong<PunchCheck>(PunchImportRules.NothingToRead);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            if (unit.Attendance.Machines().All(machine => machine.Id != machineId))
            {
                return AttendanceRules.Wrong<PunchCheck>(PunchImportRules.NoMachineChosen);
            }

            var stored = unit.Attendance.StoredPunches(machineId, punches.Min(punch => punch.At), punches.Max(punch => punch.At));
            var fresh = punches.DistinctBy(punch => (punch.MachineUserId, punch.At)).Where(punch => !stored.Contains((punch.MachineUserId, punch.At))).ToList();
            var matched = unit.Attendance.MachineUsers().Where(one => one.MachineId == machineId).Select(one => one.MachineUserId).ToHashSet(StringComparer.Ordinal);
            var unknown = punches.Where(punch => !matched.Contains(punch.MachineUserId)).GroupBy(punch => punch.MachineUserId)
                .Select(group => new UnknownId(group.Key, group.Count())).OrderBy(one => one.MachineUserId, StringComparer.Ordinal).ToList();

            return Result.Success(new PunchCheck(
                fresh.Count, punches.Count - fresh.Count, unknown, bad, PunchFileReader.Samples(new ReadPunches(punches, bad)), table.NotRead,
                unit.Attendance.WasImported(table.Sha256), DateOnly.FromDateTime(punches.Min(punch => punch.At)), DateOnly.FromDateTime(punches.Max(punch => punch.At))));
        }));
    }

    internal static (List<FilePunch> Punches, List<BadPunchRow> Bad) Split(ReadPunches read, IClock clock)
    {
        var tomorrow = clock.Today.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var bad = read.Bad.ToList();
        bad.AddRange(read.Punches.Where(punch => punch.At >= tomorrow).Select(punch => new BadPunchRow(punch.Line, PunchImportRules.Future)));

        return ([.. read.Punches.Where(punch => punch.At < tomorrow)], [.. bad.OrderBy(row => row.Line)]);
    }
}

/// <summary>
/// Saves the punches of a file, as many times as needed: a punch that is saved already is skipped, so the same file twice adds
/// nothing the second time (DEC-06, REQ-50). Punches of an ID that is not matched are kept. The days of the matched staff are
/// worked out again. The column map is saved for the machine, so that the next file needs no matching.
/// </summary>
public sealed class ImportPunchesAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => PunchImportRules.Permission;

    public async Task<Result<PunchesImported>> RunAsync(CurrentUser user, long machineId, PunchTable table, ColumnMap map)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(map);
        var allowed = AttendanceRules.Allowed<PunchesImported>(user, PunchImportRules.Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var read = PunchFileReader.Punches(table, map);

        if (!read.IsSuccess)
        {
            return Result.Failure<PunchesImported>(read.Error!);
        }

        var (punches, bad) = ReadPunchCheckAction.Split(read.Value, clock);

        if (punches.Count == 0)
        {
            return AttendanceRules.Wrong<PunchesImported>(PunchImportRules.NothingToRead);
        }

        var all = punches.DistinctBy(punch => (punch.MachineUserId, punch.At)).ToList();

        return await Task.Run(() => data.Run(unit =>
        {
            var machine = unit.Attendance.Machines().FirstOrDefault(one => one.Id == machineId);

            if (machine is null)
            {
                return AttendanceRules.Wrong<PunchesImported>(PunchImportRules.NoMachineChosen);
            }

            if (!machine.IsActive)
            {
                return AttendanceRules.Rule<PunchesImported>(PunchImportRules.MachineOff);
            }

            var done = unit.Attendance.AddPunches(machineId, table.Name, table.Sha256, all, user.Id, clock.UtcNow);
            unit.Attendance.SaveColumnMap(machineId, map.ToJson(), user.Id, clock.UtcNow);

            var matched = unit.Attendance.MachineUsers().Where(one => one.MachineId == machineId).ToDictionary(one => one.MachineUserId, StringComparer.Ordinal);
            var days = 0;

            if (done.Added > 0 && all.Any(punch => matched.ContainsKey(punch.MachineUserId)))
            {
                var first = DateOnly.FromDateTime(all.Min(punch => punch.At));
                var last = DateOnly.FromDateTime(all.Max(punch => punch.At));
                var who = all.Where(punch => matched.ContainsKey(punch.MachineUserId)).Select(punch => matched[punch.MachineUserId].StaffId).ToHashSet();
                days = WorkOutDaysAction.Refresh(unit, user, clock, first, last, who).Saved;
            }

            unit.History.Add(user, new HistoryEntry(
                "ADD", "import_batch", done.BatchId,
                NewValues: new
                {
                    fileName = table.Name, machine = machine.Name, punchesAdded = done.Added, punchesSkipped = done.Skipped,
                }));
            unit.Commit();

            var unknown = all.Where(punch => !matched.ContainsKey(punch.MachineUserId)).GroupBy(punch => punch.MachineUserId)
                .Select(group => new UnknownId(group.Key, group.Count())).OrderBy(one => one.MachineUserId, StringComparer.Ordinal).ToList();

            return Result.Success(new PunchesImported(done.Added, done.Skipped, bad.Count, days, unknown));
        }));
    }
}

/// <summary>What UI-28 offers: the machines that are on, the column map each saved, and who the IDs can be matched to.</summary>
/// <param name="Staff">Empty unless the user may match IDs (the right to edit machines and shifts).</param>
public sealed record ImportChoices(
    IReadOnlyList<MachineRow> Machines, IReadOnlyDictionary<long, ColumnMap> Maps, IReadOnlyList<Payroll.StaffRow> Staff, bool MayMatch);

public sealed class ReadImportChoicesAction(IUnitOfWorkFactory data) : IAction
{
    public static Permission Permission => PunchImportRules.Permission;

    public async Task<Result<ImportChoices>> RunAsync(CurrentUser user)
    {
        var allowed = AttendanceRules.Allowed<ImportChoices>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var mayMatch = RolePermissions.For(user.Role, MatchMachineUserAction.Permission) == Grant.Yes;

        return await Task.Run(() => data.Run(unit =>
        {
            var machines = unit.Attendance.Machines().Where(machine => machine.IsActive).ToList();
            var maps = machines
                .Select(machine => (machine.Id, Map: ColumnMap.FromJson(unit.Attendance.ColumnMapJson(machine.Id))))
                .Where(pair => pair.Map is not null)
                .ToDictionary(pair => pair.Id, pair => pair.Map!);

            return Result.Success(new ImportChoices(machines, maps, mayMatch ? [.. unit.Staff.List().Where(person => !person.HasLeft)] : [], mayMatch));
        }));
    }
}
