namespace SchoolManager.Application.Security;

public enum Role
{
    /// <summary>The app itself. It cannot log in.</summary>
    System,
    Principal,
    Admin,
    Accountant,
    AdmissionClerk,
    Receptionist,
    Teacher,
}

/// <summary>The rows of the table in ARCHITECTURE.md section 8.</summary>
public enum Area
{
    StudentDetails,
    StudentDocuments,
    StudentLeaving,
    FeesOwedAndReceipts,
    FeeCollection,
    ReceiptSplit,
    ReceiptCancel,
    ChequeStatus,
    ChequeBounceAfterCleared,
    Refund,
    Discounts,
    FeeSetup,
    DailyBook,
    CashCount,
    StudentAttendance,
    StaffAttendance,
    MachinesAndShifts,
    ExamSetup,
    Marks,
    FinalResults,
    Certificates,
    TransferCertificateWithDues,
    Transport,
    StaffDetails,
    Salaries,
    Users,
    Settings,
    Backup,
    RestoreAndRecoveryKey,
    History,
    PrincipalPasswordReset,
}

/// <summary>V, C, E, X, A, O and reopen in ARCHITECTURE.md section 8.</summary>
public enum Verb
{
    View,
    Create,
    Edit,
    Cancel,
    Approve,
    Export,
    Reopen,
}

public readonly record struct Permission(Area Area, Verb Verb);

/// <summary>How far a permission goes. The action enforces the limit.</summary>
public enum Grant
{
    No,
    Yes,
    OwnClasses,
    OwnClassesSevenDays,
    OwnSubjects,
    SameDay,
    UpToLimit,
    ItemsMarkedA,
    ExceptPrincipalAndAdmin,
}

/// <summary>Every action states the permission it needs, and checks it first.</summary>
public interface IAction
{
    static abstract Permission Permission { get; }
}
