using System.Globalization;
using System.IO;

namespace SchoolManager.Stage0;

/// <summary>TEST-023: what one "Check after restart" says about a force-stop.</summary>
internal static class PowerCut
{
    public const int StopsNeeded = 3;

    public const string Reminder = "After each force-stop: press Check after restart FIRST, and only then Keep saving.";

    public const string CheckFirst = "Press Check after restart first. Windows has restarted since Keep saving was pressed.";

    public const string PressKeepSaving = "Press Keep saving first.";

    public const string TypeNumber = "Type the last receipt number you wrote down, for example 1234.";

    public const string SavingStopped = "Saving has stopped. Press Keep saving again.";

    /// <summary>True if Windows started after <paramref name="when"/>.</summary>
    public static bool RestartedSince(DateTime when, DateTime bootedUtc) => bootedUtc > when;

    public static bool TryReadNumber(string typed, out long number) =>
        long.TryParse(typed.Trim(), NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out number) && number > 0;

    /// <summary>
    /// Records the check in <paramref name="state"/> and returns the plain message. Only a check
    /// after a real restart counts towards the 3, and one failure stays until the test is started again.
    /// </summary>
    public static string Judge(Stage0State state, DataState data, long writtenDown, DateTime bootedUtc)
    {
        if (state.SavingStarted is not { } started)
        {
            return data.Message + " " + PressKeepSaving + " This check does not count as a force-stop.";
        }

        var result = state.Result("force-stop");
        var number = result.Details.Count(d => d.StartsWith("Check ", StringComparison.Ordinal)) + 1;
        var restarted = RestartedSince(started, bootedUtc);
        string message;

        if (!data.Good || data.Receipts < writtenDown)
        {
            var why = data.Good ? $"Receipt {writtenDown} was written down, but only {data.Receipts} receipts are there." : data.Message;
            message = "FAILED. " + why;
            result.Status = CheckStatus.Failed;
        }
        else if (!restarted)
        {
            // The writer has been stopped to make this check, so a later restart would prove nothing.
            state.SavingStarted = null;
            return data.Message + " Windows has not restarted since Keep saving was pressed, so this does not count as a force-stop. "
                + SavingStopped;
        }
        else
        {
            state.GoodForceStops++;

            if (result.Status != CheckStatus.Failed && state.GoodForceStops >= StopsNeeded)
            {
                result.Status = CheckStatus.Passed;
            }

            message = $"{data.Message} Written down: {writtenDown}. Good force-stops: {state.GoodForceStops} of {StopsNeeded}.";
        }

        state.SavingStarted = null;
        result.Details.Add($"Check {number}: {message}");
        return message;
    }

    /// <summary>
    /// Starts the count again. The earlier lines stay in the report. The data in
    /// <paramref name="folder"/> is moved aside, so that damaged data can still be studied and the
    /// next "Keep saving" starts with new data.
    /// </summary>
    public static void StartAgain(Stage0State state, string folder)
    {
        // First, so that nothing is reset if the folder cannot be moved.
        if (Directory.Exists(folder))
        {
            Directory.Move(folder, $"{folder}-old-{Guid.NewGuid():N}");
        }

        var result = state.Result("force-stop");
        result.Status = CheckStatus.NotTested;
        result.Details.Add("The force-stop test was started again.");
        state.GoodForceStops = 0;
        state.SavingStarted = null;
    }
}
