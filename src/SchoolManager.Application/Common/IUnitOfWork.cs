using SchoolManager.Application.Attendance;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.Common;

/// <summary>
/// One transaction. Everything done through it is saved together by <see cref="Commit"/>, or not at all.
/// </summary>
public interface IUnitOfWork : IDisposable
{
    IHistory History { get; }

    INumberSeries Numbers { get; }

    ISettings Settings { get; }
    IUsers Users { get; }

    IStaff Staff { get; }

    ISalaries Salaries { get; }

    IAttendanceSetup Attendance { get; }

    void Commit();
}

public interface IUnitOfWorkFactory
{
    /// <summary>
    /// Runs the work in one transaction. A problem with the data file comes back as a failed result
    /// with its plain message. Nothing is saved unless the work calls <see cref="IUnitOfWork.Commit"/>.
    /// </summary>
    Result<T> Run<T>(Func<IUnitOfWork, Result<T>> work);
}

/// <summary>One history row, before it is written.</summary>
/// <param name="OldValues">Names and values, as an object or a dictionary. Secrets are removed by name.</param>
/// <param name="NewValues">The same, after the change.</param>
public sealed record HistoryEntry(
    string Action,
    string Entity,
    long? EntityId = null,
    string? Reason = null,
    object? OldValues = null,
    object? NewValues = null);

public interface IHistory
{
    /// <summary>Adds a row, linked to the one before it. Returns its id.</summary>
    long Add(CurrentUser user, HistoryEntry entry);
}

/// <summary>A number taken from a series (SCHEMA.md section 4).</summary>
public readonly record struct IssuedNumber(long Number, int MinDigits);

public interface INumberSeries
{
    /// <summary>Takes the next number. It is given back if the transaction is not committed.</summary>
    /// <param name="series">RECEIPT, REFUND and so on.</param>
    /// <param name="scope">The financial year for series that restart in April, otherwise ALL.</param>
    IssuedNumber Next(string series, string scope);

    /// <summary>The next number is higher than this one. It never goes back.</summary>
    void StartAfter(string series, string scope, long number);
}
