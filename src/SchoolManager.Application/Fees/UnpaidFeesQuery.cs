using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Application.Fees;

/// <summary>A student who has not paid everything that is due up to today, with today's late fines (RULE-29).</summary>
/// <param name="ClassName">The latest class. Empty if the student was never put in one.</param>
/// <param name="ClassId">The class without its stream and section, for the filter.</param>
/// <param name="ClassOrder">Sorts Nursery before Class 1, and Class 2 before Class 10.</param>
/// <param name="Phone">The main contact's.</param>
/// <param name="DaysLate">Counted from the oldest due date. 0 if it is today.</param>
public sealed record UnpaidStudent(
    long Id, string AdmissionNo, string Name, string? NameHindi, string ClassName, long? ClassId, string? ClassLevel,
    int ClassOrder, bool HasLeft, string? Parent, string? Phone, DateOnly OldestDue, int DaysLate, Money Total)
{
    /// <summary>For the phone list, so that nobody writes as if the child still came to school (DEC-82).</summary>
    public DateOnly? LeftOn { get; init; }
}

/// <param name="School">For the top of the reminder slips.</param>
public sealed record UnpaidList(DateOnly Today, SchoolSnapshot School, bool Hindi, IReadOnlyList<UnpaidStudent> Rows);

/// <summary>The filters of UI-15. Null or zero means all.</summary>
/// <param name="DaysLate">At least so many days.</param>
/// <param name="Smallest">At least so much money.</param>
public sealed record UnpaidFilter(long? ClassId = null, int DaysLate = 0, Money Smallest = default)
{
    public bool Fits(UnpaidStudent student)
    {
        ArgumentNullException.ThrowIfNull(student);

        return (ClassId is null || student.ClassId == ClassId) && student.DaysLate >= DaysLate && student.Total >= Smallest;
    }
}

public interface IUnpaidFees
{
    /// <summary>Class by class, in the order of the Students list.</summary>
    Result<UnpaidList> ReadUnpaid();
}

/// <summary>UI-15. The filters are applied on the screen, so that a change shows at once.</summary>
public sealed class ReadUnpaidFeesAction(IUnpaidFees store) : IAction
{
    public static Permission Permission => new(Area.FeesOwedAndReceipts, Verb.View);

    public Task<Result<UnpaidList>> RunAsync(CurrentUser user) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, store.ReadUnpaid);
}

/// <summary>What the reminder slips and the phone list are made from.</summary>
/// <param name="Rows">The chosen students, in the order of the screen.</param>
public sealed record UnpaidChoice(UnpaidList List, IReadOnlyList<UnpaidStudent> Rows);

/// <summary>Slow, so none of these is called on the screen's thread. A printer problem is in the answer.</summary>
public interface IReminderPaper
{
    IReadOnlyList<string> Printers();

    TestPrint Print(UnpaidChoice students, string printer);

    Result SavePdf(UnpaidChoice students, string path);
}

public interface IPhoneListFile
{
    Result Save(UnpaidChoice students, string path);
}

/// <summary>Prints or saves the reminder slips, three on an A4 page (RULE-15).</summary>
public sealed class ReminderSlipsAction(IReminderPaper paper, IPcSettings pc) : IAction
{
    /// <summary>200 pages. More would keep the printer, and a slow PC, busy for too long.</summary>
    public const int MostSlips = 600;

    public const string NoStudents = "There is no student in the list.";
    public const string NoPrinter = "Choose a printer.";
    public const string TooMany = "At most 600 slips can be printed at a time. Choose a class first.";

    public static Permission Permission => new(Area.FeesOwedAndReceipts, Verb.Export);

    /// <summary>
    /// The printers of this PC, and the one to offer first: the receipt printer, unless it prints on 80mm paper.
    /// </summary>
    public Task<Result<(IReadOnlyList<string> All, string? First)>> PrintersAsync(CurrentUser user) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            var all = paper.Printers();
            var here = pc.Read();
            var known = here.Layout == ReceiptLayout.A4 ? all.FirstOrDefault(name => name == here.Printer) : null;

            return Result.Success((all, known ?? all.FirstOrDefault(name => name != here.Printer)));
        });

    public Task<Result<TestPrint>> PrintAsync(CurrentUser user, UnpaidChoice students, string? printer)
    {
        ArgumentNullException.ThrowIfNull(students);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
            Wrong(students) is { } wrong ? FeeSetupAccess.Wrong<TestPrint>(wrong)
            : string.IsNullOrWhiteSpace(printer) ? FeeSetupAccess.Wrong<TestPrint>(NoPrinter)
            : Result.Success(paper.Print(students, printer)));
    }

    public async Task<Result> SavePdfAsync(CurrentUser user, UnpaidChoice students, string path)
    {
        ArgumentNullException.ThrowIfNull(students);

        return await FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
            Wrong(students) is { } wrong ? FeeSetupAccess.Wrong<bool>(wrong) : FeeSetupAccess.Done(paper.SavePdf(students, path)));
    }

    private static string? Wrong(UnpaidChoice students) => students.Rows.Count switch
    {
        0 => NoStudents,
        > MostSlips => TooMany,
        _ => null,
    };
}

/// <summary>Saves names, phones and amounts as an Excel file, for WhatsApp or SMS tools (RULE-15).</summary>
public sealed class SavePhoneListAction(IPhoneListFile file) : IAction
{
    public static Permission Permission => new(Area.FeesOwedAndReceipts, Verb.Export);

    public async Task<Result> RunAsync(CurrentUser user, UnpaidChoice students, string path)
    {
        ArgumentNullException.ThrowIfNull(students);

        return await FeeSetupAccess.IfAllowedAsync(user, Permission, () => students.Rows.Count == 0
            ? FeeSetupAccess.Wrong<bool>(ReminderSlipsAction.NoStudents)
            : FeeSetupAccess.Done(file.Save(students, path)));
    }
}
