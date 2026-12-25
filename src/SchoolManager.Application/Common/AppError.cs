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
public sealed record AppError(AppErrorKind Kind, string Message, int? Code = null);
