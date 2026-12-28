using SchoolManager.Application.Common;
using SchoolManager.Application.IdCards;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>How the ID cards look, kept in three settings (DEC-125, TASK-088).</summary>
public sealed class IdCardLookStore(DbConnectionFactory connections, IClock clock) : IIdCardLookStore
{
    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<IdCardLook> Read() => _work.Run(work => Result.Success(Look((UnitOfWork)work)));

    public Result<bool> HindiNames() => _work.Run(work => Result.Success(((UnitOfWork)work).Settings.Get(Settings.ReceiptHindi)));

    public Result Save(IdCardLook look, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var before = Look(unit);

            if (look == before)
            {
                return Result.Success(true);
            }

            // One entry for each setting that changed: who changed it, and the old and new choice.
            var steps = new Func<Result>[]
            {
                () => Change(unit, Settings.IdCardsStyle, before.Style, look.Style, user),
                () => Change(unit, Settings.IdCardsColour, before.Colour, look.Colour, user),
                () => Change(unit, Settings.IdCardsUseHouses, before.UseHouses, look.UseHouses, user),
            };
            var saved = Result.Success();

            foreach (var step in steps)
            {
                saved = step();

                if (!saved.IsSuccess)
                {
                    break;
                }
            }

            if (!saved.IsSuccess)
            {
                return Result.Failure<bool>(saved.Error!);
            }

            work.Commit();
            return Result.Success(true);
        });
    }

    internal static IdCardLook Look(UnitOfWork unit) => new(
        unit.Settings.Get(Settings.IdCardsStyle), unit.Settings.Get(Settings.IdCardsColour), unit.Settings.Get(Settings.IdCardsUseHouses));

    private static Result Change<T>(UnitOfWork unit, Setting<T> setting, T before, T after, CurrentUser user)
    {
        if (EqualityComparer<T>.Default.Equals(before, after))
        {
            return Result.Success();
        }

        var saved = unit.Settings.Set(setting, after, user);

        if (saved.IsSuccess)
        {
            unit.History.Add(user, new HistoryEntry(
                "EDIT", "app_setting",
                OldValues: new { setting = setting.Key, value = setting.Write(before) },
                NewValues: new { setting = setting.Key, value = setting.Write(after) }));
        }

        return saved;
    }
}
