using System.Security.Cryptography;
using System.Text;
using SchoolManager.Application.Common;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Security;

/// <summary>
/// The Password reset code (RULE-08). It resets a principal's password, works once, and is kept only
/// as a hash. It is not the Recovery Key, which unlocks the data.
/// </summary>
public sealed class RecoveryCodeService(IUnitOfWorkFactory data, IClock clock)
{
    public const string WrongCode = "This code is wrong or already used.";

    // No I, L, O or U, so a printed code is hard to misread.
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int Length = 16;

    /// <summary>A new code, as printed: 4 groups of 4.</summary>
    public static string NewCode() =>
        string.Join('-', RandomNumberGenerator.GetString(Alphabet, Length).Chunk(4).Select(group => new string(group)));

    /// <summary>What is kept for a printed code. Dashes, spaces and small letters make no difference.</summary>
    public static string HashOf(string code) => PasswordHasher.Hash(Read(code));

    /// <summary>Sets the principal's new password and returns the next code, to be printed.</summary>
    public Result<string> Reset(string username, string code, string newPassword)
    {
        if (newPassword is null || newPassword.Length < LoginService.MinPasswordLength)
        {
            return Refuse(LoginService.ShortPassword);
        }

        return data.Run(unit =>
        {
            var account = unit.Users.Find(TextCleaner.Clean(username));

            if (account is not { IsActive: true, Role: Role.Principal }
                || !PasswordHasher.Matches(Read(code), unit.Users.ResetCodeHash()))
            {
                return Refuse(WrongCode);
            }

            var next = NewCode();
            var now = clock.UtcNow;
            unit.Users.UseResetCode(HashOf(next), now);
            unit.Users.SetSecrets(account.Id, PasswordHasher.Hash(newPassword), account.PinHash,
                account.MustChangePassword && account.PinHash is null, account.Id, now);
            unit.Users.SetTries(account.Id, 0, 0, null);
            unit.History.Add(
                new CurrentUser(account.Id, account.DisplayName, account.Role),
                new HistoryEntry("PASSWORD_RESET", "app_user", account.Id));
            unit.Commit();
            return Result.Success(next);
        });
    }

    private static string Read(string? typed)
    {
        var read = new StringBuilder();

        foreach (var letter in typed ?? "")
        {
            if (!char.IsWhiteSpace(letter) && char.GetUnicodeCategory(letter) != System.Globalization.UnicodeCategory.DashPunctuation)
            {
                read.Append(char.ToUpperInvariant(letter) switch { 'O' => '0', 'I' or 'L' => '1', var other => other });
            }
        }

        return read.Length == 0 ? " " : read.ToString();
    }

    private static Result<string> Refuse(string message) =>
        Result.Failure<string>(new AppError(AppErrorKind.Input, message));
}
