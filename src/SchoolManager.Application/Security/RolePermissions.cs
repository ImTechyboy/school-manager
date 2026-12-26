using SchoolManager.Application.Common;
using SchoolManager.Domain.Licence;

namespace SchoolManager.Application.Security;

/// <summary>
/// The table of ARCHITECTURE.md section 8. Schools cannot change it. V view, C create, E edit,
/// X cancel, A approve, O export or print, R reopen. A word after a colon is the limit.
/// </summary>
public static class RolePermissions
{
    private const string NoAccess = "";

    private static readonly Role[] Columns =
        [Role.Principal, Role.Admin, Role.Accountant, Role.AdmissionClerk, Role.Receptionist, Role.Teacher];

    private static readonly Dictionary<(Role, Permission), Grant> Grants = Build();

    /// <summary>
    /// Bank, PAN, UAN and ESI numbers of staff. Section 8 has no row for them, so this is the one place that
    /// decides (open point for the Product Owner): those who may see salaries see them, and only the
    /// Principal changes them.
    /// </summary>
    public static bool SeesStaffBank(Role role) => role is Role.Principal or Role.Accountant;

    public static bool ChangesStaffBank(Role role) => role == Role.Principal;

    public static Grant For(Role role, Permission permission) => Grants.GetValueOrDefault((role, permission), Grant.No);

    public const string NeedsLicence = "This needs a valid licence key. You can still view, back up and export your data.";

    /// <summary>
    /// Gives how far the user may go, or the refusal to show. Without a valid licence key only what
    /// RULE-16 allows goes on, and this is the one place that decides it.
    /// </summary>
    /// <param name="use">What the licence sees the action as. Leave out to take it from the permission.</param>
    public static Result<Grant> Check(CurrentUser user, Permission permission, LicenceUse? use = null)
    {
        ArgumentNullException.ThrowIfNull(user);

        var grant = For(user.Role, permission);

        if (grant == Grant.No)
        {
            return Result.Failure<Grant>(new AppError(AppErrorKind.Permission, "You are not allowed to do this."));
        }

        return user.Licence is { IsValid: false } && !LicenceKey.Allows(false, use ?? UseOf(permission))
            ? Result.Failure<Grant>(new AppError(AppErrorKind.Permission, NeedsLicence))
            : Result.Success(grant);
    }

    private static LicenceUse UseOf(Permission permission) => permission switch
    {
        { Area: Area.RestoreAndRecoveryKey } => LicenceUse.RestoreBackup,
        { Area: Area.PrincipalPasswordReset } => LicenceUse.LogIn,
        { Area: Area.Backup } => LicenceUse.BackUp,
        { Verb: Verb.View } => LicenceUse.ViewSchoolData,
        { Verb: Verb.Export } => LicenceUse.Export,
        _ => LicenceUse.ChangeSchoolData,
    };

    public static Result<Grant> Check<TAction>(CurrentUser user)
        where TAction : IAction => Check(user, TAction.Permission);

    private static Dictionary<(Role, Permission), Grant> Build()
    {
        var grants = new Dictionary<(Role, Permission), Grant>();

        // Columns: Principal, Admin, Accountant, Admission Clerk, Receptionist, Teacher.
        void Row(Area area, params string[] cells)
        {
            for (var column = 0; column < Columns.Length; column++)
            {
                foreach (var token in cells[column].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = token.Split(':');
                    var verb = parts[0] switch
                    {
                        "V" => Verb.View,
                        "C" => Verb.Create,
                        "E" => Verb.Edit,
                        "X" => Verb.Cancel,
                        "A" => Verb.Approve,
                        "O" => Verb.Export,
                        "R" => Verb.Reopen,
                        _ => throw new InvalidOperationException($"Unknown permission '{token}'."),
                    };

                    grants.Add(
                        (Columns[column], new Permission(area, verb)),
                        parts.Length == 1 ? Grant.Yes : Enum.Parse<Grant>(parts[1]));
                }
            }
        }

        const string No = NoAccess;

        Row(Area.StudentDetails, "V C E O", "V C E O", "V O", "V C E O", "V", "V:OwnClasses");
        Row(Area.StudentDocuments, "V C E", "V C E", "V", "V C E", No, No);
        Row(Area.StudentLeaving, "C E", "C E", No, "C", No, No);
        Row(Area.FeesOwedAndReceipts, "V O", No, "V O", No, No, No);
        Row(Area.FeeCollection, "C", No, "C", No, No, No);
        Row(Area.ReceiptSplit, "A", No, No, No, No, No);
        Row(Area.ReceiptCancel, "X", No, "X:SameDay", No, No, No);
        Row(Area.ChequeStatus, "E", No, "E", No, No, No);
        Row(Area.ChequeBounceAfterCleared, "E", No, No, No, No, No);
        Row(Area.Refund, "C A", No, No, No, No, No);
        Row(Area.Discounts, "C A", No, "C:UpToLimit", No, No, No);
        Row(Area.FeeSetup, "V E", No, "V", No, No, No);
        Row(Area.DailyBook, "V C X O", No, "V C O X:SameDay", No, No, No);
        Row(Area.CashCount, "C R", No, "C", No, No, No);
        Row(Area.StudentAttendance, "V C E O", "V C E O", No, No, "V",
            "V:OwnClasses C:OwnClasses E:OwnClassesSevenDays");
        Row(Area.StaffAttendance, "V C E A", "V C E", "V C E", No, "V C E", No);
        Row(Area.MachinesAndShifts, "V E", "V E", No, No, No, No);
        Row(Area.ExamSetup, "V E", "V E", No, No, No, No);
        Row(Area.Marks, "V C E O", "V C E O", No, No, No, "V:OwnSubjects C:OwnSubjects E:OwnSubjects");
        Row(Area.FinalResults, "V A", "V", No, No, No, No);
        Row(Area.Certificates, "V C X O", "V C O", No, "V C O", No, No);
        Row(Area.TransferCertificateWithDues, "A", No, No, No, No, No);
        Row(Area.Transport, "V C E", "V C E", "V", No, "V", No);
        Row(Area.StaffDetails, "V C E", "V C E", "V", No, No, No);
        Row(Area.Salaries, "V C E A O", No, "V C E O", No, No, No);
        Row(Area.Users, "V C E",
            "V:ExceptPrincipalAndAdmin C:ExceptPrincipalAndAdmin E:ExceptPrincipalAndAdmin", No, No, No, No);
        Row(Area.Settings, "V E", "V:ItemsMarkedA E:ItemsMarkedA", No, No, No, No);
        Row(Area.Backup, "C O", "C O", No, No, No, No);
        Row(Area.RestoreAndRecoveryKey, "C", No, No, No, No, No);
        Row(Area.History, "V O", "V", No, No, No, No);
        Row(Area.PrincipalPasswordReset, "E", "E", No, No, No, No);

        return grants;
    }
}
