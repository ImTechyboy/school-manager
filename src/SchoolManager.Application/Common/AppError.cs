namespace SchoolManager.Application.Common;

/// <summary>The kinds of problem in ARCHITECTURE.md section 4, which decide what is logged.</summary>
public enum AppErrorKind
{
    Input,
    Rule,
    Permission,
    Outside,
}

/// <summary>Something that was expected to be possible went wrong. The message is for the user.</summary>
/// <param name="Code">The SQLite error number, for the log. It is never shown.</param>
/// <param name="MustClose">
/// True if the app must show the message and close, saving nothing more (DEC-37).
/// </param>
public sealed record AppError(AppErrorKind Kind, string Message, int? Code = null, bool MustClose = false);
