using SchoolManager.Application.Security;

namespace SchoolManager.Application.Payroll;

/// <summary>What is typed about a staff member (TBL-66). Bank and tax numbers are separate, because few may see them.</summary>
public sealed record StaffDetails(
    string FullName,
    string? NameHindi,
    string Designation,
    string? Phone,
    string? Address,
    DateOnly? DateOfBirth,
    DateOnly? JoinedOn);

/// <summary>Bank, PAN, UAN and ESI. Only the roles of ARCHITECTURE.md section 8 who may see salaries get these.</summary>
public sealed record StaffBank(string? BankName, string? BankAccount, string? BankIfsc, string? Pan, string? Uan, string? EsiNo);

/// <summary>One staff member as saved. It holds no bank or tax number.</summary>
/// <param name="UserId">The login linked to this staff member, if any.</param>
/// <param name="Version">For "Someone else changed this" (SCHEMA.md section 2).</param>
public sealed record StaffRow(
    long Id,
    string StaffNo,
    StaffDetails Details,
    DateOnly? LeftOn,
    long Version,
    long? UserId,
    string? Username,
    Role? LoginRole,
    bool LoginActive)
{
    public string FullName => Details.FullName;

    public bool HasLeft => LeftOn is not null;
}

/// <summary>A staff member with the bank and tax numbers, which are null for a role that may not see them.</summary>
public sealed record StaffProfile(StaffRow Staff, StaffBank? Bank);

/// <summary>A user who can be linked to a staff member.</summary>
public sealed record LoginChoice(long UserId, string Username, string DisplayName, Role Role, long? StaffId);

/// <summary>The staff and their logins (TBL-66), inside one transaction.</summary>
public interface IStaff
{
    /// <summary>Everyone, those who left too, by name.</summary>
    IReadOnlyList<StaffRow> List();

    StaffRow? Get(long id);

    StaffBank Bank(long id);

    long Add(string staffNo, StaffDetails details, StaffBank bank, long by, DateTimeOffset at);

    /// <param name="bank">Null leaves the bank and tax numbers as they are.</param>
    void Change(long id, StaffDetails details, StaffBank? bank, long by, DateTimeOffset at);

    void SetLeft(long id, DateOnly leftOn, long by, DateTimeOffset at);

    /// <summary>Takes the leaving date away and starts a new stay from this day.</summary>
    void Rejoin(long id, DateOnly joinedOn, long by, DateTimeOffset at);

    /// <summary>Logins that can be linked, which is everyone but "System".</summary>
    IReadOnlyList<LoginChoice> Logins();
}
