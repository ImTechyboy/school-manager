using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Reports;

namespace SchoolManager.Data.SampleSchools;

/// <summary>What the screens ask of <c>PcData</c>, answered from the practice school instead (RULE-43).</summary>
public sealed class PracticeData(DbConnectionFactory database, IClock clock) : IUserChoices, IClockStore, IReportData
{
    public UserChoices Read(long userId) => UserChoiceRows.Read(database, userId);

    public Result Save(long userId, UserChoices choices) => UserChoiceRows.Save(database, userId, choices);

    public Result<bool> ConfirmClock(CurrentUser user) => DailyData.ConfirmClock(database, clock, user);

    Result<ReportData> IReportData.Read() => new ReportDataReader(database).Read();
}
