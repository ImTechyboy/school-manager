namespace SchoolManager.Application.Common;

/// <summary>Success, or the reason it could not be done.</summary>
public class Result
{
    protected Result(AppError? error) => Error = error;

    public AppError? Error { get; }

    public bool IsSuccess => Error is null;

    public static Result Success() => new(null);

    public static Result Failure(AppError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(error);
    }

    public static Result<T> Success<T>(T value) => new(value, null);

    public static Result<T> Failure<T>(AppError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(default, error);
    }
}

/// <summary>A value, or the reason there is none.</summary>
public sealed class Result<T> : Result
{
    private readonly T? _value;

    internal Result(T? value, AppError? error)
        : base(error) => _value = value;

    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("A failed result has no value.");
}
