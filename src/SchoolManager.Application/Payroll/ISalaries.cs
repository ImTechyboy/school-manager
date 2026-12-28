namespace SchoolManager.Application.Payroll;

/// <summary>Earning adds to the pay, deduction takes from it.</summary>
public enum SalaryKind
{
    Earning,
    Deduction,
}

/// <summary>A part of a salary such as Basic, HRA or PF (TBL-67).</summary>
/// <param name="PercentOfBasic">True when the part is a share of Basic, false when it is a fixed amount.</param>
/// <param name="ReducesWithAbsence">True when the part is cut for days not worked (RULE-39).</param>
/// <param name="IsBasic">The one part the shares are taken from. There is only one.</param>
/// <param name="Version">For "Someone else changed this" (SCHEMA.md section 2).</param>
public sealed record SalaryPart(
    long Id, string Name, SalaryKind Kind, bool PercentOfBasic, bool ReducesWithAbsence, bool IsBasic, bool Active, long Version);

/// <summary>What is typed for a part.</summary>
public sealed record SalaryPartInput(string Name, SalaryKind Kind, bool PercentOfBasic, bool ReducesWithAbsence, bool IsBasic = false);

/// <summary>The amount or the share of one part in a salary (TBL-69). Exactly one of the two is set.</summary>
/// <param name="AmountPaise">For a fixed part.</param>
/// <param name="PercentBp">For a part that is a share of Basic, in hundredths of a percent (1250 is 12.5%).</param>
public sealed record SalaryLine(long PartId, long? AmountPaise, int? PercentBp);

/// <summary>A staff member's salary from a date (TBL-68).</summary>
public sealed record StaffSalary(long Id, long StaffId, DateOnly From, IReadOnlyList<SalaryLine> Lines, long Version);

/// <summary>The salary parts and the salaries of staff (TBL-67 to TBL-69), inside one transaction.</summary>
public interface ISalaries
{
    /// <summary>All the parts, in the order they are shown, those not in use too.</summary>
    IReadOnlyList<SalaryPart> Parts();

    SalaryPart? Part(long id);

    long AddPart(SalaryPartInput part, long by, DateTimeOffset at);

    void ChangePart(long id, SalaryPartInput part, long by, DateTimeOffset at);

    void SetPartActive(long id, bool active, long by, DateTimeOffset at);

    /// <summary>True if a saved salary has a line for this part.</summary>
    bool PartUsed(long id);

    /// <summary>The salaries of one staff member, the latest start first.</summary>
    IReadOnlyList<StaffSalary> SalariesOf(long staffId);

    /// <summary>Adds the salary from this day, or replaces the lines of the one that already starts on this day. Gives back its id.</summary>
    long Save(long staffId, DateOnly from, IReadOnlyList<SalaryLine> lines, long by, DateTimeOffset at);

    /// <summary>The id of the salary of this staff member that starts on this day, if there is one.</summary>
    long? SalaryOn(long staffId, DateOnly from);
}
