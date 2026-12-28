namespace SchoolManager.Attendance.T52;

/// <summary>A read that cannot be trusted. The message is plain words for the user.</summary>
internal sealed class T52Failure(string message) : Exception(message)
{
    public static T52Failure NoAnswer() => new("The machine did not answer.");

    public static T52Failure Stopped() => new("The machine stopped answering before it finished.");

    public static T52Failure Closed() => new("The machine closed the link before it finished.");

    public static T52Failure Unreadable() => new("The machine sent a reply that could not be read.");

    public static T52Failure Disagrees() => new("The machine's reply did not agree with itself.");

    public static T52Failure TooMany() => new("The machine reported more records than can be read.");

    public static T52Failure Refused() => new("The machine refused the request.");
}
