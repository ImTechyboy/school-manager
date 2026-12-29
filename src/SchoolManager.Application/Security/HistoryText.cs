using System.Globalization;
using System.Text.Json;
using SchoolManager.Application.Common;
using SchoolManager.Application.IdCards;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Application.Security;

/// <summary>Turns the rows of the history into plain words (UI-44). Every kind of row the app writes is named here.</summary>
public static class HistoryText
{
    /// <summary>A kind of change that has no words yet. A test makes sure that nothing the app saves shows this.</summary>
    public const string Unknown = "Changed";

    // Numbers of other records that tell the reader nothing. "About" and the names beside them say it.
    private static readonly HashSet<string> LeftOut = new(StringComparer.OrdinalIgnoreCase)
    {
        "enrolmentId", "chargeId", "chargeIds", "familyId", "attachmentId", "receiptId", "sha256", "lastReceiptId",
        "lastBackupId",
    };

    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["academicStartMonth"] = "School year starts in",
        ["activity"] = "Activity",
        ["added"] = "Students added",
        ["doubleTapMinutes"] = "Double-tap minutes",
        ["graceMinutes"] = "Grace minutes",
        ["halfDayBelowMinutes"] = "Half-day limit in minutes",
        ["ipAddress"] = "IP address",
        ["adapter"] = "How the machine is read",
        ["machineNumber"] = "Machine number",
        ["checkMinutes"] = "Check every (minutes)",
        ["linkOn"] = "Direct link on",
        ["machine"] = "Machine",
        ["machineId"] = "Machine",
        ["inUse"] = "In use",
        ["startsAt"] = "Starts",
        ["endsAt"] = "Ends",
        ["staff"] = "Staff member",
        ["calculation"] = "How it is worked out",
        ["reducesWithAbsence"] = "Reduces with absence",
        ["earningsPaise"] = "Earnings",
        ["parts"] = "Amounts",
        ["deductionsPaise"] = "Deductions",
        ["monthlyRecoveryPaise"] = "Taken back each month",
        ["day"] = "Day",
        ["days"] = "Days worked out",
        ["marked"] = "Staff marked present",
        ["punchesAdded"] = "Punches added",
        ["punchesSkipped"] = "Punches already there",
        ["finalised"] = "Staff days made final",
        ["machineUserId"] = "Machine User ID",
        ["paid"] = "Paid leave",
        ["port"] = "Port",
        ["shift"] = "Shift",
        ["weeklyOffDays"] = "Days off (1 is Monday)",
        ["address"] = "Address",
        ["bankChanged"] = "Bank and tax numbers changed",
        ["addressHindi"] = "Address in Hindi",
        ["admissionDate"] = "Admission date",
        ["admissionNo"] = "Admission number",
        ["affiliationNo"] = "Affiliation number",
        ["amountPaise"] = "Amount",
        ["appliesTo"] = "For",
        ["approvalReason"] = "Why it was approved",
        ["approvedBy"] = "Approved by",
        ["asOf"] = "Fine counted up to",
        ["automaticSplit"] = "Automatic split",
        ["backOn"] = "Back on",
        ["bloodGroup"] = "Blood group",
        ["bounceChargePaise"] = "Charge for the bounced cheque",
        ["board"] = "Board",
        ["category"] = "Category",
        ["changedSplit"] = "Changed split",
        ["chequeStatus"] = "Cheque",
        ["childPosition"] = "Child number",
        ["classId"] = "Class",
        ["classSectionId"] = "Class and section",
        ["certificateNo"] = "Certificate number",
        ["class"] = "Class",
        ["className"] = "Class",
        ["cards"] = "Number of cards",
        ["pages"] = "Page type",
        ["exam"] = "Exam",
        ["grades"] = "Grades",
        ["share"] = "Share",
        ["subjects"] = "Subjects",
        ["sections"] = "Sections made",
        ["teachers"] = "Teachers copied",
        ["rules"] = "Sibling discount rules copied",
        ["promoted"] = "Moved to the next class",
        ["placed"] = "Placed in a stream",
        ["repeated"] = "Staying in the same class",
        ["passedOut"] = "Passed out",
        ["busStopsKept"] = "Bus stops kept",
        ["absent"] = "Absent",
        ["changes"] = "Marks changed",
        ["classTeacher"] = "Class teacher",
        ["halfDay"] = "Half day",
        ["late"] = "Late",
        ["leave"] = "Leave",
        ["present"] = "Present",
        ["countedPaise"] = "Counted cash",
        ["date"] = "Date",
        ["dateApprovedBy"] = "Date approved by",
        ["dateOfBirth"] = "Date of birth",
        ["designation"] = "Job",
        ["duesPaise"] = "Fees owed",
        ["dateReason"] = "Reason for the date",
        ["dueDate"] = "Due date",
        ["dueDay"] = "Due day of the month",
        ["email"] = "Email",
        ["end"] = "Last day",
        ["ended"] = "Ended",
        ["expectedPaise"] = "Expected cash",
        ["fees"] = "Number of fees",
        ["feeTypeId"] = "Fee",
        ["fileName"] = "File",
        ["firstDue"] = "First due date",
        ["frequency"] = "How often",
        ["from"] = "From",
        ["fromDate"] = "From",
        ["gender"] = "Gender",
        ["givenPaise"] = "Taken off",
        ["gstin"] = "GSTIN",
        ["gstRateBp"] = "GST",
        ["hidden"] = "Hidden",
        ["joinedOn"] = "Joined the class",
        ["joinedSchool"] = "Joined the school",
        ["kind"] = "Kind",
        ["label"] = "Name",
        ["lastDue"] = "Last due date",
        ["lastRecordAt"] = "Last record before",
        ["leftOn"] = "Left on",
        ["login"] = "Login",
        ["loginSwitchedOff"] = "Login switched off",
        ["lines"] = "Paid back for",
        ["logoId"] = "Logo",
        ["mainContact"] = "Main contact",
        ["mode"] = "Paid by",
        ["name"] = "Name",
        ["colour"] = "Colour",
        ["house"] = "House",
        ["idCardAddress"] = "ID card address",
        ["idCardAddressCheck"] = "ID card address to be checked",
        ["idCardAddressByHand"] = "ID card address typed by hand",
        ["nameHindi"] = "Name in Hindi",
        ["newAdmission"] = "New admission this year",
        ["occupation"] = "Occupation",
        ["openingPaise"] = "Opening cash",
        ["optional"] = "Optional",
        ["optionalSubjects"] = "Optional subjects",
        ["owesAfterPaise"] = "Owed after",
        ["owesBeforePaise"] = "Owed before",
        ["paidBackBy"] = "Paid back by",
        ["percentBp"] = "Percentage",
        ["phone"] = "Phone",
        ["photoId"] = "Photo",
        ["previousSchool"] = "Previous school",
        ["printer"] = "Printer",
        ["priority"] = "Place in the order",
        ["reason"] = "Reason",
        ["note"] = "Note",
        ["receiptDate"] = "Receipt date",
        ["receiptLayout"] = "Receipt paper",
        ["receiptNo"] = "Receipt number",
        ["registrationNo"] = "Registration number",
        ["seats"] = "Seats",
        ["feePaise"] = "Monthly fee",
        ["driverName"] = "Driver",
        ["driverPhone"] = "Driver's phone",
        ["order"] = "Place on the route",
        ["pickup"] = "Pick-up time",
        ["drop"] = "Drop time",
        ["vehicle"] = "Vehicle",
        ["stop"] = "Bus stop",
        ["relation"] = "Relation",
        ["role"] = "Role",
        ["rollNo"] = "Roll number",
        ["rows"] = "Rows in the file",
        ["siblingDiscount"] = "Sibling discount",
        ["siblings"] = "Brothers and sisters",
        ["skipped"] = "Skipped",
        ["source"] = "What it is for",
        ["splitChangedBy"] = "Split changed by",
        ["splitPercent"] = "Share of a payment",
        ["splitReason"] = "Reason for the split",
        ["srnApaarId"] = "SRN or APAAR ID",
        ["staffId"] = "Staff member number",
        ["staffNo"] = "Staff number",
        ["staffName"] = "Staff member",
        ["start"] = "First day",
        ["status"] = "Status",
        ["step"] = "Step",
        ["section"] = "Section",
        ["subject"] = "Subject",
        ["student"] = "Student",
        ["marks"] = "Marks",
        ["grace"] = "Grace marks",
        ["grade"] = "Grade",
        ["remark"] = "Remark",
        ["percent"] = "Overall percentage",
        ["result"] = "Result",
        ["seconds"] = "Seconds off after the fix",
        ["suggestion"] = "Suggestion",
        ["decision"] = "Decision",
        ["passLine"] = "Pass line",
        ["teacher"] = "Teacher",
        ["streamId"] = "Stream",
        ["studentId"] = "Student",
        ["students"] = "Number of students",
        ["subjectId"] = "Subject",
        ["succeeded"] = "It worked",
        ["terms"] = "Number of terms",
        ["title"] = "Document",
        ["to"] = "To",
        ["toDate"] = "To",
        ["totalPaise"] = "Total",
        ["udiseCode"] = "UDISE code",
        ["used"] = "In use",
        ["username"] = "Username",
        ["active"] = "Can log in",
        ["voucherNo"] = "Voucher number",
        ["month"] = "Month",
        ["people"] = "Staff in the run",
        ["netPaise"] = "Net pay",
        ["payslipNo"] = "Payslip number",
        ["year"] = "School year",
    };

    // The words of the codes that are saved. What is not here is shown as it was typed.
    private static readonly Dictionary<string, Dictionary<string, string>> Codes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gender"] = new() { ["MALE"] = "Male", ["FEMALE"] = "Female", ["OTHER"] = "Other" },
        ["relation"] = new() { ["FATHER"] = "Father", ["MOTHER"] = "Mother", ["GUARDIAN"] = "Guardian" },
        ["adapter"] = new() { ["FILE_ONLY"] = "File import", ["REALTIME_T52_LAN"] = "Realtime T-52 on the network" },
        ["mode"] = new() { ["CASH"] = "Cash", ["UPI"] = "UPI", ["CHEQUE"] = "Cheque", ["CARD"] = "Card", ["BANK"] = "Bank" },
        ["paidBackBy"] = new() { ["CASH"] = "Cash", ["UPI"] = "UPI", ["BANK"] = "Bank" },
        ["effect"] = new() { ["FEE_CANCELLED"] = "fee cancelled", ["DUE_AGAIN"] = "due again" },
        ["status"] = new() { ["ACTIVE"] = "Active", ["VALID"] = "Valid", ["CANCELLED"] = "Cancelled", ["BOUNCED"] = "Bounced", ["DRAFT"] = "Not final", ["FINAL"] = "Final" },
        ["chequeStatus"] = new() { ["PENDING"] = "Pending", ["CLEARED"] = "Cleared", ["BOUNCED"] = "Bounced" },
        ["source"] = new() { ["PREVIOUS_DUES"] = "Previous dues", ["LATE_FINE"] = "Late fine", ["BOUNCE"] = "Bounced cheque" },
        ["frequency"] = new() { ["MONTHLY"] = "Every month", ["TERM"] = "Every term", ["ONCE"] = "Once a year" },
        ["appliesTo"] = new()
        {
            ["ALL"] = "Everyone", ["NEW_ONLY"] = "New students only", ["STUDENTS"] = "Students", ["STAFF"] = "Staff",
            ["BOTH"] = "Students and staff",
        },
        ["kind"] = new()
        {
            ["TC"] = "Transfer Certificate", ["BONAFIDE"] = "Bonafide certificate", ["CHARACTER"] = "Character certificate", ["FINE_REMOVED"] = "Fine removed", ["TO_BANK"] = "Cash to the bank", ["ADDED"] = "Cash added", ["TAKEN_BY_OWNER"] = "Cash taken by the owner", ["STUDENTS"] = "Students", ["PHOTO"] = "Photo", ["DOCUMENT"] = "Document",
            ["DAILY"] = "Daily", ["MONTHLY"] = "Monthly", ["MANUAL"] = "Made by hand", ["USB"] = "USB copy",
            ["EARNING"] = "Earning", ["DEDUCTION"] = "Deduction",
            ["PRE_UPDATE"] = "Before an update", ["PRE_RESTORE"] = "Before a restore", ["RESTORE"] = "Restore",
        },
        ["step"] = new()
        {
            ["Licence"] = "Licence key", ["School"] = "School details", ["Years"] = "School year",
            ["Principal"] = "Principal's login", ["Safety"] = "Safety codes",
        },
        ["receiptLayout"] = new() { ["A4"] = "A4", ["Thermal"] = "80mm" },
    };

    private static readonly Dictionary<string, (string Name, Func<string, string>? Read)> SettingNames = new()
    {
        [Settings.SplitMode.Key] = ("Auto-fill mode", Choice(("A", "Priority order"), ("B", "Proportional"), ("C", "School percentages"))),
        [Settings.SplitOthersPercent.Key] = ("Share of the other fee types", Percent),
        [Settings.FineType.Key] = ("Late fine", Choice(("NONE", "No fine"), ("FIXED", "Fixed amount"), ("DAILY", "For each day"))),
        [Settings.FineAmountPaise.Key] = ("Late fine amount", Rupees),
        [Settings.FineGraceDays.Key] = ("Days before a fine starts", null),
        [Settings.FineMaxPaise.Key] = ("Highest late fine", Rupees),
        [Settings.AccountantLimitPaise.Key] = ("Accountant's yearly limit for each student", Rupees),
        [Settings.BounceChargePaise.Key] = ("Charge for a bounced cheque", Rupees),
        [Settings.MidYearJoiner.Key] = ("Fees of a student who joins later",
            Choice(("FROM_JOINING_MONTH", "From the joining month"), ("FULL_YEAR", "The full year"))),
        [Settings.SiblingLeaves.Key] = ("Sibling discount when the older child leaves",
            Choice(("KEEP_TO_YEAR_END", "Kept to the end of the year"), ("STOP_NEXT_MONTH", "Stops the next month"))),
        [Settings.FeesStartDate.Key] = ("Fees start from", Day),
        [Settings.AutoLockMinutes.Key] = ("Minutes before the screen locks", null),
        [Settings.TeacherLogins.Key] = ("Teacher logins", OnOff),
        [Settings.AttendanceEditDays.Key] = ("Days a teacher can correct attendance", null),
        [Settings.BackupDailyTime.Key] = ("Time of the daily backup",
            text => TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                ? IndianFormat.Time(at)
                : text),
        [Settings.BackupFolder.Key] = ("Backup folder", null),
        [Settings.BackupKeepDaily.Key] = ("Daily backups kept", null),
        [Settings.BackupKeepMonthly.Key] = ("Monthly backups kept", null),
        [Settings.UsbReminderDays.Key] = ("Days before the USB reminder", null),
        [Settings.WeeklyOffDays.Key] = ("Weekly off days", Weekdays),
        [Settings.ExamPassPercent.Key] = ("Pass percentage", Percent),
        [Settings.StaffLeaveBy.Key] = ("Who records staff leave",
            Choice(("PRINCIPAL", "Principal only"), ("PRINCIPAL_ADMIN", "Principal and Admin"), ("ALL_OFFICE", "Principal, Admin, Accountant and Receptionist"))),
        [Settings.HomeStaffTodayOrder.Key] = ("Order of the staff on Home",
            Choice(("PROBLEMS_FIRST", "Problems first"), ("BY_NAME", "By name"), ("BY_IN_TIME", "By IN time"))),
        [Settings.ReceiptHindi.Key] = ("Hindi names on receipts", OnOff),
        [Settings.FirstPunchCutoffMinutes.Key] = ("Minutes after the shift start when a first punch needs the Principal",
            text => text.Length == 0 ? "Off" : text),
        [Settings.CertificateDesign.Key] = ("Look of the certificates",
            Choice(("STANDARD", "Standard"), ("CLASSIC", "Classic"), ("MODERN", "Modern"), ("LETTERHEAD", "The school's letterhead"))),
        [Settings.LetterheadId.Key] = ("Letterhead picture", null),
        [Settings.LetterheadTopMm.Key] = ("Space kept at the top of a letterhead (mm)", null),
        [Settings.LetterheadBottomMm.Key] = ("Space kept at the bottom of a letterhead (mm)", null),
        [Settings.IdCardsStyle.Key] = ("Style of the ID cards", Choice(("BAND", "Band header"), ("ROUND", "Round photo"), ("STRIPE", "Side stripe"))),
        [Settings.IdCardsColour.Key] = ("Colour of the ID cards", text =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var colour) && colour is >= 1 and <= 10
                ? IdCardColours.Name(colour)
                : text),
        [Settings.IdCardsUseHouses.Key] = ("House colours on the ID cards", OnOff),
        [Settings.FirstValidDate.Key] = ("First day a punch can be right", Day),
    };

    /// <summary>The plain name of a setting, or null for one that has none.</summary>
    public static string? SettingName(string key) => SettingNames.TryGetValue(key, out var known) ? known.Name : null;

    /// <summary>Whether a saved name has words, or is left out on purpose.</summary>
    public static bool Knows(string name) => LeftOut.Contains(name) || Names.ContainsKey(name) || name is "setting" or "value" or "school";

    /// <summary>What was done, in a few words.</summary>
    /// <param name="newJson">Null if the reader may not see the details.</param>
    public static string What(string action, string entity, string? newJson) => (entity, action) switch
    {
        ("student", "ADD") => "Student admitted",
        ("student", "LEFT") => "Student marked as left",
        ("student", "BACK") => "Student taken back",
        ("student", "LINK") => "Brother or sister linked",
        ("student", "UNLINK") => "Brother or sister removed",
        ("student", "EDIT") when Has(newJson, "familyId") => "Brother or sister linked",
        ("student", "EDIT") => "Student's details changed",
        ("guardian", "ADD") => "Parent added",
        ("guardian", "EDIT") => "Parent's details changed",
        ("enrolment", "ADD") => "Student put in a class",
        ("enrolment", "EDIT") when Has(newJson, "classSectionId") => "Class or section of a student changed",
        ("enrolment", "EDIT") => "Joining day changed",
        ("student_subject", "EDIT") => "Optional subjects changed",
        ("student_document", "ADD") => "Document added",
        ("attachment", "ADD") => "File saved",
        ("family", "ADD") => "Family made",
        ("import_batch", "ADD") when Has(newJson, "machine") => "Punches imported",
        ("import_batch", "ADD") => "Students imported",

        ("receipt", "ADD") => "Receipt saved",
        ("receipt", "CANCEL") => "Receipt cancelled",
        ("receipt", "EDIT") => "Cheque cleared",
        ("receipt", "BOUNCE") => "Cheque bounced",
        ("refund", "ADD") => "Money paid back",
        ("certificate", "ADD") => "Certificate issued",
        ("certificate", "CANCEL") => "Certificate cancelled",
        ("id_card_export", "EXPORT") => "ID cards saved for a printer",
        ("expense", "ADD") => "Expense saved",
        ("expense", "CANCEL") => "Expense cancelled",
        ("expense_category", "ADD") => "Expense category added",
        ("payroll_run", "PREPARE") => "Salary run prepared",
        ("payroll_run", "FINALISE") => "Salary run made final",
        ("payslip", "PAY") => "Salary marked as paid",
        ("payslip", "UNPAY") => "Salary payment taken back",
        ("payslip_line", "ADD") => "Line added to a payslip",
        ("payslip_line", "REMOVE") => "Line removed from a payslip",
        ("cash_movement", "ADD") => "Cash moved in the box or to the bank",
        ("cash_movement", "CANCEL") => "Cash movement cancelled",
        ("cash_day", "CLOSE") => "Cash counted and the day closed",
        ("cash_day", "REOPEN") => "Counted day reopened",
        ("charge", "ADD") => "Fees made",
        ("charge", "EDIT") => "Fees changed",
        ("charge", "CANCEL") => "Fees cancelled",
        ("charge", "RESTORE") => "Fees put back",
        ("charge_adjustment", "ADD") => "Late fine removed",
        ("concession", "ADD") => "Discount given",
        ("concession", "EDIT") => "Discount ended",
        ("concession", "CANCEL") => "Discount cancelled",
        ("fee_opt_out", "ADD") => "Student opted out of a fee",
        ("fee_opt_out", "REMOVE") => "Opt-out undone",
        ("fee_head", "ADD") => "Fee type added",
        ("fee_head", "EDIT") => "Fee type changed",
        ("fee_plan", "ADD") => "Fee amount added",
        ("fee_plan", "EDIT") => "Fee amount changed",
        ("fee_plan", "REMOVE") => "Fee amount removed",
        ("sibling_discount_rule", "EDIT") => "Sibling discount changed",
        ("financial_year", "ADD") => "Financial year added",

        ("app_setting", "EDIT") => "Setting changed",
        ("pc_setting", "EDIT") => "Printing on this PC changed",
        ("school_profile", "ADD") => "School started",
        ("school_profile", "EDIT") => "School details changed",
        ("school_profile", "LICENCE_ENTERED") => "Licence key entered",
        ("academic_year", "ADD") => "School year added",
        ("academic_year", "EDIT") => "School year changed",
        ("academic_year", "START") => "New school year started",
        ("academic_year", "PLACE") => "Students placed in a stream",
        ("class_level", "EDIT") => "Class ticked or unticked",
        ("class_section", "ADD") => "Section added",
        ("class_section", "EDIT") => "Section renamed",
        ("class_section", "REMOVE") => "Section removed",
        ("class_section", "CLASS_TEACHER") => "Class teacher changed",
        ("section_teacher", "ADD") => "Teacher given a class or subject",
        ("section_teacher", "REMOVE") => "Teacher taken off a class or subject",
        ("class_subject", "ADD") => "Subject added to a class",
        ("class_subject", "EDIT") => "Subject of a class changed",
        ("class_subject", "REMOVE") => "Subject taken off a class",
        ("subject", "ADD") => "Subject added",
        ("subject", "EDIT") => "Subject changed",
        ("subject", "REMOVE") => "Subject removed",
        ("holiday", "ADD") => "Holiday added",
        ("holiday", "EDIT") => "Holiday changed",
        ("holiday", "REMOVE") => "Holiday removed",
        ("salary_component", "ADD") => "Salary part added",
        ("salary_component", "EDIT") => "Salary part changed",
        ("staff_salary", "ADD") => "Salary set",
        ("staff_salary", "EDIT") => "Salary changed",
        ("staff_advance", "ADD") => "Advance given",
        ("staff_advance", "CANCEL") => "Advance cancelled",
        ("house", "ADD") => "House added",
        ("house", "EDIT") => "House changed",
        ("vehicle", "ADD") => "Vehicle added",
        ("vehicle", "EDIT") => "Vehicle changed",
        ("bus_route", "ADD") => "Bus route added",
        ("bus_route", "EDIT") => "Bus route changed",
        ("bus_stop", "ADD") => "Bus stop added",
        ("bus_stop", "EDIT") => "Bus stop changed",
        ("student_transport", "ADD") => "Bus stop given to a student",
        ("student_transport", "EDIT") => "Bus stop of a student ended",
        ("student_transport", "REMOVE") => "Bus stop that had not started was taken away",
        ("setup", "SETUP_STEP") => "Setup step done",
        ("mark", "ADD") => "Marks entered",
        ("mark", "EDIT") => "Marks changed",
        ("mark", "REMOVE") => "Marks cleared",
        ("activity_grade", "ADD") => "Activity grade entered",
        ("activity_grade", "EDIT") => "Activity grade changed",
        ("activity_grade", "REMOVE") => "Activity grade cleared",
        ("report_remark", "ADD") => "Remark written",
        ("report_remark", "EDIT") => "Remark changed",
        ("report_remark", "REMOVE") => "Remark removed",
        ("final_result", "ADD") => "Result worked out",
        ("final_result", "EDIT") => "Result worked out again",
        ("final_result", "DECIDE") => "Moving-up decision changed",
        ("final_result", "FINALISE") => "Results finalised",
        ("final_result", "UNLOCK") => "Results unlocked",
        ("exam", "ADD") => "Exam added",
        ("exam", "EDIT") => "Exam renamed",
        ("exam", "REMOVE") => "Exam removed",
        ("exam_class", "ADD") => "Class added to an exam",
        ("exam_class", "EDIT") => "Share or subjects of a class in an exam changed",
        ("exam_class", "REMOVE") => "Class taken out of an exam",
        ("grade_scale", "EDIT") => "Grades changed",
        ("attendance_register", "MARK") => "Attendance marked",
        ("attendance_register", "EDIT") => "Attendance changed",

        ("app_user", "LOGIN") => "Logged in",
        ("app_user", "PASSWORD_CHANGED") => "Own password and PIN chosen",
        ("app_user", "PASSWORD_RESET") => "Password reset",
        ("app_user", "ADD") => "User added",
        ("app_user", "EDIT") when Is(newJson, "active", JsonValueKind.False) => "User switched off",
        ("app_user", "EDIT") when Is(newJson, "active", JsonValueKind.True) => "User switched on",
        ("app_user", "EDIT") => "User changed",

        ("staff", "ADD") => "Staff member added",
        ("staff", "EDIT") => "Staff details changed",
        ("staff", "LEFT") => "Staff member marked as left",
        ("staff", "BACK") => "Staff member rejoined",
        ("staff", "LINK") => "Staff member linked to a login",

        ("staff", "SHIFT") => "Staff member's shift changed",
        ("shift_group", "ADD") => "Shift added",
        ("shift_group", "EDIT") when Is(newJson, "inUse", JsonValueKind.False) => "Shift switched off",
        ("shift_group", "EDIT") when Is(newJson, "inUse", JsonValueKind.True) => "Shift switched on",
        ("shift_group", "EDIT") => "Shift changed",
        ("attendance_machine", "ADD") => "Machine added",
        ("attendance_machine", "EDIT") when Is(newJson, "inUse", JsonValueKind.False) => "Machine switched off",
        ("attendance_machine", "EDIT") when Is(newJson, "inUse", JsonValueKind.True) => "Machine switched on",
        ("attendance_machine", "EDIT") when Is(newJson, "linkOn", JsonValueKind.True) => "Direct link switched on",
        ("attendance_machine", "EDIT") when Is(newJson, "linkOn", JsonValueKind.False) => "Direct link switched off",
        ("attendance_machine", "EDIT") when HasField(newJson, "adapter") => "How the machine is read changed",
        ("attendance_machine", "EDIT") => "Machine changed",
        ("attendance_machine", "FIX_CLOCK") when Says(newJson, "result", "done") => "Machine clock set to the PC time",
        ("attendance_machine", "FIX_CLOCK") when Says(newJson, "result", "refused") => "Fix clock refused",
        ("attendance_machine", "FIX_CLOCK") => "Fix clock did not work",
        ("machine_user", "ADD") => "Machine User ID matched to staff",
        ("machine_user", "REMOVE") => "Machine User ID match removed",
        ("staff_leave", "ADD") => "Leave recorded",
        ("staff_leave", "CANCEL") => "Leave cancelled",
        ("staff_attendance", "WORK_OUT") => "Staff days worked out",
        ("staff_attendance", "FINALISE") => "Staff day made final",
        ("staff_attendance", "MARK") => "Staff day marked",
        ("staff_attendance", "MARK_ALL") => "Staff marked present for a day",
        ("staff_attendance", "CHANGE_FINAL") => "Final staff day changed",
        ("staff_attendance", "LATE_PUNCH") => "Late first punch decided",

        ("backup_log", "BACKUP") when Is(newJson, "succeeded", JsonValueKind.False) => "Backup failed",
        ("backup_log", "BACKUP") => "Backup made",
        ("backup_log", "RESTORE") => "Backup restored",
        ("recovery_copy", "NEW_RECOVERY_KEY") => "New Recovery Key made",
        ("clock", "CONFIRM") => "Date of the PC confirmed",
        ("database", "FULL_CHECK") => "Weekly check of the data passed",
        _ => Unknown,
    };

    /// <summary>The values before and after, in the order they were saved.</summary>
    /// <param name="nameOf">Gives the name of a class, fee type, student and so on for its number.</param>
    public static IReadOnlyList<HistoryValue> Values(string? oldJson, string? newJson, Func<string, long, string?> nameOf)
    {
        ArgumentNullException.ThrowIfNull(nameOf);
        var before = Read(oldJson);
        var after = Read(newJson);

        if ((TextOf(before, "setting") ?? TextOf(after, "setting")) is { } key)
        {
            return SettingValues(key, before, after);
        }

        return before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase)
            .Where(name => !LeftOut.Contains(name) && Names.ContainsKey(name))
            .Select(name => new HistoryValue(Names[name], Show(before, name, nameOf), Show(after, name, nameOf)))
            .Where(value => value.Before is not null || value.After is not null)
            .ToList();
    }

    private static List<HistoryValue> SettingValues(
        string key, Dictionary<string, JsonElement> before, Dictionary<string, JsonElement> after)
    {
        var (name, read) = SettingNames.TryGetValue(key, out var known) ? known : (key, null);

        string? Value(Dictionary<string, JsonElement> side) =>
            TextOf(side, "value") is { Length: > 0 } text ? read is null ? text : read(text) : null;

        return [new HistoryValue(name, Value(before), Value(after))];
    }

    private static string? Show(Dictionary<string, JsonElement> side, string name, Func<string, long, string?> nameOf) =>
        side.TryGetValue(name, out var value) ? Show(name, value, nameOf) : null;

    private static string? Show(string name, JsonElement value, Func<string, long, string?> nameOf)
    {
        bool Ends(string end) => name.EndsWith(end, StringComparison.OrdinalIgnoreCase);

        switch (value.ValueKind)
        {
            case JsonValueKind.True:
                return "Yes";

            case JsonValueKind.False:
                return "No";

            case JsonValueKind.Number:
                var number = value.GetInt64();
                return Ends("Paise") ? IndianFormat.Rupees(new Money(number))
                    : Ends("Bp") ? $"{PercentText.Write((int)number)}%"
                    : Ends("Percent") ? $"{number}%"
                    : name == "academicStartMonth" ? CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName((int)number)
                    : name is "photoId" or "logoId" ? $"Picture {number}"
                    : name == "approvedBy" || (Ends("Id") && name != "staffId") ? nameOf(name, number) ?? $"Number {number}"
                    : number.ToString(CultureInfo.InvariantCulture);

            case JsonValueKind.String:
                return Show(name, value.GetString()!);

            case JsonValueKind.Array:
                var items = value.EnumerateArray().Select(item => item.ValueKind switch
                {
                    JsonValueKind.Number => nameOf(name, item.GetInt64()) ?? $"Number {item.GetInt64()}",
                    JsonValueKind.Object => Share(item),
                    _ => item.ToString(),
                }).ToList();
                return items.Count == 0 ? null : string.Join('\n', items);

            default:
                return null;
        }
    }

    // One fee of a changed split (UI-14), or of a refund with what happens to the fee (UI-18).
    private static string Share(JsonElement share) =>
        $"{share.GetProperty("fee").GetString()}, {share.GetProperty("period").GetString()}: "
        + IndianFormat.Rupees(new Money(share.GetProperty("amountPaise").GetInt64()))
        + (share.TryGetProperty("effect", out var effect) ? $", {Show("effect", effect.GetString()!)}" : string.Empty);

    private static string? Show(string name, string text)
    {
        if (text.Length == 0)
        {
            return null;
        }

        if (Codes.TryGetValue(name, out var words) && words.TryGetValue(text, out var word))
        {
            return word;
        }

        if (name == "lastRecordAt" && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
        {
            var local = at.LocalDateTime;
            return $"{IndianFormat.Date(DateOnly.FromDateTime(local))}, {IndianFormat.Time(TimeOnly.FromDateTime(local))}";
        }

        return Day(text);
    }

    private static string Day(string text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? IndianFormat.Date(day)
            : text;

    private static string Rupees(string text) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var paise) ? IndianFormat.Rupees(new Money(paise)) : text;

    private static string Percent(string text) => text + "%";

    private static string OnOff(string text) => text switch { "ON" => "On", "OFF" => "Off", _ => text };

    private static string Weekdays(string text) => string.Join(", ", text.Split(',').Select(day =>
        int.TryParse(day, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is >= 1 and <= 7
            ? CultureInfo.InvariantCulture.DateTimeFormat.GetDayName((DayOfWeek)(number % 7))
            : day));

    private static Func<string, string> Choice(params (string Code, string Words)[] choices) =>
        text => choices.FirstOrDefault(choice => choice.Code == text).Words ?? text;

    private static bool Has(string? json, string name) => Read(json).ContainsKey(name);

    private static bool HasField(string? json, string name) => Read(json).ContainsKey(name);

    // The text of a value starts with this word. A result such as "refused: not allowed" starts with "refused".
    private static bool Says(string? json, string name, string word) =>
        Read(json).TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } text
        && text.StartsWith(word, StringComparison.Ordinal);

    private static bool Is(string? json, string name, JsonValueKind kind) =>
        Read(json).TryGetValue(name, out var value) && value.ValueKind == kind;

    private static string? TextOf(Dictionary<string, JsonElement> side, string name) =>
        side.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // The details of the school are saved as one group inside the row. They are read as if they were not.
    private static Dictionary<string, JsonElement> Read(string? json)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);

        if (json is null)
        {
            return values;
        }

        using var document = JsonDocument.Parse(json);

        foreach (var pair in document.RootElement.EnumerateObject())
        {
            if (pair.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var inner in pair.Value.EnumerateObject())
                {
                    values[inner.Name] = inner.Value.Clone();
                }
            }
            else
            {
                values[pair.Name] = pair.Value.Clone();
            }
        }

        return values;
    }
}
