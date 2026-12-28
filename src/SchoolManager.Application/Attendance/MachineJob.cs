using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.Attendance;

/// <summary>
/// The timer job of the direct link (DEC-124, TASK-078 part 2). The app calls <see cref="TickAsync"/> about once a minute while it is
/// open. A machine is read when its link is on, it is in use, it is read over the network, it has an address and a port, and its
/// <c>check_minutes</c> have passed since the last try. Reads run one at a time (<see cref="MachineReadGate"/>), so a second one is
/// skipped. A machine's link is off until the Principal turns it on, and a change of its address turns it off again.
/// </summary>
public sealed class MachineJob(IUnitOfWorkFactory data, GetFromMachineAction read, IClock clock)
{
    private readonly Dictionary<long, DateTimeOffset> _tried = [];

    /// <summary>The machines to read now.</summary>
    public static IReadOnlyList<long> Due(
        IReadOnlyList<MachineRow> machines, IReadOnlyList<MachineLinkRow> links, IReadOnlyDictionary<long, DateTimeOffset> tried, DateTimeOffset now) =>
        [.. machines
            .Where(machine => machine.IsActive && machine.AdapterCode == GetFromMachineAction.LanCodeText
                && machine.Details.IpAddress is not null && machine.Details.Port is not null)
            .Join(links.Where(link => link.LinkOn), machine => machine.Id, link => link.MachineId, (machine, link) => (machine, link))
            .Where(pair => !tried.TryGetValue(pair.machine.Id, out var last) || now < last || now - last >= TimeSpan.FromMinutes(pair.link.CheckMinutes))
            .Select(pair => pair.machine.Id)];

    /// <summary>Reads the machines that are due, one after the other, as the signed-in user. Gives how many reads were tried.</summary>
    public async Task<int> TickAsync(CurrentUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);

        // Somebody who may not import punches does not run the job. The next person to sign in does.
        if (RolePermissions.For(user.Role, GetFromMachineAction.Permission) != Grant.Yes)
        {
            return 0;
        }

        var now = clock.UtcNow;
        var due = await Task.Run(
            () => data.Run(unit => Result.Success(Due(unit.Attendance.Machines(), unit.Attendance.MachineLinks(), _tried, now))), cancellationToken);

        if (!due.IsSuccess)
        {
            return 0;
        }

        var tries = 0;

        foreach (var id in due.Value)
        {
            _tried[id] = now;
            tries++;
            await read.RunAsync(user, id, cancellationToken);
        }

        return tries;
    }
}
