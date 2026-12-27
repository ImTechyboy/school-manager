namespace SchoolManager.Domain.Attendance;

/// <summary>The five marks of a student for a day (RULE-09, TBL-44).</summary>
public enum AttendanceStatus
{
    Present,
    Absent,
    Late,
    HalfDay,
    Leave,
}

/// <summary>Letters of the keyboard and the codes of the database.</summary>
public static class AttendanceStatusText
{
    /// <summary>P, A, L, H and V set the mark (UI-25).</summary>
    public static AttendanceStatus? FromKey(char key) => char.ToUpperInvariant(key) switch
    {
        'P' => AttendanceStatus.Present,
        'A' => AttendanceStatus.Absent,
        'L' => AttendanceStatus.Late,
        'H' => AttendanceStatus.HalfDay,
        'V' => AttendanceStatus.Leave,
        _ => null,
    };

    public static string Code(AttendanceStatus status) => status switch
    {
        AttendanceStatus.Present => "PRESENT",
        AttendanceStatus.Absent => "ABSENT",
        AttendanceStatus.Late => "LATE",
        AttendanceStatus.HalfDay => "HALF_DAY",
        AttendanceStatus.Leave => "LEAVE",
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    public static AttendanceStatus FromCode(string code) => code switch
    {
        "PRESENT" => AttendanceStatus.Present,
        "ABSENT" => AttendanceStatus.Absent,
        "LATE" => AttendanceStatus.Late,
        "HALF_DAY" => AttendanceStatus.HalfDay,
        "LEAVE" => AttendanceStatus.Leave,
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Not an attendance code."),
    };

    /// <summary>The words on the buttons and in the footer.</summary>
    public static string Words(AttendanceStatus status) => status switch
    {
        AttendanceStatus.Present => "Present",
        AttendanceStatus.Absent => "Absent",
        AttendanceStatus.Late => "Late",
        AttendanceStatus.HalfDay => "Half day",
        AttendanceStatus.Leave => "Leave",
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };
}
