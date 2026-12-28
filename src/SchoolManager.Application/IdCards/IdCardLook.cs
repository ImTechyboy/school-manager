using SchoolManager.Application.Certificates;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;

namespace SchoolManager.Application.IdCards;

/// <summary>How the school's ID cards look (DEC-125, TASK-088): the style, one of the 10 school colours, and whether houses colour the cards.</summary>
/// <param name="Colour">1 to 10. See <see cref="IdCardColours"/>.</param>
public sealed record IdCardLook(IdCardStyle Style = IdCardStyle.Band, int Colour = 1, bool UseHouses = false);

/// <summary>The names of the 10 school colours (the colours themselves are in the print theme) and of the three styles.</summary>
public static class IdCardColours
{
    public static readonly IReadOnlyList<string> Names =
    [
        "Navy and gold", "Maroon and gold", "Forest green and saffron", "Teal and coral", "Purple and amber",
        "Burnt orange and navy", "Royal blue and orange", "Crimson and navy", "Charcoal and gold", "Plum and saffron",
    ];

    public static string Name(int colour) => colour is >= 1 and <= 10 ? Names[colour - 1] : Names[0];

    public static string Name(IdCardStyle style) => style switch
    {
        IdCardStyle.Round => "Round photo",
        IdCardStyle.Stripe => "Side stripe",
        _ => "Band header",
    };
}

public interface IIdCardLookStore
{
    Result<IdCardLook> Read();

    /// <summary>Saves the look and writes who changed each setting, with the old and new choice. The caller checks the permission.</summary>
    Result Save(IdCardLook look, CurrentUser user);

    /// <summary>Whether Hindi names are printed on the cards (the setting of the receipts). The check before printing needs it.</summary>
    Result<bool> HindiNames() => Result.Success(false);
}

/// <summary>Draws one card as a picture, the same drawing as the print, for the preview of UI-35.</summary>
public interface IIdCardPreview
{
    /// <summary>The first card of the sheet as a PNG.</summary>
    byte[] Picture(IdCardSheet sheet, int dotsPerInch);
}

/// <summary>Says which students have a line that does not fit on their card in a look: the list "Check these before printing" (DEC-125).</summary>
public interface IIdCardFit
{
    /// <summary>The ids of the students who have a line that does not fit at 6 pt, or whose photo would be smaller than the least size.</summary>
    IReadOnlySet<long> DoNotFit(IReadOnlyList<IdCardStudent> students, IdCardLook look, bool hindi);
}

public static class IdCardLookRules
{
    /// <summary>Only the principal chooses the look (DEC-125).</summary>
    public static Permission Change => new(Area.Settings, Verb.Edit);

    public const string WrongColour = "Choose one of the 10 colours.";

    public static bool ColourIsRight(int colour) => colour is >= 1 and <= 10;
}

public sealed class ReadIdCardLookAction(IIdCardLookStore store) : IAction
{
    /// <summary>The look is shown to everybody who may open the ID cards: the preview needs it.</summary>
    public static Permission Permission => IdCardRules.View;

    public Task<Result<IdCardLook>> RunAsync(CurrentUser user) =>
        CertificateAccess.IfAllowedAsync(user, Permission, store.Read);
}

/// <summary>Saves the look. Only the principal may, and the action checks it, not only the screen.</summary>
public sealed class SaveIdCardLookAction(IIdCardLookStore store) : IAction
{
    public static Permission Permission => IdCardLookRules.Change;

    public Task<Result<bool>> RunAsync(CurrentUser user, IdCardLook look)
    {
        ArgumentNullException.ThrowIfNull(look);

        return ReadCertificateLookAllowed(user, () =>
        {
            if (!IdCardLookRules.ColourIsRight(look.Colour) || !Enum.IsDefined(look.Style))
            {
                return CertificateAccess.Wrong<bool>(IdCardLookRules.WrongColour);
            }

            var saved = store.Save(look, user);

            return saved.IsSuccess ? Result.Success(true) : Result.Failure<bool>(saved.Error!);
        });
    }

    private static async Task<Result<bool>> ReadCertificateLookAllowed(CurrentUser user, Func<Result<bool>> work)
    {
        var allowed = SettingsAccess.Check(user, Permission, SettingOwner.Principal);

        return allowed.IsSuccess ? await Task.Run(work) : Result.Failure<bool>(allowed.Error!);
    }
}

/// <summary>
/// The first chosen card as a picture, in the look that is saved now or in the look being tried on the screen. It saves
/// nothing and uses the same drawing as the print (DEC-125, BUG-448).
/// </summary>
public sealed class PreviewIdCardAction(IIdCardStore store, IIdCardPreview preview) : IAction
{
    public static Permission Permission => IdCardRules.View;

    public Task<Result<byte[]>> RunAsync(CurrentUser user, long studentId, IdCardLook? look = null) =>
        CertificateAccess.IfAllowedAsync(user, Permission, () =>
        {
            var sheet = store.Read([studentId], user);

            if (!sheet.IsSuccess)
            {
                return Result.Failure<byte[]>(sheet.Error!);
            }

            return Result.Success(preview.Picture(look is null ? sheet.Value : sheet.Value with { Look = look }, 150));
        });
}
