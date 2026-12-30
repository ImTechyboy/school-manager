using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using SchoolManager.TestSchool;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TASK-051: the large set for TEST-203, made here with few students.</summary>
public sealed class LargeSetTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("large-set-test-").FullName;
    private readonly TestPc.TestProtector _protector = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // The first days of a school year, before April's fee is late, and its last day.
    [Theory]
    [InlineData("2026-04-01")]
    [InlineData("2026-12-26")]
    [InlineData("2027-03-31")]
    public async Task Each_student_has_48_fees_and_8_receipts_and_the_app_can_go_on_collecting(string today)
    {
        const int students = 60;
        var pc = new LoginSchool.Hands { UtcNow = DateTimeOffset.Parse($"{today}T09:00:00Z", System.Globalization.CultureInfo.InvariantCulture) };

        Assert.NotNull(await LargeSet.MakeAsync(_root, _protector, pc, "1.0.0", students));

        using var key = new KeyStore(Path.Combine(_root, "keys"), _protector).OpenForWindowsUser();
        var database = new DbConnectionFactory(Path.Combine(_root, "data", "school.db"), key);
        using (var connection = database.Open())
        {
            Assert.Equal(students, connection.ExecuteScalar<long>("SELECT count(*) FROM student;"));
            Assert.Equal(students * LargeSet.FeesPerStudent, connection.ExecuteScalar<long>("SELECT count(*) FROM charge;"));
            Assert.Equal(students * LargeSet.ReceiptsPerStudent, connection.ExecuteScalar<long>("SELECT count(*) FROM receipt;"));
            Assert.Equal(
                [(long)LargeSet.ReceiptsPerStudent],
                connection.Query<long>("SELECT DISTINCT count(*) FROM receipt GROUP BY student_id;"));
            Assert.Equal(LargeSet.SchoolName, connection.ExecuteScalar<string>("SELECT name FROM school_profile;"));
            // Setup is finished, so the principal's login goes to Home and not to the wizard (TEST-203).
            Assert.Null(new SetupStore(database, pc).ReadProgress().Value.Next);
            Assert.Equal(0, connection.ExecuteScalar<long>("SELECT count(*) FROM receipt WHERE receipt_date > @today;", new { today }));
        }

        // Nothing is dated after now, so the app does not take the PC's clock for wrong.
        var receipts = new ReceiptRepository(database, pc);
        Assert.Equal(students * LargeSet.ReceiptsPerStudent, receipts.List(new ReceiptFilter(null, null)).Value.Rows.Count);
        using var again = database.Open();
        var payment = new Payment(again.ExecuteScalar<long>("SELECT min(id) FROM student;"), Money.Zero, pc.Today);
        var principal = new CurrentUser(again.ExecuteScalar<long>("SELECT id FROM app_user WHERE username = 'principal';"), "Test principal", Role.Principal);
        var dues = (await new PreviewPaymentAction(receipts).RunAsync(principal, payment)).Value;
        payment = payment with
        {
            Amount = Money.FromRupees(1500), Ahead = dues.Due > Money.Zero ? [] : [dues.Ahead[0].DueOn],
        };
        var preview = await new PreviewPaymentAction(receipts).RunAsync(principal, payment);
        Assert.True(preview.IsSuccess, preview.Error?.Message);
        Assert.False(preview.Value.ClockWrong);
        var saved = await new CollectFeeAction(receipts).RunAsync(
            principal, new CollectFee(Guid.NewGuid(), payment, preview.Value.Lines, PaymentMode.Cash));
        Assert.True(saved.IsSuccess, saved.Error?.Message);
    }

    // The small school of the new-year and salary hand checks (--stage2): saved through the app's own actions, nothing after the PC's today.
    [Fact]
    public async Task The_stage_2_school_has_finalised_results_unpaid_fees_and_final_november_days()
    {
        var pc = new LoginSchool.Hands { UtcNow = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero) };

        var made = await Stage2Set.MakeAsync(_root, _protector, pc, "1.0.0");

        Assert.NotNull(made);
        using var key = new KeyStore(Path.Combine(_root, "keys"), _protector).OpenForWindowsUser();
        var database = new DbConnectionFactory(Path.Combine(_root, "data", "school.db"), key);
        using var connection = database.Open();
        Assert.Equal(18, connection.ExecuteScalar<long>("SELECT count(*) FROM student;"));
        Assert.Equal(14, connection.ExecuteScalar<long>("SELECT count(*) FROM final_result WHERE finalised_at IS NOT NULL AND decision IS NOT NULL;"));
        Assert.Equal(2, connection.ExecuteScalar<long>("SELECT count(*) FROM final_result WHERE decision = 'REPEAT';"));
        Assert.Equal(2, connection.ExecuteScalar<long>("SELECT count(*) FROM staff;"));
        Assert.Equal(0, connection.ExecuteScalar<long>("SELECT count(*) FROM payroll_run;"));
        // All 30 days of November, for both staff, are final: 2 absent and 1 half day for Test Staff B. Nothing is after today.
        const string november = "attendance_date BETWEEN '2026-11-01' AND '2026-11-30'";
        Assert.Equal(60, connection.ExecuteScalar<long>($"SELECT count(*) FROM daily_staff_attendance WHERE is_final = 1 AND {november};"));
        Assert.Equal(0, connection.ExecuteScalar<long>($"SELECT count(*) FROM daily_staff_attendance WHERE is_final = 0 AND {november};"));
        Assert.Equal(0, connection.ExecuteScalar<long>("SELECT count(*) FROM daily_staff_attendance WHERE attendance_date > '2026-12-30';"));
        Assert.Equal(2, connection.ExecuteScalar<long>($"SELECT count(*) FROM daily_staff_attendance WHERE status = 'ABSENT' AND is_final = 1 AND {november};"));
        Assert.Equal(1, connection.ExecuteScalar<long>($"SELECT count(*) FROM daily_staff_attendance WHERE status = 'HALF_DAY' AND {november};"));
        Assert.Equal(0, connection.ExecuteScalar<long>("SELECT count(*) FROM receipt WHERE receipt_date > '2026-12-30';"));
        Assert.Null(new SetupStore(database, pc).ReadProgress().Value.Next);
        Assert.Contains(made.Summary, line => line.Contains("Test Staff B", StringComparison.Ordinal));
        // BUG-694: Class 5 is switched on, so the three Class 4 students count as promoted and none is passed out.
        var year = new NewYearStore(database, pc).Read().Value;
        Assert.Contains(year.Classes, one => one.Name == "Class 5");
        var four = year.Moves.Single(one => one.Class.StartsWith("Class 4", StringComparison.Ordinal));
        Assert.Equal((3, 0), (four.Promote, four.PassedOut));
        Assert.Equal(0, year.Moves.Sum(one => one.PassedOut));
        // BUG-702: Class 5 has a fee amount to copy, so the step for fees can show it: 5 amounts, one for each of Classes 1 to 5.
        Assert.Equal(5, year.FeePlansToCopy);
        Assert.Contains(made.Summary, line => line.Contains("Test Staff B: Basic ₹20,000", StringComparison.Ordinal)
            && line.Contains("days in the month 30", StringComparison.Ordinal)
            && line.Contains("absent 2, half day 1, payable days 27.5", StringComparison.Ordinal));
        Assert.Contains(made.Summary, line => line.StartsWith("Test Staff A:", StringComparison.Ordinal)
            && line.Contains("payable days 30.", StringComparison.Ordinal));
        Assert.Contains(made.Summary, line => line.Contains("Farah Test (Class 2 A)", StringComparison.Ordinal)
            && line.Contains("Ravi Test (Class 4 A) ₹", StringComparison.Ordinal)
            && !line.Contains("nothing is due", StringComparison.Ordinal));
    }

    // BUG-221: the warning is the first thing said, and only once the folder is known to be this run's own.
    [Fact]
    public async Task The_first_message_says_not_to_close_the_window()
    {
        var pc = new LoginSchool.Hands { UtcNow = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero) };
        var said = new List<string>();

        Assert.NotNull(await LargeSet.MakeAsync(_root, _protector, pc, "1.0.0", 1, said.Add));

        Assert.StartsWith("Do not close this window", said[0], StringComparison.Ordinal);
        Assert.Contains(_root, said[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task It_is_never_made_over_data()
    {
        var pc = new LoginSchool.Hands { UtcNow = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero) };
        Assert.NotNull(SchoolMaker.Make(_root, _protector, pc, "1.0.0"));
        var said = new List<string>();

        Assert.Null(await LargeSet.MakeAsync(_root, _protector, pc, "1.0.0", 1, said.Add));

        // Nothing is said about deleting a folder that holds a real school.
        Assert.Empty(said);
    }
}
