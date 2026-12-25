using SchoolManager.Application.Common;

namespace SchoolManager.Application.Backup;

/// <summary>
/// Runs the daily backup in the background, one at a time (DEC-39). The app asks after the start,
/// every few minutes and before closing.
/// </summary>
public sealed class BackupRunner(BackupSchedule schedule, IDailyData data, IClock clock) : IDisposable
{
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>Makes the backup if one is due. The value is null if none was due.</summary>
    /// <param name="starting">
    /// Called first if there is a backup to make, so the screen can say so. Also called at once if
    /// one is already running, before waiting for it.
    /// </param>
    public async Task<Result<BackupInfo?>> BackUpIfDueAsync(BackupMoment moment, Action? starting = null)
    {
        // Takes the turn if it is free.
        if (!_one.Wait(0))
        {
            starting?.Invoke();
            starting = null;
            await _one.WaitAsync();
        }

        try
        {
            if (starting is not null && await Task.Run(() => schedule.IsDueNow(moment)))
            {
                starting();
            }

            return await Task.Run(() => schedule.RunIfDue(moment));
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>What the main window shows about backups. Null if the data could not be read.</summary>
    public Task<BackupStatus?> StatusAsync() => Task.Run(() => data.Read() is { IsSuccess: true } read
        ? BackupSchedule.Status(read.Value, clock.UtcNow)
        : null);

    public void Dispose() => _one.Dispose();
}
