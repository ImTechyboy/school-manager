using SchoolManager.Application.Backup;
using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>A school with two classes, whose fees are saved the way the app saves them.</summary>
public abstract class FeeTests : IDisposable
{
    private protected const string By = "'2026-04-01T09:00:00Z', 1";

    private protected static readonly CurrentUser Principal = new(1, "System", Role.Principal);
    private protected static readonly FeeTiming Tenth = new(FeeFrequency.Monthly, 10);

    private protected readonly TestPc _pc = new("Sunrise School");
    private protected readonly MovingClock _clock = new();
    private protected readonly FeeSetupStore _setup;
    private protected readonly ChargeRepository _charges;
    private protected readonly StudentRepository _students;
    private int _receipt = 100;

    // Section 11 is Class 1's and section 12 is Class 2's (by id). The year is April 2026 to March 2027.
    protected FeeTests()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 1, start_date = '2026-04-01', end_date = '2027-03-31';");
        _pc.Execute("UPDATE enrolment SET left_on = joined_on;");
        _pc.Execute($"INSERT INTO class_section (id, academic_year_id, class_level_id, name, created_at, created_by) VALUES (11, 1, 1, 'Q', {By}), (12, 1, 2, 'Q', {By});");
        Start("2026-04-01");
        _setup = new FeeSetupStore(_pc.Database, _clock);
        _charges = new ChargeRepository(_pc.Database, _clock);
        _students = new StudentRepository(_pc.Database, _clock);
    }

    public void Dispose()
    {
        _pc.Dispose();
        GC.SuppressFinalize(this);
    }

    private protected FeePlan Plan(long classId, string type, long rupees) =>
        new(new FeePlanKey(classId, null, Type(type)), Tenth, false, Money.FromRupees(rupees));

    // The seven fee types of a new school have no Computer, Admission or Annual, so they are added.
    private protected long Type(string name)
    {
        _pc.Execute($"INSERT INTO fee_head (name, kind, priority, created_at, created_by) SELECT '{name}', 'REGULAR', 50 + (SELECT count(*) FROM fee_head), {By} WHERE NOT EXISTS (SELECT 1 FROM fee_head WHERE name = '{name}');");
        return Number($"SELECT id FROM fee_head WHERE name = '{name}';");
    }

    private protected void On(string day) => _clock.Today = Date(day);

    private protected void Start(string day) => _pc.Execute($"UPDATE app_setting SET value = '{day}' WHERE key = 'fees.start_date';");

    private protected void FullYear() => _pc.Execute("UPDATE app_setting SET value = 'FULL_YEAR' WHERE key = 'fees.mid_year_joiner';");

    private protected async Task Rate(int basisPoints, long agreedTo)
    {
        var types = _setup.ReadTypes().Value.Where(type => type.CanChange)
            .Select(type => type.Name == "Tuition" ? type with { GstBasisPoints = basisPoints } : type).ToList();
        Assert.Equal(new FeeSave(true, agreedTo), (await new SaveFeeTypesAction(_setup).RunAsync(Principal, types, agreedTo)).Value);
    }

    private protected async Task Save(params FeePlan[] plans)
    {
        var saved = await TrySave(null, plans);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.True(saved.Value.Saved);
    }

    private protected Task<Result<FeeSave>> TrySave(long? agreedTo, params FeePlan[] plans) =>
        new SaveFeeAmountsAction(_setup).RunAsync(Principal, new FeeAmountChanges(plans, _setup.ReadAmounts().Value.Plans), agreedTo);

    private protected async Task<long> Admit(string joined, long section = 11, string born = "2016-05-01", params long[] siblings)
    {
        var admitted = await TryAdmit(joined, section, born, siblings);
        Assert.True(admitted.IsSuccess, admitted.Error?.Message);
        return admitted.Value.StudentId!.Value;
    }

    private protected Task<Result<AdmitOutcome>> TryAdmit(
        string joined, long section = 11, string born = "2016-05-01", params long[] siblings) =>
        new AdmitStudentAction(_students, new NoPhotos(), _clock).RunAsync(
            Principal,
            new Admission(
                new StudentDetails("Asha Rao", null, Date(born), Gender.Female, Date(joined)),
                [new ParentDetails(ParentRelation.Father, "Mohan", "9876500000")],
                section,
                SiblingIds: siblings),
            continueAnyway: true);

    private protected async Task Move(long student, string admitted)
    {
        var saved = _students.Read(student).Value;
        var moved = await new EditStudentAction(_students, new NoPhotos(), _clock).RunAsync(
            Principal,
            new StudentChange(student, saved.RowVersion, saved.Student with { AdmissionDate = Date(admitted) }, saved.Parents));
        Assert.True(moved.IsSuccess, moved.Error?.Message);
    }

    private protected async Task<FeesMade> Create(long? student)
    {
        var made = await new CreateChargesAction(_charges).RunAsync(Principal, student);
        Assert.True(made.IsSuccess, made.Error?.Message);
        return made.Value;
    }

    private protected Money DuesNow(long student) => new(Number(
        $"SELECT ifnull(sum(gross_paise), 0) FROM charge WHERE student_id = {student} AND source = 'PREVIOUS_DUES' AND cancelled_at IS NULL;"));

    private protected async Task Dues(long student, long rupees)
    {
        var saved = await new PreviousDuesAction(_charges).RunAsync(Principal, student, Money.FromRupees(rupees), DuesNow(student));
        Assert.True(saved.IsSuccess, saved.Error?.Message);
    }

    // Money towards one fee.
    private protected void Pay(long student, string dueOn, long rupees)
    {
        var id = _receipt++;
        _pc.Execute(
            $$"""
            INSERT INTO receipt (id, receipt_no, financial_year_id, academic_year_id, student_id, receipt_date, total_paise,
                balance_after_paise, mode, split_mode, status, print_snapshot_json, request_id, created_at, created_by)
            VALUES ({{id}}, 'R{{id}}', 1, 1, {{student}}, '2026-04-02', {{rupees * 100}}, 0, 'CASH', 'A', 'VALID', '{}', 'r-{{id}}', '{{_clock.UtcNow.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}}', 1);
            """);
        _pc.Execute(
            $"""
            INSERT INTO receipt_line (receipt_id, line_no, charge_id, head_name, period_label, amount_paise)
            SELECT {id}, 1, id, 'Fee', period_label, {rupees * 100} FROM charge WHERE student_id = {student} AND due_date = '{dueOn}' AND cancelled_at IS NULL;
            """);
    }

    private protected List<string> Dues(long student) => Rows(
        $"SELECT due_date FROM charge WHERE student_id = {student} AND cancelled_at IS NULL ORDER BY due_date;");

    private protected long Total(long student) => Number(
        $"SELECT coalesce(sum(net_paise), 0) / 100 FROM charge WHERE student_id = {student} AND cancelled_at IS NULL;");

    private protected long Number(string sql) => _pc.Read<long>(sql);

    private protected List<string> Rows(string sql)
    {
        using var connection = _pc.Database.Open();
        return connection.Query<string>(sql).ToList();
    }

    private protected static DateOnly Date(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private protected sealed class TestBackups : IBackups
    {
        public bool Fails { get; init; }

        public int Made { get; private set; }

        public Result<BackupInfo> Make(BackupKind kind, string folder, CurrentUser user)
        {
            if (Fails)
            {
                return Result.Failure<BackupInfo>(new AppError(AppErrorKind.Rule, "No space"));
            }

            Made++;
            return Result.Success(new BackupInfo(folder + "\\x.smbak", 1, "00"));
        }

        public Result<IOpenedBackup> Open(string file, string secret, CurrentUser user) => throw new NotSupportedException();

        public Result Restore(IOpenedBackup backup, CurrentUser user) => throw new NotSupportedException();
    }

    private protected sealed class MovingClock : IClock
    {
        public DateOnly Today { get; set; } = new(2026, 4, 1);

        public DateTimeOffset UtcNow => new(Today.ToDateTime(new TimeOnly(6, 0)), TimeSpan.Zero);
    }

    private protected sealed class NoPhotos : IPhotoShrinker
    {
        public Result<byte[]> Shrink(byte[] photo) => throw new NotSupportedException();
    }
}
