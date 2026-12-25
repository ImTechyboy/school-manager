using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;

namespace SchoolManager.Desktop.Screens.UI14_CollectFee;

/// <summary>Where UI-14 reads, saves and prints.</summary>
/// <param name="School">The name on the receipt.</param>
public sealed record CollectFeeParts(
    IStudentQueries Queries,
    IReceiptStore Receipts,
    IClockStore ClockStore,
    IPcSettings Pc,
    IReceiptPaper Paper,
    PrincipalApproval Approval,
    IClock Clock,
    string School,
    Action<Exception> Log);

/// <summary>The student who pays.</summary>
/// <param name="Class">Empty if the student was never put in a class.</param>
public sealed record Payer(long Id, string Name, string AdmissionNo, string Class)
{
    public override string ToString() => $"{Name} ({AdmissionNo})" + (Class.Length > 0 ? $", {Class}" : string.Empty);
}
