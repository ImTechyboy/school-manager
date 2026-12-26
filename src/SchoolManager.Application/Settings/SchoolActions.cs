using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Licence;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.SchoolSettings;

/// <summary>The school's details as UI-42 edits them (TBL-02).</summary>
public sealed record SchoolProfile(
    string Name,
    string? NameHindi,
    string Address,
    string? AddressHindi,
    string Phone,
    string? Email,
    string? Board,
    string? AffiliationNo,
    string? UdiseCode,
    string? RegistrationNo,
    string? Gstin);

/// <summary>A picture ready to be kept in TBL-07: already made small enough.</summary>
public sealed record LogoImage(string FileName, string MimeType, byte[] Content);

/// <summary>What Save does to the logo. A null <paramref name="New"/> takes it off.</summary>
public sealed record LogoChange(LogoImage? New);

public sealed record SchoolPage(SchoolProfile Profile, long Version, byte[]? Logo);

public interface ISchoolStore
{
    Result<SchoolPage> Read();

    /// <summary>The licence key, only for the name check. It is never shown or logged (RULE-16).</summary>
    Result<string?> ReadLicenceKey();

    /// <summary>Saves everything or nothing, with a history row. The version is the one the page read.</summary>
    Result Save(SchoolProfile profile, long version, LogoChange? logo, CurrentUser user);
}

public sealed class ReadSchoolAction(ISchoolStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.View);

    public async Task<Result<SchoolPage>> RunAsync(CurrentUser user)
    {
        var allowed = SettingsAccess.Check(user, Permission, SettingOwner.Principal);

        return allowed.IsSuccess
            ? await Task.Run(store.Read)
            : Result.Failure<SchoolPage>(allowed.Error!);
    }
}

public sealed class SaveSchoolAction(ISchoolStore store, string publicKey = LicenceKey.AppPublicKey) : IAction
{
    public const string NameWarning =
        "The licence key was made for the old school name. With the new name it will not work until you get a new key.";

    public const string LogoRefused = "This logo cannot be used. Choose a PNG or JPEG picture smaller than 2 MB.";

    private const int LargestLogo = 2 * 1024 * 1024;

    public static Permission Permission => new(Area.Settings, Verb.Edit);

    /// <param name="nameConfirmed">True once the user has read <see cref="NameWarning"/> and goes on.</param>
    public async Task<Result> RunAsync(
        CurrentUser user, SchoolProfile profile, long version, LogoChange? logo, bool nameConfirmed)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var allowed = SettingsAccess.Check(user, Permission, SettingOwner.Principal);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = new SchoolProfile(
            TextCleaner.Clean(profile.Name),
            Optional(profile.NameHindi),
            TextCleaner.Clean(profile.Address),
            Optional(profile.AddressHindi),
            TextCleaner.Clean(profile.Phone),
            Optional(profile.Email),
            Optional(profile.Board),
            Optional(profile.AffiliationNo),
            Optional(profile.UdiseCode),
            Optional(profile.RegistrationNo),
            Optional(profile.Gstin));

        if (clean.Name.Length == 0)
        {
            return Result.Failure(new AppError(AppErrorKind.Input, "Enter the school's name."));
        }

        if (logo?.New is { } picture && !IsAllowed(picture))
        {
            return Result.Failure(new AppError(AppErrorKind.Input, LogoRefused));
        }

        return await Task.Run(() => Save(user, clean, version, logo, nameConfirmed));
    }

    private Result Save(CurrentUser user, SchoolProfile profile, long version, LogoChange? logo, bool nameConfirmed)
    {
        if (!nameConfirmed)
        {
            var page = store.Read();

            if (!page.IsSuccess)
            {
                return Result.Failure(page.Error!);
            }

            var key = store.ReadLicenceKey();

            if (!key.IsSuccess)
            {
                return Result.Failure(key.Error!);
            }

            if (LicenceKey.NameChangeNeedsWarning(key.Value, page.Value.Profile.Name, profile.Name, publicKey))
            {
                return Result.Failure(new AppError(AppErrorKind.Rule, NameWarning));
            }
        }

        var saved = store.Save(profile, version, logo, user);
        // A new name may no longer match the key, so it is checked again at once (RULE-16).
        user.Licence?.Reset();

        return saved;
    }

    private static string? Optional(string? text) => TextCleaner.Clean(text) is { Length: > 0 } clean ? clean : null;

    // By the first bytes of the file, not by its name.
    private static bool IsAllowed(LogoImage picture) =>
        picture.Content.Length is > 0 and <= LargestLogo
        && (picture.MimeType switch
        {
            "image/png" => picture.Content.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]),
            "image/jpeg" => picture.Content.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]),
            _ => false,
        });
}
