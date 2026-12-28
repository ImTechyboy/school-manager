using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.SchoolSettings;

/// <summary>The six colours of a house (DEC-125). A card prints the house name in words too.</summary>
public enum HouseColour
{
    Red,
    Green,
    Blue,
    Yellow,
    Orange,
    Purple,
}

/// <summary>One house of the school.</summary>
/// <param name="Students">How many students are in it. A house with students is never deleted, only made inactive.</param>
public sealed record House(long Id, string Name, HouseColour Colour, bool Active, int Students, long Version);

/// <summary>A house that a student can be given: the active ones, and the one the student already has.</summary>
public sealed record HouseChoice(long Id, string Name, HouseColour Colour, bool Active);

public interface IHouseStore
{
    /// <summary>All the houses, by name.</summary>
    Result<IReadOnlyList<House>> Read();

    /// <summary>The active houses by name, and the house with this id even if it is not active.</summary>
    Result<IReadOnlyList<HouseChoice>> Choices(long? alsoId);

    Result Add(string name, HouseColour colour, CurrentUser user);

    /// <summary>Renames and recolours. The students keep the house.</summary>
    Result Change(long id, long version, string name, HouseColour colour, CurrentUser user);

    /// <summary>A house is never deleted. Inactive houses are not offered to a student again.</summary>
    Result SetActive(long id, long version, bool active, CurrentUser user);
}

/// <summary>The rules for a house's name, so that the screen can say them before saving.</summary>
public static class HouseRules
{
    public const int LongestName = 30;
    public const string NoName = "Enter the house's name.";
    public const string LongName = "A house name can have 30 letters at most.";
    public const string WrongLetters = "Use English or Hindi letters. Other letters cannot be printed.";
    public const string NameTaken = "A house with this name is already there.";
    public const string NoColour = "Choose one of the six colours.";

    public static Result<string> Name(string? name)
    {
        var clean = TextCleaner.Clean(name);

        if (clean.Length == 0)
        {
            return Refuse(NoName);
        }

        if (clean.EnumerateRunes().Count() > LongestName)
        {
            return Refuse(LongName);
        }

        return NameLetters.CanPrint(clean) ? Result.Success(clean) : Refuse(WrongLetters);
    }

    internal static Result<string> Refuse(string message) => Result.Failure<string>(new AppError(AppErrorKind.Input, message));

    internal static Result Check(CurrentUser user, Permission permission) =>
        SettingsAccess.Check(user, permission, SettingOwner.PrincipalOrAdmin);
}

/// <summary>The houses for Settings, for the principal and an admin.</summary>
public sealed class ReadHousesAction(IHouseStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.View);

    public async Task<Result<IReadOnlyList<House>>> RunAsync(CurrentUser user)
    {
        var allowed = HouseRules.Check(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(store.Read)
            : Result.Failure<IReadOnlyList<House>>(allowed.Error!);
    }
}

public sealed class AddHouseAction(IHouseStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, string name, HouseColour colour)
    {
        var allowed = HouseRules.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = HouseRules.Name(name);

        if (!clean.IsSuccess)
        {
            return Result.Failure(clean.Error!);
        }

        return Enum.IsDefined(colour)
            ? await Task.Run(() => store.Add(clean.Value, colour, user))
            : Result.Failure(new AppError(AppErrorKind.Input, HouseRules.NoColour));
    }
}

/// <summary>Rename a house, change its colour, or both.</summary>
public sealed class ChangeHouseAction(IHouseStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long id, long version, string name, HouseColour colour)
    {
        var allowed = HouseRules.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = HouseRules.Name(name);

        if (!clean.IsSuccess)
        {
            return Result.Failure(clean.Error!);
        }

        return Enum.IsDefined(colour)
            ? await Task.Run(() => store.Change(id, version, clean.Value, colour, user))
            : Result.Failure(new AppError(AppErrorKind.Input, HouseRules.NoColour));
    }
}

/// <summary>Makes a house inactive, or active again. Its students keep it.</summary>
public sealed class SetHouseActiveAction(IHouseStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long id, long version, bool active)
    {
        var allowed = HouseRules.Check(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(() => store.SetActive(id, version, active, user))
            : allowed;
    }
}

/// <summary>The houses to pick from on a student's screen: whoever may see students.</summary>
public sealed class ReadHouseChoicesAction(IHouseStore store) : IAction
{
    public static Permission Permission => new(Area.StudentDetails, Verb.View);

    /// <param name="alsoId">The student's own house, which is shown even if it is no longer in use.</param>
    public async Task<Result<IReadOnlyList<HouseChoice>>> RunAsync(CurrentUser user, long? alsoId)
    {
        var allowed = RolePermissions.Check(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(() => store.Choices(alsoId))
            : Result.Failure<IReadOnlyList<HouseChoice>>(allowed.Error!);
    }
}
